using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Controls;

partial class App {
    [DllImport("user32")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32")] static extern int SetWindowLong(IntPtr hwnd,int index,int value);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    delegate void ForegroundChange(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ForegroundChange callback,uint pid,uint thread,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
    readonly uint[] writingMods={6,6}, writingKeys={75,76};
    readonly int[] writingIds={10,12};
    readonly bool[] writingRegistered=new bool[2];
    string BindingPath(int action) {
        return action==0 ? config : Path.Combine(Path.GetDirectoryName(config),action==1?"writing-preview.txt":"writing-replace.txt");
    }
    void PrepareWritingKeys() {
        for(int i=0;i<2;i++) {
            string path=BindingPath(i+1);
            try {
                if(File.Exists(path)) {
                    var fields=File.ReadAllText(path).Split(',');
                    uint m,k;
                    if(fields.Length==2 && uint.TryParse(fields[0],out m) && uint.TryParse(fields[1],out k) && !IsSide(k) && ValidBinding(m,k)) {
                        writingMods[i]=m; writingKeys[i]=k;
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            if(!SetWritingKey(i,writingMods[i],writingKeys[i]))
                tray.ShowBalloonTip(2400,"译澈",i==0?"写作预览快捷键被占用，请在设置中更换。":"单句替换快捷键被占用，请在设置中更换。",System.Windows.Forms.ToolTipIcon.Info);
        }
    }
    bool SetWritingKey(int i,uint m,uint k) {
        if(IsSide(k) || !ValidBinding(m,k) || (mods==m && vk==k)) return false;
        int other=1-i;
        if(writingRegistered[other] && writingKeys[other]==k && writingMods[other]==m) return false;
        if(writingRegistered[i] && writingMods[i]==m && writingKeys[i]==k) return true;
        int id=writingIds[i];
        int next=writingRegistered[i] ? (id%2==0?id+1:id-1) : id;
        if(!RegisterHotKey(sink.Handle,next,m|0x4000,k)) return false;
        if(writingRegistered[i]) UnregisterHotKey(sink.Handle,id);
        writingRegistered[i]=true; writingIds[i]=next; writingKeys[i]=k; writingMods[i]=m;
        return true;
    }
    sealed class WritingSession {
        internal DraftEditor Editor;
        internal IntPtr ForegroundHook;
        internal ForegroundChange OnForeground;
        internal volatile bool Closed;
        internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
        internal readonly DispatcherTimer Timer=new DispatcherTimer();
        internal readonly Stopwatch Quiet=new Stopwatch();
        internal DraftSentence Pending;
        internal string VisibleAnswer;
        internal Rect Bounds=Rect.Empty, CaretBounds=Rect.Empty;
        internal bool Reading,Translating,Attempted,Replacing,HasAnswer;
        internal int Revision;
    }
    WritingSession writing;
    void EndWriting() {
        var s=writing;
        if(s==null) return;
        writing=null; s.Closed=true; s.Timer.Stop();
        if(s.Editor!=null) s.Editor.Close();
        if(s.ForegroundHook!=IntPtr.Zero) UnhookWinEvent(s.ForegroundHook);
        if(card!=null) {
            var handle=new WindowInteropHelper(card).Handle;
            if(handle!=IntPtr.Zero) SetWindowLong(handle,-20,GetWindowLong(handle,-20)&~0x08000000);
        }
        s.Cancel.Cancel(); s.Cancel.Dispose();
    }
    async void ToggleWriting() {
        if(writing!=null){Dismiss();return;}
        var hwnd=Selection.GetForegroundWindow();
        Dismiss();
        var s=new WritingSession();
        writing=s;
        try {
            var editor=await DraftEditor.OpenAsync(hwnd);
            if(s.Closed) {if(editor!=null) editor.Close(); return;}
            s.Editor=editor;
            if(s.Editor==null) { WritingFailure(s,"请在支持文本输入的编辑框中开启英文预览。");return; }
            s.OnForeground=(hook,evt,window,obj,child,thread,time)=>{
                if(!s.Closed && window!=hwnd) Dismiss();
            };
            s.ForegroundHook=SetWinEventHook(3,3,IntPtr.Zero,s.OnForeground,0,0,0);
            s.Timer.Interval=TimeSpan.FromMilliseconds(100);
            s.Timer.Tick+=(sender,args)=>RefreshWriting(s);
            s.Timer.Start(); RefreshWriting(s);
        } catch(Exception) {WritingFailure(s,"无法读取此编辑框，英文预览已关闭。");}
    }
    void WritingFailure(WritingSession s,string message) {
        if(s.Closed) return;
        Dismiss();
        tray.ShowBalloonTip(2200,"译澈",message,System.Windows.Forms.ToolTipIcon.Info);
    }
    void Observe(WritingSession s,DraftEditor.Snapshot snapshot) {
        if(snapshot==null) {Dismiss();return;}
        bool moved=s.Bounds!=snapshot.Bounds;
        s.Bounds=snapshot.Bounds;
        var source=card==null?null:PresentationSource.FromVisual(card);
        var target=(source ?? sink).CompositionTarget;
        var transform=target==null?System.Windows.Media.Matrix.Identity:target.TransformFromDevice;
        var caret=WritingPlacement.VisibleCaret(s.Bounds,snapshot.CaretBounds);
        if(!caret.IsEmpty && (s.Bounds.Height*transform.M22<=WritingPlacement.SmallEditorHeight || !WritingWorkArea(caret).Contains(caret)))
            caret=Rect.Empty;
        if(moved || WritingPlacement.CaretMoved(Rect.Transform(s.CaretBounds,transform),Rect.Transform(caret,transform))) {
            moved=true; s.CaretBounds=caret;
        }
        if(snapshot.Composing) {
            if(card==null || !card.IsVisible) ShowWriting(s,"输入中文后显示英文",false);
            else if(moved) Place();
            return;
        }
        if(s.Revision==0 || (s.Pending==null?snapshot.Sentence!=null:!s.Pending.Matches(snapshot.Sentence))) {
            s.Revision++; s.VisibleAnswer=null; s.Pending=snapshot.Sentence;
            s.Attempted=false; s.Quiet.Restart();
            if(s.HasAnswer) {
                SetSpinner(s.Pending!=null);
                if(moved) Place();
            } else {
                ShowWriting(s,s.Pending==null?"输入中文后显示英文":"译文更新中…",s.Pending!=null,moved);
            }
        } else if(moved) Place();
    }
    async void RefreshWriting(WritingSession s) {
        if(s.Closed || s.Reading || s.Replacing) return;
        s.Reading=true;
        try {
            var shot=await Task.Run(()=>s.Editor.Read());
            if(s.Closed || s.Replacing) return;
            Observe(s,shot);
            if(!s.Closed && !shot.Composing && s.Pending!=null && !s.Attempted && !s.Translating && s.Quiet.ElapsedMilliseconds>=500)
                TranslateWriting(s);
        } catch(Exception) {WritingFailure(s,"输入框已变化，英文预览已关闭。");}
        finally {s.Reading=false;}
    }
    async void TranslateWriting(WritingSession s) {
        int revision=s.Revision;
        var token=s.Cancel.Token;
        s.Translating=s.Attempted=true;
        try {
            string input=s.Pending.Text;
            string result=useArgos ? await argos.Translate(input,"英文",token) : await translator.Translate(input,"英文",msg=>{},token);
            if(s.Closed || revision!=s.Revision) return;
            var fresh=await Task.Run(()=>s.Editor.Read());
            if(s.Closed || revision!=s.Revision || s.Replacing) return;
            Observe(s,fresh);
            if(s.Closed || revision!=s.Revision) return;
            if(fresh!=null && fresh.Composing) { s.Attempted=false; return; }
            result=result.Trim();
            if(result.Length==0 || result.Length>8000 || Array.Exists(result.ToCharArray(),char.IsControl))
                throw new InvalidOperationException("引擎没有返回可替换的单句译文。");
            s.HasAnswer=true; s.VisibleAnswer=result; ShowWriting(s,result,false);
        } catch(Exception ex) {
            if(!s.Closed && revision==s.Revision) { s.HasAnswer=false; ShowWriting(s,"翻译失败："+ex.Message,false); }
        } finally {s.Translating=false;}
    }
    async void ReplaceWriting() {
        var s=writing;
        if(s==null || s.Closed || s.Replacing || s.Editor==null) return;
        var shown=s.Pending; string english=s.VisibleAnswer;
        if(shown==null || english==null) return;
        int revision=s.Revision;
        s.Replacing=true;
        try {
            // Let the physical shortcut modifiers go before injecting Unicode into the editor.
            for(int i=0;i<50 && MouseModifiers()!=0;i++) {
                await Task.Delay(20);
                if(s.Closed) return;
            }
            if(MouseModifiers()!=0 || revision!=s.Revision) return;
            bool ok=await Task.Run(()=>s.Editor.Replace(shown,english,()=>!s.Closed));
            if(s.Closed) return;
            if(!ok) {
                var fresh=await Task.Run(()=>s.Editor.Read());
                if(s.Closed) return;
                Observe(s,fresh);
                if(!s.Closed && revision==s.Revision && (fresh==null || !fresh.Composing))
                    WritingFailure(s,"无法确认当前句的替换范围，请重新开启预览。");
            } else {
                s.Pending=null; s.VisibleAnswer=null; s.HasAnswer=false; s.Revision=0;
                ShowWriting(s,"已替换当前句",false);
            }
        } catch(InvalidOperationException ex) {WritingFailure(s,ex.Message);}
          catch(Exception) {WritingFailure(s,"输入框已变化，请检查草稿后重新开启预览。");}
        finally {s.Replacing=false;}
    }
    FrameworkElement spinner;
    System.Windows.Media.RotateTransform spinnerRotate;
    bool spinning;
    void SetSpinner(bool active) {
        if(spinner==null || spinnerRotate==null || spinning==active) return;
        spinning=active;
        if(active) {
            spinner.Visibility=Visibility.Visible;
            var anim=new System.Windows.Media.Animation.DoubleAnimation(0,360,TimeSpan.FromMilliseconds(850)){
                RepeatBehavior=System.Windows.Media.Animation.RepeatBehavior.Forever
            };
            spinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,anim);
        } else {
            spinnerRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,null);
            spinner.Visibility=Visibility.Collapsed;
        }
    }
    void ShowWriting(WritingSession s,string message,bool spin=false,bool moved=false) {
        if(s.Closed) return;
        if(card==null) BuildCard();
        SetSpinner(spin);
        if(body.Text!=message) {body.Text=message; scroll.ScrollToTop();}
        language.Visibility=copy.Visibility=retry.Visibility=configure.Visibility=Visibility.Collapsed;
        if(!card.IsVisible) {
            var handle=new WindowInteropHelper(card).EnsureHandle();
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000000);
            card.Show();UpdateMouse();
            card.UpdateLayout(); Place();
        } else if(moved) Place(); // SizeChanged handles a new answer that changes the card height.
    }
    void PlaceWriting(WritingSession s,System.Windows.Media.Matrix transform) {
        if(s.Bounds.IsEmpty || card.ActualWidth<=0 || card.ActualHeight<=0) return;
        var work=WritingWorkArea(s.CaretBounds.IsEmpty?s.Bounds:s.CaretBounds);
        var area=Rect.Transform(work,transform);
        var bounds=Rect.Transform(s.Bounds,transform);
        var caret=Rect.Transform(s.CaretBounds,transform);
        var place=WritingPlacement.Calculate(bounds,caret,area,card.ActualWidth,card.ActualHeight);
        card.Left=place.Left; card.Top=place.Top;
        DockPanel.SetDock(tip,place.Below?Dock.Top:Dock.Bottom);
        tip.RenderTransformOrigin=new Point(.5,.5);
        tip.RenderTransform=place.Below?System.Windows.Media.Transform.Identity:TipDown;
        tip.Margin=new Thickness(place.TipLeft,0,0,0);
    }
    static Rect WritingWorkArea(Rect anchor) {
        var screen=System.Windows.Forms.Screen.FromRectangle(System.Drawing.Rectangle.FromLTRB(
            (int)Math.Floor(anchor.Left),(int)Math.Floor(anchor.Top),(int)Math.Ceiling(anchor.Right),(int)Math.Ceiling(anchor.Bottom)));
        var work=screen.WorkingArea;
        return new Rect(work.Left,work.Top,work.Width,work.Height);
    }
    static readonly System.Windows.Media.ScaleTransform TipDown=new System.Windows.Media.ScaleTransform(1,-1);
}

internal struct WritingPlacement {
    internal const double SmallEditorHeight=140;
    internal double Left,Top,TipLeft;
    internal bool Below;

    internal static Rect VisibleCaret(Rect bounds,Rect caret) {
        return !caret.IsEmpty && caret.Width>0 && caret.Height>0 && bounds.Contains(caret) ? caret : Rect.Empty;
    }
    internal static bool CaretMoved(Rect last,Rect next) {
        if(last.IsEmpty || next.IsEmpty) return last!=next;
        return Math.Abs(next.Top-last.Top)>=Math.Max(2,Math.Min(last.Height,next.Height)/2) ||
               Math.Abs(next.Left-last.Left)>=32;
    }
    static double Clamp(double value,double min,double max) {
        return Math.Max(min,Math.Min(value,max));
    }
    internal static WritingPlacement Calculate(Rect bounds,Rect caret,Rect area,double width,double height) {
        var anchor=bounds;
        if(bounds.Height>SmallEditorHeight && !VisibleCaret(bounds,caret).IsEmpty && area.Contains(caret)) anchor=caret;
        double center=anchor.Left+anchor.Width/2;
        double left=Clamp(center-width/2,area.Left,area.Right-width);
        double above=anchor.Top-height-6;
        bool below=above<area.Top && area.Bottom-anchor.Bottom>anchor.Top-area.Top;
        return new WritingPlacement {
            Left=left, Top=Clamp(below?anchor.Bottom+6:above,area.Top,area.Bottom-height), Below=below,
            TipLeft=Clamp(center-left-8,12,width-38)
        };
    }
}
