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
                tray.ShowBalloonTip(2400,"译澈",i==0?"QQ 预览快捷键被占用，请在设置中更换。":"QQ 替换快捷键被占用，请在设置中更换。",System.Windows.Forms.ToolTipIcon.Info);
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
        internal QqEditor Editor;
        internal IntPtr ForegroundHook;
        internal ForegroundChange OnForeground;
        internal volatile bool Closed;
        internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
        internal readonly DispatcherTimer Timer=new DispatcherTimer();
        internal readonly Stopwatch Quiet=new Stopwatch();
        internal DraftSentence Pending;
        internal string VisibleAnswer;
        internal Rect Bounds;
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
        if(!QqEditor.IsQq(hwnd)) return;
        Dismiss();
        var s=new WritingSession();
        writing=s;
        try {
            var editor=await QqEditor.OpenAsync(hwnd);
            if(s.Closed) {if(editor!=null) editor.Close(); return;}
            s.Editor=editor;
            if(s.Editor==null) { WritingFailure(s,"请在 QQ 聊天输入框中开启英文预览。");return; }
            s.OnForeground=(hook,evt,window,obj,child,thread,time)=>{
                if(!s.Closed && window!=hwnd) Dismiss();
            };
            s.ForegroundHook=SetWinEventHook(3,3,IntPtr.Zero,s.OnForeground,0,0,0);
            s.Timer.Interval=TimeSpan.FromMilliseconds(100);
            s.Timer.Tick+=(sender,args)=>RefreshWriting(s);
            s.Timer.Start(); RefreshWriting(s);
        } catch(Exception) {WritingFailure(s,"无法读取此 QQ 编辑器，英文预览已关闭。");}
    }
    void WritingFailure(WritingSession s,string message) {
        if(s.Closed) return;
        Dismiss();
        tray.ShowBalloonTip(2200,"译澈",message,System.Windows.Forms.ToolTipIcon.Info);
    }
    void Observe(WritingSession s,QqEditor.Snapshot snapshot) {
        if(snapshot==null) {Dismiss();return;}
        bool moved=s.Bounds!=snapshot.Bounds;
        s.Bounds=snapshot.Bounds;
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
                ShowWriting(s,s.Pending==null?"输入中文后显示英文":"译文更新中…",s.Pending!=null);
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
            if(!s.Closed && s.Pending!=null && !s.Attempted && !s.Translating && s.Quiet.ElapsedMilliseconds>=500)
                TranslateWriting(s);
        } catch(Exception) {WritingFailure(s,"QQ 输入框已变化，英文预览已关闭。");}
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
            // Let the physical shortcut modifiers go before injecting Unicode into QQ.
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
          catch(Exception) {WritingFailure(s,"QQ 输入框已变化，请检查草稿后重新开启预览。");}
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
    void ShowWriting(WritingSession s,string message,bool spin=false) {
        if(s.Closed) return;
        if(card==null) BuildCard();
        SetSpinner(spin);
        body.Text=message; scroll.ScrollToTop();
        language.Visibility=copy.Visibility=retry.Visibility=Visibility.Collapsed;
        if(!card.IsVisible) {
            var handle=new WindowInteropHelper(card).EnsureHandle();
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000000);
            card.Show();UpdateMouse();
        }
        card.UpdateLayout(); Place();
    }
    void PlaceWriting(WritingSession s,System.Windows.Media.Matrix transform) {
        var rect=s.Bounds;
        if(rect.Width<=0 || rect.Height<=0) return;
        var area=System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)rect.X,(int)rect.Y)).WorkingArea;
        var p=transform.Transform(rect.TopLeft);
        var a=transform.Transform(new Point(area.Left,area.Top));
        var z=transform.Transform(new Point(area.Right,area.Bottom));
        card.Left=Math.Max(a.X,Math.Min(p.X,z.X-card.ActualWidth));
        card.Top=Math.Max(a.Y,p.Y-card.ActualHeight-4);
        DockPanel.SetDock(tip,Dock.Bottom);
        tip.RenderTransformOrigin=new Point(.5,.5);
        tip.RenderTransform=new System.Windows.Media.ScaleTransform(1,-1);
        tip.Margin=new Thickness(20,0,0,0);
    }
}
