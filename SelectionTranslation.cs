using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

partial class App {
    string GlossaryPath { get { return Path.Combine(Path.GetDirectoryName(config),"glossary.json"); } }
    Selection selectedRange;
    IntPtr selectedWindow;
    TermTranslation terms, initialTerms;
    string initialAnswer;
    Button contextAction;
    TextBlock termOrigin, termDetails, contextStatus;
    Expander termList;
    Border contextBar;
    bool readingContext;

    void BindTranslationTools(DockPanel layout) {
        termOrigin=(TextBlock)layout.FindName("TermOrigin");
        termDetails=(TextBlock)layout.FindName("TermDetails");
        termList=(Expander)layout.FindName("TermList");
        contextBar=(Border)layout.FindName("ContextBar");
        contextStatus=(TextBlock)layout.FindName("ContextStatus");
        contextAction=(Button)layout.FindName("ContextAction");
        contextAction.Click+=(s,e)=>RequestContext();
        card.SourceInitialized+=(s,e)=>((HwndSource)PresentationSource.FromVisual(card)).AddHook(SelectionMouseActivate);
    }
    IntPtr SelectionMouseActivate(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled) {
        // Keep focus (and the selection) in the original app throughout the click.
        const int WM_MOUSEACTIVATE=0x0021, MA_NOACTIVATE=3;
        if(message!=WM_MOUSEACTIVATE || selectedRange==null) return IntPtr.Zero;
        handled=true;
        return new IntPtr(MA_NOACTIVATE);
    }
    void ResetTerms() {
        terms=initialTerms=null;
        initialAnswer=null;
        readingContext=false;
        if(contextBar!=null) {
            contextBar.Visibility=termList.Visibility=contextStatus.Visibility=Visibility.Collapsed;
            termList.IsExpanded=false;
            termDetails.Text=termOrigin.Text=contextStatus.Text="";
        }
    }
    void ShowTranslationTools() {
        bool ready=answer!=null && writing==null;
        bool allow=ready && !isScreenshot && selectedRange!=null && selectedRange.CanReadContext;
        string label=ready && terms!=null ? terms.Label : "";
        bool details=ready && terms!=null && terms.HasDetails;
        termDetails.Text=details ? terms.Details : "";
        termList.Visibility=details ? Visibility.Visible : Visibility.Collapsed;
        termOrigin.Text=initialAnswer!=null ? (label=="" ? "已结合上下文" : "已结合上下文 · "+label)
            : allow && label=="" ? "仅用选区" : label;
        contextAction.Visibility=allow ? Visibility.Visible : Visibility.Collapsed;
        contextAction.IsEnabled=!readingContext;
        contextAction.Content=initialAnswer!=null ? "仅看选区" : readingContext ? "分析中…" : "结合上下文";
        contextAction.ToolTip=initialAnswer!=null ? "恢复刚才的选区译文" :
            "仅读取原选区同段前后各最多 160 个字符，在本机分析，不保存段落。";
        contextBar.Visibility=allow || termOrigin.Text!="" ? Visibility.Visible : Visibility.Collapsed;
        ContextNote(ready && terms!=null ? terms.Warning : null);
    }
    void ContextNote(string message) {
        contextStatus.Text=message??"";
        contextStatus.Visibility=String.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
    }

    async void RunTranslation() {
        if(source==null) return;
        Cancel();
        current=new CancellationTokenSource();
        var token=current.Token;
        ResetTerms();
        answer=null;
        Display("翻译中…");
        SetSpinner(true);
        string text=source, languageName=target, path=GlossaryPath;
        try {
            var request=await Task.Run(()=>new TermTranslation(text,languageName,path,null),token);
            token.ThrowIfCancellationRequested();
            string result=request.Exact;
            if(result==null) result=useArgos ? await request.Basic(argos,token) :
                await request.Enhanced(translator,null,s=>{if(!token.IsCancellationRequested)Display(s);},token);
            token.ThrowIfCancellationRequested();
            terms=request;
            answer=result;
            Display(answer);
        } catch(Exception ex) {
            if(token.IsCancellationRequested) return;
            Display("翻译失败。"+ex.Message);
            retry.Visibility=configure.Visibility=Visibility.Visible;
        }
    }
    async void RequestContext() {
        if(answer==null || writing!=null || isScreenshot || readingContext || selectedRange==null ||
            !selectedRange.CanReadContext) return;
        if(initialAnswer!=null) {
            answer=initialAnswer;
            terms=initialTerms;
            initialAnswer=null;
            initialTerms=null;
            termList.IsExpanded=false;
            Display(answer);
            return;
        }
        var range=selectedRange;
        var window=selectedWindow;
        Cancel();
        current=new CancellationTokenSource();
        var token=current.Token;
        readingContext=true;
        ShowTranslationTools();
        SetSpinner(true);
        string note=null;
        try {
            string paragraph=null;
            using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                var reading=timeout.Token;
                var read=Task.Run(()=>range.ReadContext(window,reading),reading);
                if(await Task.WhenAny(read,Task.Delay(1400,token))==read) paragraph=await read;
                else timeout.Cancel();
            }
            token.ThrowIfCancellationRequested();
            if(String.IsNullOrWhiteSpace(paragraph) || Selection.GetForegroundWindow()!=window) {
                note="未读到原选区的同段文字。请重新划词，或直接选中完整句子。";
                return;
            }
            string text=source, languageName=target, path=GlossaryPath;
            var request=await Task.Run(()=>new TermTranslation(text,languageName,path,paragraph),token);
            token.ThrowIfCancellationRequested();
            string result=request.Exact;
            if(result==null && useArgos && request.HasNewTerms(terms))
                result=await request.Basic(argos,token);
            if(result==null) {
                // The opt-in action can use an already-running model, never install or switch engines.
                var state=await translator.Detect(token);
                token.ThrowIfCancellationRequested();
                if(state!=LocalTranslator.Availability.Ready) {
                    note="未匹配到语境术语。可在「设置 → 组件管理」检查本地模型。";
                    return;
                }
                result=await request.Enhanced(translator,paragraph,s=>{},token);
            }
            token.ThrowIfCancellationRequested();
            initialAnswer=answer;
            initialTerms=terms;
            answer=result;
            terms=request;
            termList.IsExpanded=false;
            Display(answer);
        } catch(Exception) {
            note="语境分析未完成，已保留选区译文。";
        } finally {
            if(!token.IsCancellationRequested) {
                readingContext=false;
                SetSpinner(false);
                ShowTranslationTools();
                if(note!=null) ContextNote(note);
            }
        }
    }
}
