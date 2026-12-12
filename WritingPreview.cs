using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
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
    sealed class WritingSession {
        internal DraftEditor Editor;
        internal IntPtr ForegroundHook;
        internal HwndSource CardSource;
        internal ForegroundChange OnForeground;
        internal volatile bool Closed;
        internal readonly CancellationTokenSource Cancel=new CancellationTokenSource();
        internal readonly DispatcherTimer Timer=new DispatcherTimer();
        internal readonly Stopwatch Quiet=new Stopwatch();
        internal DraftSentence Pending;
        internal string VisibleAnswer;
        internal WritingMode Mode;
        internal CancellationTokenSource Review;
        internal Action Present;
        internal Rect Bounds=Rect.Empty, CaretBounds=Rect.Empty;
        internal bool Reading,Translating,Attempted,Replacing,SkipProofreading;
        internal int Revision,ReadFailures;
        internal WritingStatus Status;
    }
    WritingSession writing;
    void EndWriting() {
        var s=writing;
        if(s==null) return;
        writing=null; s.Closed=true; s.Timer.Stop();
        if(s.Status!=null) s.Status.Close();
        if(s.Editor!=null) s.Editor.Close();
        if(s.ForegroundHook!=IntPtr.Zero) UnhookWinEvent(s.ForegroundHook);
        if(s.CardSource!=null && !s.CardSource.IsDisposed) s.CardSource.RemoveHook(WritingMouseActivate);
        if(card!=null) {
            ClearWritingCard();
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
            if(s.Editor==null) { WritingFailure(s,"请在支持文本输入的编辑框中开启写作预览。");return; }
            s.OnForeground=(hook,evt,window,obj,child,thread,time)=>{
                // The event is queued. A click on a non-activating action can arrive after
                // Windows has already returned focus to the same editor.
                if(!s.Closed && window!=hwnd && Selection.GetForegroundWindow()!=hwnd) Dismiss();
            };
            s.ForegroundHook=SetWinEventHook(3,3,IntPtr.Zero,s.OnForeground,0,0,0);
            s.Timer.Interval=TimeSpan.FromMilliseconds(100);
            s.Timer.Tick+=(sender,args)=>RefreshWriting(s);
            UpdateMouse(); s.Timer.Start(); RefreshWriting(s);
        } catch(Exception) {WritingFailure(s,"无法读取此编辑框，写作预览已关闭。");}
    }
    void WritingFailure(WritingSession s,string message) {
        if(s.Closed) return;
        Dismiss();
        tray.ShowBalloonTip(2200,"译澈",message,System.Windows.Forms.ToolTipIcon.Info);
    }
    void Observe(WritingSession s,DraftEditor.Snapshot snapshot) {
        if(snapshot==null) {Dismiss();return;}
        if(snapshot.Retry) {
            if(++s.ReadFailures==1) {
                s.Pending=null;
                SetWritingMode(s,WritingMode.Idle);
                if(s.Status!=null) s.Status.Hide();
            }
            if(s.ReadFailures>=6) WritingFailure(s,"暂时无法读取输入框，请重新开启写作预览。");
            return;
        }
        s.ReadFailures=0;
        bool moved=s.Bounds!=snapshot.Bounds;
        s.Bounds=snapshot.Bounds;
        var source=card==null?null:PresentationSource.FromVisual(card);
        var target=(source ?? sink).CompositionTarget;
        var transform=target==null?System.Windows.Media.Matrix.Identity:target.TransformFromDevice;
        var caret=WritingPlacement.VisibleCaret(s.Bounds,snapshot.CaretBounds);
        if(!caret.IsEmpty && !WritingWorkArea(caret).Contains(caret)) caret=Rect.Empty;
        if(moved || WritingPlacement.CaretMoved(Rect.Transform(s.CaretBounds,transform),Rect.Transform(caret,transform))) {
            moved=true; s.CaretBounds=caret;
        }
        var sentence=snapshot.Composing ? null : snapshot.Sentence;
        if(s.Revision==0 || (s.Pending==null?sentence!=null:!s.Pending.Matches(sentence))) {
            s.Pending=sentence;
            SetWritingMode(s,EnglishProofreading.Detect(sentence==null?null:sentence.Text));
        }
        if(card!=null && card.IsVisible) {
            if(moved) Place();
        } else if(s.Present==null) {
            if(s.Status==null) s.Status=new WritingStatus();
            s.Status.Update(s.Bounds,caret,snapshot.Composing,
                s.Mode==WritingMode.Proofread && s.Translating && s.Attempted && s.Quiet.ElapsedMilliseconds>950);
        }
    }
    void SetWritingMode(WritingSession s,WritingMode mode) {
        s.Revision++; s.Mode=mode; s.Attempted=false; s.Quiet.Restart();
        s.VisibleAnswer=null; s.Present=null;
        if(s.Review!=null) s.Review.Cancel();
        ClearWritingCard();
    }
    void ChooseWritingMode(WritingMode mode) {
        var s=writing;
        if(s==null || s.Closed || s.Replacing || s.Pending==null) return;
        if(mode==WritingMode.Proofread) s.SkipProofreading=false;
        SetWritingMode(s,mode);
    }
    async void RefreshWriting(WritingSession s) {
        if(s.Closed || s.Reading || s.Replacing) return;
        s.Reading=true;
        int revision=s.Revision;
        // Present only results that were ready BEFORE this read, after checking the draft again.
        var present=s.Present;
        try {
            var shot=await Task.Run(()=>s.Editor.ReadPreview());
            if(s.Closed || s.Replacing || revision!=s.Revision) return;
            Observe(s,shot);
            if(s.Closed || s.Pending==null || shot.Composing) return;
            if(present!=null && present==s.Present) {
                s.Present=null; present();
            }
            if(s.Attempted || s.Translating || s.Quiet.ElapsedMilliseconds<500) return;
            s.Attempted=true;
            if(s.Mode==WritingMode.Choose)
                ShowWriting(s,"这句中英文混排，想怎样处理？");
            else if(s.Mode==WritingMode.Translate || (s.Mode==WritingMode.Proofread && !s.SkipProofreading))
                TranslateWriting(s);
        } catch(Exception) {WritingFailure(s,"输入框已变化，写作预览已关闭。");}
        finally {s.Reading=false;}
    }

    // Keep session feedback separate from the actionable card. The badge is
    // click-through and cannot take focus or intercept clicks on text behind it.
    sealed class WritingStatus : Window {
        readonly TextBlock label;
        readonly HwndSource source;
        internal WritingStatus() {
            Title="译澈 · 写作状态";
            WindowStyle=WindowStyle.None; ResizeMode=ResizeMode.NoResize;
            ShowActivated=false; ShowInTaskbar=false; Topmost=true;
            AllowsTransparency=true; Background=Brushes.Transparent;
            IsHitTestVisible=false; Focusable=false;
            Width=96; Height=27; UseLayoutRounding=true;
            bool contrast=SystemParameters.HighContrast;
            var row=new StackPanel {Orientation=Orientation.Horizontal,
                HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
            row.Children.Add(new System.Windows.Shapes.Ellipse {
                Width=7,Height=7,Margin=new Thickness(0,0,6,0),
                Fill=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(18,142,108))});
            label=new TextBlock {FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=12,
                Foreground=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(28,61,78))};
            row.Children.Add(label);
            Content=new Border {Child=row,CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),
                Background=contrast ? SystemColors.WindowBrush : new SolidColorBrush(Color.FromArgb(248,244,250,252)),
                BorderBrush=contrast ? SystemColors.WindowTextBrush : new SolidColorBrush(Color.FromRgb(181,208,218))};
            var hwnd=new WindowInteropHelper(this).EnsureHandle();
            source=HwndSource.FromHwnd(hwnd);
            const int NoActivate=0x08000000, Transparent=0x20, ToolWindow=0x80;
            SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|NoActivate|Transparent|ToolWindow);
        }
        internal void Update(Rect bounds,Rect caret,bool composing,bool checking) {
            string message=composing ? "等待上屏" : checking ? "英文检查中" : "写作已开启";
            if(label.Text!=message) label.Text=message;
            var transform=source.CompositionTarget.TransformFromDevice;
            var anchor=caret.IsEmpty?bounds:caret;
            var place=WritingPlacement.Calculate(Rect.Transform(anchor,transform),Rect.Transform(caret,transform),
                Rect.Transform(WritingWorkArea(anchor),transform),Width,Height);
            Left=place.Left; Top=place.Top;
            if(!IsVisible) Show();
        }
    }

    async Task<LocalTranslator.Availability> WritingModel(CancellationToken token) {
        var state=await translator.Detect(token);
        if(state==LocalTranslator.Availability.Stopped) {
            await translator.StartService(msg=>{},token);
            state=await translator.Detect(token);
        }
        return state;
    }
    async void TranslateWriting(WritingSession s) {
        int revision=s.Revision;
        bool proof=s.Mode==WritingMode.Proofread;
        s.Translating=true;
        using(var request=CancellationTokenSource.CreateLinkedTokenSource(s.Cancel.Token)) {
            // Cancelling Argos terminates its shared worker. Let it finish and discard stale output.
            if(proof || !useArgos) s.Review=request;
            var token=request.Token;
            try {
                string input=s.Pending.Text;
                WritingSuggestion suggestion;
                if(proof) {
                    var state=await WritingModel(token);
                    token.ThrowIfCancellationRequested();
                    if(state!=LocalTranslator.Availability.Ready) {
                        string details=state==LocalTranslator.Availability.MissingModel ?
                            "需要下载约 4.68 GB 的模型，请预留 6 GB。" :
                            "运行环境和模型共约 6.45 GB，请预留 13 GB。";
                        s.Present=()=>ShowWriting(s,"英文纠错需要本地模型。"+details,missing:true);
                        return;
                    }
                    suggestion=await translator.Proofread(input,token);
                } else {
                    ShowWriting(s,"正在翻译当前句…",busy:true);
                    string result=useArgos ? await argos.Translate(input,"英文",token) : await translator.Translate(input,"英文",msg=>{},token);
                    result=result.Trim();
                    if(result.Length==0 || result.Length>8000 || Array.Exists(result.ToCharArray(),char.IsControl))
                        throw new InvalidOperationException("引擎没有返回可替换的单句译文。");
                    suggestion=new WritingSuggestion(result);
                }
                if(!s.Closed && revision==s.Revision && suggestion!=null)
                    s.Present=()=>ShowWriting(s,suggestion.Text,suggestion);
            } catch(Exception ex) {
                if(!s.Closed && revision==s.Revision) {
                    string message=proof?"无法完成英文纠错，请检查本地模型后重试。":"翻译失败："+ex.Message;
                    s.Present=()=>ShowWriting(s,message,error:true);
                }
            } finally { s.Review=null; s.Translating=false; }
        }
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
                string draft=shown.Draft.Remove(shown.Start,shown.Text.Length).Insert(shown.Start,english);
                s.Pending=DraftSentence.At(draft,shown.Start+english.Length);
                SetWritingMode(s,WritingMode.Idle);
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
    DockPanel writingHeader;
    TextBlock writingTitle,writingShortcut,writingReason;
    Button writingTranslate,writingProofread,writingSkip,writingRetry;
    IntPtr WritingMouseActivate(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
        const int WM_MOUSEACTIVATE=0x0021, MA_NOACTIVATE=3;
        if(writing==null || message!=WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled=true;
        return new IntPtr(MA_NOACTIVATE);
    }
    void BindWritingCard(DockPanel layout,WrapPanel row) {
        writingHeader=(DockPanel)layout.FindName("WritingHeader");
        writingTitle=(TextBlock)layout.FindName("WritingTitle");
        writingShortcut=(TextBlock)layout.FindName("WritingShortcut");
        writingReason=(TextBlock)layout.FindName("WritingReason");
        writingTranslate=Action("中译英",()=>ChooseWritingMode(WritingMode.Translate));
        writingProofread=Action("英文纠错",()=>ChooseWritingMode(WritingMode.Proofread));
        writingRetry=Action("重试",()=>{ if(writing!=null) ChooseWritingMode(writing.Mode); });
        writingSkip=Action("本次跳过",()=>{
            if(writing==null) return;
            writing.SkipProofreading=true;
            ChooseWritingMode(WritingMode.Idle);
        });
        foreach(var button in new[]{writingTranslate,writingProofread,writingRetry,writingSkip}) {
            button.Focusable=false; button.Visibility=Visibility.Collapsed; row.Children.Add(button);
        }
    }
    void ClearWritingCard() {
        if(card==null) return;
        SetSpinner(false); card.Hide();
        writingHeader.Visibility=writingReason.Visibility=configure.Visibility=Visibility.Collapsed;
        writingTranslate.Visibility=writingProofread.Visibility=writingRetry.Visibility=writingSkip.Visibility=Visibility.Collapsed;
        writingReason.Text=writingTitle.Text=writingShortcut.Text="";
        body.Inlines.Clear();
    }
    string WritingShortcut() {
        if(!actionRegistered[ReplaceAction]) return "请在设置中绑定采纳键";
        uint mods=actionMods[ReplaceAction];
        return ((mods&2)!=0?"Ctrl + ":"")+((mods&1)!=0?"Alt + ":"")+((mods&4)!=0?"Shift + ":"")+
            KeyName(actionKeys[ReplaceAction])+"  采纳当前句";
    }
    void ShowCorrection(WritingSuggestion suggestion) {
        body.Inlines.Clear();
        int position=0;
        var deleted=new System.Collections.Generic.List<string>();
        foreach(var change in suggestion.Changes) {
            if(change.Start>position) body.Inlines.Add(suggestion.Text.Substring(position,change.Start-position));
            if(change.Length==0) deleted.Add(change.Before);
            else {
                var run=new System.Windows.Documents.Run(change.After) {
                    FontWeight=FontWeights.Bold, TextDecorations=TextDecorations.Underline
                };
                if(!SystemParameters.HighContrast) run.Background=new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromArgb(52,30,180,145));
                body.Inlines.Add(run);
            }
            position=change.Start+change.Length;
        }
        if(position<suggestion.Text.Length) body.Inlines.Add(suggestion.Text.Substring(position));
        writingReason.Text=(deleted.Count==0 ? "" : "删去「"+String.Join("、",deleted)+"」  ")+suggestion.Reason;
        writingReason.Visibility=Visibility.Visible;
    }
    void ShowWriting(WritingSession s,string message,WritingSuggestion suggestion=null,
                     bool busy=false,bool missing=false,bool error=false) {
        if(s.Closed) return;
        if(s.Status!=null && s.Status.IsVisible) s.Status.Hide();
        if(card==null) BuildCard();
        s.VisibleAnswer=suggestion==null ? null : suggestion.Text;
        SetSpinner(busy);
        language.Visibility=copy.Visibility=retry.Visibility=Visibility.Collapsed;
        configure.Visibility=missing || error ? Visibility.Visible : Visibility.Collapsed;
        writingRetry.Visibility=error ? Visibility.Visible : Visibility.Collapsed;
        writingSkip.Visibility=missing ? Visibility.Visible : Visibility.Collapsed;
        bool mixed=s.Pending!=null && EnglishProofreading.Mixed(s.Pending.Text);
        writingTranslate.Visibility=mixed && s.Mode!=WritingMode.Translate ? Visibility.Visible : Visibility.Collapsed;
        writingProofread.Visibility=mixed && s.Mode!=WritingMode.Proofread ? Visibility.Visible : Visibility.Collapsed;
        writingHeader.Visibility=Visibility.Visible;
        writingTitle.Text=s.Mode==WritingMode.Proofread?"英文纠错":s.Mode==WritingMode.Translate?"中译英":"写作预览";
        writingShortcut.Text=suggestion==null ? "" : WritingShortcut();
        writingReason.Visibility=Visibility.Collapsed;
        if(suggestion!=null && suggestion.Changes!=null) ShowCorrection(suggestion);
        else body.Text=message;
        scroll.ScrollToTop();
        if(!card.IsVisible) {
            var handle=new WindowInteropHelper(card).EnsureHandle();
            if(s.CardSource==null) {
                s.CardSource=HwndSource.FromHwnd(handle);
                s.CardSource.AddHook(WritingMouseActivate);
            }
            SetWindowLong(handle,-20,GetWindowLong(handle,-20)|0x08000000);
            card.Show(); UpdateMouse();
        }
        card.UpdateLayout(); Place();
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
    internal double Left,Top,TipLeft;
    internal bool Below;

    internal static Rect VisibleCaret(Rect bounds,Rect caret) {
        return !caret.IsEmpty && caret.Width>0 && caret.Height>0 && bounds.Contains(caret) ? caret : Rect.Empty;
    }
    internal static bool CaretMoved(Rect last,Rect next) {
        if(last.IsEmpty || next.IsEmpty) return last!=next;
        return Math.Abs(next.Top-last.Top)>=Math.Max(2,Math.Min(last.Height,next.Height)/2) ||
               Math.Abs(next.Left-last.Left)>=16;
    }
    static double Clamp(double value,double min,double max) {
        return Math.Max(min,Math.Min(value,max));
    }
    internal static WritingPlacement Calculate(Rect bounds,Rect caret,Rect area,double width,double height) {
        // Even a single-line composer may span the entire window. Keep the tip on
        // the insertion point, and keep a short draft under the left edge of the card.
        var active=VisibleCaret(bounds,caret);
        bool tracked=!active.IsEmpty && area.Contains(active);
        var anchor=tracked ? active : bounds;
        double center=anchor.Left+anchor.Width/2;
        double preferred=center-width/2;
        if(bounds.Width>width) {
            if(tracked) preferred=Clamp(center-width*.75,bounds.Left,bounds.Right-width);
            else { preferred=bounds.Left; center=bounds.Left+22; }
        }
        double left=Clamp(preferred,area.Left,area.Right-width);
        double above=anchor.Top-height-6;
        bool below=above<area.Top && area.Bottom-anchor.Bottom>anchor.Top-area.Top;
        return new WritingPlacement {
            Left=left, Top=Clamp(below?anchor.Bottom+6:above,area.Top,area.Bottom-height), Below=below,
            TipLeft=Clamp(center-left-8,12,width-38)
        };
    }
}
