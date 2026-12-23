using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

partial class App {
    readonly SemaphoreSlim capture=new SemaphoreSlim(1,1);
    string source, target, answer, initialAnswer;
    CancellationTokenSource current;
    Selection selectedRange;
    IntPtr selectedWindow;
    TermTranslation terms, initialTerms;
    bool readingContext;
    bool CanRequestContext {
        get { return answer!=null && writing==null && !isScreenshot && selectedRange!=null && selectedRange.CanReadContext; }
    }

    void Cancel() {
        if(current==null) return;
        current.Cancel();
        current.Dispose();
        current=null;
    }
    CancellationToken NewRequest() {
        Cancel();
        current=new CancellationTokenSource();
        return current.Token;
    }
    Point AnchorAtCursor() {
        var cursor=System.Windows.Forms.Cursor.Position;
        anchor=new Point(cursor.X,cursor.Y+12);
        selectionTop=cursor.Y-12;
        return new Point(cursor.X,cursor.Y);
    }
    async void BeginSelection() {
        var original=Selection.GetForegroundWindow();
        Dismiss();
        var point=AnchorAtCursor();
        var token=NewRequest();
        try {
            Selection value;
            await capture.WaitAsync(token);
            try {
                var direct=Task.Run(()=>Selection.ReadDirect(original,point));
                value=await Task.WhenAny(direct,Task.Delay(650,token))==direct ? await direct : null;
                token.ThrowIfCancellationRequested();
                if(original!=Selection.GetForegroundWindow()) return;
                if(value==null) value=await CopySelection(original,token);
            } finally { capture.Release(); }
            token.ThrowIfCancellationRequested();
            if(value==null || string.IsNullOrWhiteSpace(value.Text)) {
                Display("未获取到选中文字，请重新选择。"); return;
            }
            if(value.Text.Length>4000) { Display("选区较长，请分段选择（每次最多 4000 个字符）。"); return; }
            if(!value.Bounds.IsEmpty) {
                anchor=new Point(value.Bounds.Left+Math.Min(26,value.Bounds.Width/2),value.Bounds.Bottom+6);
                selectionTop=value.Bounds.Top-6;
            }
            selectedRange=value.CanReadContext ? value : null;
            selectedWindow=original;
            TranslateSource(value.Text);
        } catch(OperationCanceledException) { }
        catch(Exception ex) {
            if(!token.IsCancellationRequested) Display("取词失败："+ex.Message);
        }
    }
    void TranslateSource(string text) {
        source=text;
        target=LocalTranslator.Target(text);
        RunTranslation();
    }
    void RunTranslation() { if(source!=null) Translate(false); }
    void RequestContext() {
        if(!CanRequestContext || readingContext) return;
        if(initialAnswer==null) { Translate(true); return; }
        answer=initialAnswer;
        terms=initialTerms;
        initialAnswer=null;
        initialTerms=null;
        termList.IsExpanded=false;
        Display(answer);
    }

    // Never request surrounding text on the default selection or screenshot path.
    async void Translate(bool withContext) {
        var token=NewRequest();
        if(withContext) {
            readingContext=true;
            ShowTranslationTools();
        } else {
            ResetTerms();
            answer=null;
            Display("翻译中…");
        }
        SetSpinner(true);
        string note=null;
        try {
            string paragraph=withContext ? await selectedRange.ReadContextAsync(selectedWindow,token) : null;
            token.ThrowIfCancellationRequested();
            if(withContext && string.IsNullOrWhiteSpace(paragraph)) {
                note="未读到原选区的同段文字。请重新划词，或直接选中完整句子。";
                return;
            }
            string text=source, languageName=target, path=GlossaryPath;
            var request=await Task.Run(()=>new TermTranslation(text,languageName,path,paragraph),token);
            token.ThrowIfCancellationRequested();
            string result=await request.Resolve(useArgos ? argos : null,translator,terms,paragraph,message=>{
                if(!withContext && !token.IsCancellationRequested) Display(message);
            },token);
            token.ThrowIfCancellationRequested();
            if(result==null) {
                note="未匹配到语境术语。可在「设置 → 组件管理」检查本地模型。";
                return;
            }
            if(withContext) {
                initialAnswer=answer;
                initialTerms=terms;
                termList.IsExpanded=false;
            }
            answer=result;
            terms=request;
            Display(answer);
        } catch(Exception ex) {
            if(token.IsCancellationRequested) return;
            if(withContext) note="语境分析未完成，已保留选区译文。";
            else {
                Display("翻译失败。"+ex.Message);
                retry.Visibility=configure.Visibility=Visibility.Visible;
            }
        } finally {
            if(withContext && !token.IsCancellationRequested) {
                readingContext=false;
                SetSpinner(false);
                ShowTranslationTools();
                if(note!=null) ContextNote(note);
            }
        }
    }
}
