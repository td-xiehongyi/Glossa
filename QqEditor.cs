using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using QQAutomation;

internal sealed class DraftSentence {
    internal readonly string Draft, Text;
    internal readonly int Start;
    internal DraftSentence(string draft, int start, int end) {
        Draft = draft; Start = start; Text = draft.Substring(start, end - start);
    }
    internal bool Matches(DraftSentence next) {
        return next != null && Draft == next.Draft && Start == next.Start && Text == next.Text;
    }
    static bool Break(char c) { return "。！？!?．.\r\n".IndexOf(c) >= 0; }
    static bool EndsSentence(string draft,int i) {
        char c=draft[i];
        if(c=='.' && i>0 && i+1<draft.Length && draft[i-1]<128 && draft[i+1]<128 &&
           char.IsLetterOrDigit(draft[i-1]) && char.IsLetterOrDigit(draft[i+1])) return false;
        return Break(c);
    }
    static bool Closing(char c) { return "”’」』】）)]".IndexOf(c) >= 0; }
    internal static DraftSentence At(string draft, int caret) {
        if (caret < 0 || caret > draft.Length) return null;
        // Empty space after a newline belongs to the new paragraph.
        int start = 0;
        for (int i = 0; i < draft.Length;) {
            if (draft[i] == '\r' || draft[i] == '\n') { start = ++i; continue; }
            start = i;
            while (i < draft.Length && !EndsSentence(draft,i)) i++;
            while (i < draft.Length && Break(draft[i]) && draft[i] != '\r' && draft[i] != '\n') i++;
            while (i < draft.Length && Closing(draft[i])) i++;
            int end = i;
            if (caret >= start && caret <= end) {
                while (start < end && char.IsWhiteSpace(draft[start])) start++;
                while (end > start && char.IsWhiteSpace(draft[end-1])) end--;
                return end > start ? new DraftSentence(draft,start,end) : null;
            }
        }
        return null;
    }
}

// Events describe the IME operation. GetActiveComposition describes a cached
// range in the document, which Chromium can retain even after a commit.
internal sealed class QqComposition {
    sealed class Notice {
        internal bool Pending;
        internal string Text;
        internal long Time;
        internal string ResidualText;
        internal volatile string CommittedDraft;
    }
    Notice latest;

    internal void Changed(bool pending,string text,long time,Func<string> readRange,Func<string> readDraft) {
        var notice=new Notice{Pending=pending && !string.IsNullOrEmpty(text),Text=text,Time=time};
        Volatile.Write(ref latest,notice);
        if(!notice.Pending) {
            // A finalized range can even look like pinyin in a mixed-language draft.
            // Bind that exception to the exact document and range seen at commit.
            notice.ResidualText=readRange();
            if(IsPhonetic(notice.ResidualText)) notice.CommittedDraft=readDraft();
        }
    }
    internal bool IsActive(Func<string> readRange,long now,Func<string> readDraft) {
        var notice=Volatile.Read(ref latest);
        string rangeText=readRange();
        if(notice!=Volatile.Read(ref latest)) return true;
        if(notice!=null && notice.Pending) {
            if(rangeText==notice.Text) return true;
            // Allow the range to catch up with a new event across the UIA calls.
            // Matching preedit stays active however long the user considers a candidate.
            if(now-notice.Time<Stopwatch.Frequency/4) return true;
            if(Interlocked.CompareExchange(ref latest,null,notice)!=notice) return true;
        } else if(notice!=null) {
            var committed=notice.CommittedDraft;
            if(committed!=null) {
                if(rangeText==notice.ResidualText && readDraft()==committed)
                    return Volatile.Read(ref latest)!=notice;
                if(Interlocked.CompareExchange(ref latest,null,notice)!=notice) return true;
            }
        }
        // A session can start mid-composition, and some providers omit events.
        // QQ reports the phonetic text even when its document offsets are wrong.
        // Inspect the whole range: a Latin initial alone is common in mixed drafts.
        return IsPhonetic(rangeText);
    }
    static bool IsPhonetic(string rangeText) {
        bool phonetic=false;
        foreach(char c in rangeText ?? "") {
            if((c>='a' && c<='z') || (c>='A' && c<='Z') ||
               (c>='\u3105' && c<='\u312f') || "üÜāáǎàēéěèīíǐìōóǒòūúǔùǖǘǚǜ".IndexOf(c)>=0) phonetic=true;
            else if(" '’12345ˉˊˇˋ˙".IndexOf(c)<0) return false;
        }
        return phonetic;
    }
}

internal sealed class QqEditor {
    const int TextPatternId = 10014, TextEditPatternId = 10032, ClassProperty = 30012;
    const int DraftLimit = 16000;
    const TextPatternRangeEndpoint Start = (TextPatternRangeEndpoint)0, End = (TextPatternRangeEndpoint)1;
    readonly IUIAutomationElement editor, header, contact;
    readonly string conversation;
    internal readonly IntPtr Window;
    IUIAutomationTextPattern Text { get { return (IUIAutomationTextPattern)editor.GetCurrentPattern(TextPatternId); } }
    IUIAutomationTextEditPattern Composition { get { return (IUIAutomationTextEditPattern)editor.GetCurrentPattern(TextEditPatternId); } }

    readonly QqComposition ime=new QqComposition();
    readonly Stack<Action> unsubscribe=new Stack<Action>();
    string RangeText() {
        var active=Composition.GetActiveComposition();
        return active==null?null:active.GetText(DraftLimit+1);
    }
    string BoundedDraft() {
        var draft=Text.DocumentRange.GetText(DraftLimit+1);
        return draft!=null && draft.Length<=DraftLimit?draft:null;
    }
    bool IsComposing() {
        return ime.IsActive(RangeText,Stopwatch.GetTimestamp(),BoundedDraft);
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class EditHandler : IUIAutomationTextEditTextChangedEventHandler,IUIAutomationEventHandler {
        readonly QqEditor owner;
        internal EditHandler(QqEditor owner) {this.owner=owner;}
        public void HandleTextEditTextChangedEvent(IUIAutomationElement sender,TextEditChangeType kind,string[] strings) {
            bool pending=kind==TextEditChangeType.TextEditChangeType_Composition;
            try {
                owner.ime.Changed(pending,strings==null?null:string.Concat(strings),Stopwatch.GetTimestamp(),
                                  owner.RangeText,owner.BoundedDraft);
            } catch(COMException) {} // Closing the QQ editor can invalidate these ranges.
        }
        // Older Chromium versions only emit the IME events if TextChanged also has a listener.
        public void HandleAutomationEvent(IUIAutomationElement sender,int eventId) {}
    }
    void Subscribe(IUIAutomation3 api) {
        const int TextChangedEvent=20015;
        const TreeScope scope=TreeScope.TreeScope_Element;
        var changes=new EditHandler(this);
        bool complete=false;
        try {
            api.AddAutomationEventHandler(TextChangedEvent,editor,scope,null,changes);
            unsubscribe.Push(()=>api.RemoveAutomationEventHandler(TextChangedEvent,editor,changes));
            foreach(var kind in new[]{TextEditChangeType.TextEditChangeType_Composition,TextEditChangeType.TextEditChangeType_CompositionFinalized}) {
                var handler=new EditHandler(this);
                api.AddTextEditTextChangedEventHandler(editor,scope,kind,null,handler);
                unsubscribe.Push(()=>api.RemoveTextEditTextChangedEventHandler(editor,handler));
            }
            complete=true;
        } catch(COMException) {
            // A provider that cannot register events can still expose text ranges.
        } finally {if(!complete) Unsubscribe();}
    }
    void Unsubscribe() {
        while(unsubscribe.Count!=0) {
            try {unsubscribe.Pop()();} catch(COMException) {}
        }
    }
    // UIA requires serialized event registration/removal on a non-UI thread.
    static readonly Lazy<Dispatcher> eventThread=new Lazy<Dispatcher>(()=>{
        var ready=new TaskCompletionSource<Dispatcher>();
        var thread=new Thread(()=>{ready.SetResult(Dispatcher.CurrentDispatcher); Dispatcher.Run();});
        thread.IsBackground=true;
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return ready.Task.Result;
    });
    internal static Task<QqEditor> OpenAsync(IntPtr window) {
        return eventThread.Value.InvokeAsync(()=>Open(window)).Task;
    }
    internal void Close() {eventThread.Value.BeginInvoke(new Action(Unsubscribe));}

    QqEditor(IntPtr window, IUIAutomationElement input, IUIAutomationElement title, IUIAutomationElement selected) {
        Window=window; editor=input; header=title; contact=selected;
        conversation=header.CurrentName;
        // QQ exposes document ranges on TextPattern and IME state on TextEditPattern.
        if (Text==null || Composition==null || string.IsNullOrWhiteSpace(conversation)) throw new InvalidOperationException("无法确认当前 QQ 会话或输入法状态。");
    }
    static bool HasClass(IUIAutomationElement element,string name) {
        return element!=null && (element.CurrentClassName ?? "").Split(' ').Contains(name);
    }
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
    internal static bool IsQq(IntPtr window) {
        if (window==IntPtr.Zero || IsIconic(window) || !IsWindowVisible(window)) return false;
        try { using(var proc=Process.GetProcessById((int)Selection.Pid(window)))
            return string.Equals(proc.ProcessName,"QQ",StringComparison.OrdinalIgnoreCase);
        } catch(ArgumentException) { return false; }
    }
    static QqEditor Open(IntPtr window) {
        if (!IsQq(window) || window!=Selection.GetForegroundWindow()) return null;
        var api=(IUIAutomation)new CUIAutomation8();
        var options=(IUIAutomation2)api;
        options.ConnectionTimeout=600; options.TransactionTimeout=600;
        var root=api.ElementFromHandle(window);
        var input=api.GetFocusedElement();
        // The global UIA focus sometimes reports the desktop while QQ's own
        // provider correctly marks its focused editor. Scope the fallback to this window.
        if (!HasClass(input,"ExEditor-qq-msg-editor")) {
            var editorClass=api.CreatePropertyConditionEx(ClassProperty,"ExEditor-qq-msg-editor",(PropertyConditionFlags)2);
            var focused=api.CreatePropertyCondition(30008,true);
            input=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreateAndCondition(editorClass,focused));
        }
        if (!HasClass(input,"ExEditor-qq-msg-editor") || input.CurrentIsPassword!=0 || input.CurrentHasKeyboardFocus==0) return null;
        // The Chrome renderer can live in a child process. Verify tree ancestry, not process-name heuristics.
        var walker=api.RawViewWalker;
        var ancestor=input;
        for (int depth=0; ancestor!=null && depth<64; depth++) {
            if (api.CompareElements(ancestor,root)!=0) break;
            ancestor=walker.GetParentElement(ancestor);
        }
        if (ancestor==null || api.CompareElements(ancestor,root)==0) return null;
        var title=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreatePropertyCondition(ClassProperty,"chat-header__contact-name"));
        if(title==null) return null;
        var selected=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreatePropertyConditionEx(ClassProperty,"recent-contact-item--selected",(PropertyConditionFlags)2));
        var result=new QqEditor(window,input,title,selected);
        result.Subscribe((IUIAutomation3)api);
        return result;
    }
    bool SameEditor() {
        return Window==Selection.GetForegroundWindow() && !IsIconic(Window) && editor.CurrentIsOffscreen==0 && editor.CurrentHasKeyboardFocus!=0 &&
            editor.CurrentIsPassword==0 &&
            header.CurrentName==conversation && (contact==null || HasClass(contact,"recent-contact-item--selected"));
    }
    internal sealed class Snapshot {
        internal DraftSentence Sentence;
        internal bool Composing;
        internal Rect Bounds;
    }
    internal Snapshot Read() {
        if (!SameEditor()) return null;
        var rect=editor.CurrentBoundingRectangle;
        if (rect.right<=rect.left || rect.bottom<=rect.top) return null;
        var bounds=new Rect(rect.left,rect.top,rect.right-rect.left,rect.bottom-rect.top);
        var shot=new Snapshot{Bounds=bounds,Composing=IsComposing()};
        if (shot.Composing) return shot;
        var selection=Text.GetSelection();
        if (selection==null || selection.Length!=1) return shot;
        var caret=selection.GetElement(0);
        if (caret.CompareEndpoints(Start,caret,End)!=0) return shot;
        var doc=Text.DocumentRange;
        string draft=doc.GetText(DraftLimit+1);
        if (draft==null || draft.Length>DraftLimit) return shot;
        doc.MoveEndpointByRange(End,caret,Start);
        string prefix=doc.GetText(DraftLimit+1);
        if (!draft.StartsWith(prefix,StringComparison.Ordinal)) return shot;
        var sentence=DraftSentence.At(draft,prefix.Length);
        if(sentence!=null && sentence.Text.Length<=4000 && LocalTranslator.Target(sentence.Text)=="英文") shot.Sentence=sentence;
        return shot;
    }
    IUIAutomationTextRange FindSentence(DraftSentence sentence) {
        var doc=Text.DocumentRange;
        var remaining=doc.Clone();
        while (true) {
            var match=remaining.FindText(sentence.Text,0,0);
            if (match==null) return null;
            var prefix=doc.Clone();
            prefix.MoveEndpointByRange(End,match,Start);
            int offset=prefix.GetText(DraftLimit+1).Length;
            if (offset==sentence.Start) return match;
            if (offset>sentence.Start || remaining.CompareEndpoints(Start,match,End)>=0) return null;
            remaining.MoveEndpointByRange(Start,match,End);
        }
    }
    internal bool Replace(DraftSentence shown,string english,Func<bool> stillActive) {
        if (string.IsNullOrWhiteSpace(english) || english.Length>8000 || english.Any(char.IsControl)) return false;
        var current=Read();
        if (current==null || !shown.Matches(current.Sentence)) return false;
        var range=FindSentence(shown);
        if (range==null || !stillActive() || !SameEditor() || IsComposing()) return false;
        var caret=Text.GetSelection().GetElement(0).Clone();
        range.Select();
        bool typed=false;
        try {
            // Chromium publishes its new selection asynchronously and can represent
            // the same visual end offset with two different DOM endpoints.
            bool confirmed=false;
            for(int attempt=0;attempt<12;attempt++) {
                if(!stillActive() || !SameEditor() || IsComposing()) return false;
                var doc=Text.DocumentRange;
                if(doc.GetText(DraftLimit+1)!=shown.Draft) return false;
                var selected=Text.GetSelection();
                if(selected!=null && selected.Length==1) {
                    var actual=selected.GetElement(0);
                    doc.MoveEndpointByRange(End,actual,Start);
                    if(doc.GetText(DraftLimit+1).Length==shown.Start && actual.GetText(4001)==shown.Text) {
                        confirmed=true; break;
                    }
                }
                System.Threading.Thread.Sleep(15);
            }
            if(!confirmed) throw new InvalidOperationException("QQ 未确认当前句选区。");
            // One SendInput batch contains only Unicode characters, never a send-message key.
            var input=new Input[english.Length*2];
            for(int i=0;i<english.Length;i++) {
                input[i*2]=Key(english[i],4); input[i*2+1]=Key(english[i],6);
            }
            if(!SameEditor() || IsComposing() || !stillActive() || Window!=Selection.GetForegroundWindow()) return false;
            uint count=SendInput((uint)input.Length,input,Marshal.SizeOf(typeof(Input)));
            typed=count>0;
            if(count!=input.Length) throw new InvalidOperationException("QQ 没有收到完整的文字输入。");
            string expected=shown.Draft.Remove(shown.Start,shown.Text.Length).Insert(shown.Start,english);
            for(int attempt=0;attempt<20;attempt++) {
                if(!stillActive() || !SameEditor()) return false;
                if(Text.DocumentRange.GetText(DraftLimit+1)==expected) return true;
                System.Threading.Thread.Sleep(20);
            }
            throw new InvalidOperationException("QQ 未确认草稿已替换。");
        } finally {
            if(!typed && stillActive() && SameEditor() && !IsComposing() && Text.DocumentRange.GetText(DraftLimit+1)==shown.Draft) {
                var selection=Text.GetSelection();
                if(selection!=null && selection.Length==1 && selection.GetElement(0).GetText(4001)==shown.Text) caret.Select();
            }
        }
    }
    [StructLayout(LayoutKind.Sequential)] struct KeyboardInput { public ushort vk,scan; public uint flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int x,y; public uint data,flags,time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion {
        [FieldOffset(0)] public KeyboardInput keyboard;
        [FieldOffset(0)] public MouseInput mouse;
    }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint type; public InputUnion data; }
    static Input Key(char character,uint flags) {
        return new Input{type=1,data=new InputUnion{keyboard=new KeyboardInput{scan=character,flags=flags}}};
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] input,int size);
}
