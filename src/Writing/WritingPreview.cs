using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

partial class App {
    delegate void ForegroundChange(IntPtr hook,uint evt,IntPtr hwnd,int obj,int child,uint thread,uint time);
    [DllImport("user32")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr module,ForegroundChange callback,uint pid,uint thread,uint flags);
    [DllImport("user32")] static extern bool UnhookWinEvent(IntPtr hook);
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
        if(card!=null) { ClearWritingCard(); card.ProtectFocus(false); }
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
        var transform=target==null?Matrix.Identity:target.TransformFromDevice;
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
                    var state=await translator.Detect(token);
                    if(state==LocalTranslator.Availability.Stopped) state=await translator.StartAndDetect(msg=>{},token);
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
                    string path=GlossaryPath;
                    var termRequest=await Task.Run(()=>new TermTranslation(input,"英文",path,null),token);
                    token.ThrowIfCancellationRequested();
                    string result=termRequest.Exact!=null ? termRequest.Exact :
                        useArgos ? await termRequest.Basic(argos,token) : await termRequest.Enhanced(translator,null,msg=>{},token);
                    result=result.Trim();
                    if(!DraftSentence.ValidReplacement(result))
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
            for(int i=0;i<50 && Desktop.Modifiers()!=0;i++) {
                await Task.Delay(20);
                if(s.Closed) return;
            }
            if(Desktop.Modifiers()!=0 || revision!=s.Revision) return;
            bool ok=await Task.Run(()=>s.Editor.Replace(shown,english,()=>!s.Closed));
            if(s.Closed) return;
            if(!ok) {
                var fresh=await Task.Run(()=>s.Editor.Read());
                if(s.Closed) return;
                Observe(s,fresh);
                if(!s.Closed && revision==s.Revision && (fresh==null || !fresh.Composing))
                    WritingFailure(s,"无法确认当前句的替换范围，请重新开启预览。");
            } else {
                s.Pending=DraftSentence.At(shown.ReplaceWith(english),shown.Start+english.Length);
                SetWritingMode(s,WritingMode.Idle);
            }
        } catch(InvalidOperationException ex) {WritingFailure(s,ex.Message);}
          catch(Exception) {WritingFailure(s,"输入框已变化，请检查草稿后重新开启预览。");}
        finally {s.Replacing=false;}
    }
}
