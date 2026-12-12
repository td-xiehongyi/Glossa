using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using QQAutomation;

internal abstract class DraftEditor {
    protected const int TextPatternId=10014, TextPattern2Id=10024, TextEditPatternId=10032;
    const int DraftLimit=16000;
    const TextPatternRangeEndpoint Start=(TextPatternRangeEndpoint)0, End=(TextPatternRangeEndpoint)1;
    internal readonly IntPtr Window;
    protected readonly IUIAutomationElement editor;
    protected IUIAutomationTextPattern Text;
    protected readonly IUIAutomationTextEditPattern Composition;
    protected readonly DraftDesktop desktop;

    protected DraftEditor(IntPtr window,IUIAutomationElement editor,DraftDesktop desktop) {
        Window=window; this.editor=editor;
        Text=(IUIAutomationTextPattern)OptionalPattern(editor,TextPatternId);
        Composition=(IUIAutomationTextEditPattern)OptionalPattern(editor,TextEditPatternId);
        this.desktop=desktop;
        ime=new QqComposition(ConfirmCommittedEnglish);
    }
    protected static object OptionalPattern(IUIAutomationElement input,int pattern) {
        try { return input.GetCurrentPattern(pattern); }
        catch(COMException ex) {
            if(ex.ErrorCode!=unchecked((int)0x80040204)) throw; // UIA_E_NOTSUPPORTED
            return null;
        }
    }
    protected abstract bool SameEditor();

    readonly QqComposition ime;
    protected virtual bool ConfirmCommittedEnglish(string rangeText) { return false; }
    readonly Stack<Action> unsubscribe=new Stack<Action>();
    string RangeText() {
        // Chromium may replace the input method provider together with an empty paragraph.
        // A previously cached Latin range must not keep a committed word in preedit.
        var current=(IUIAutomationTextEditPattern)OptionalPattern(editor,TextEditPatternId);
        if(current==null) throw new COMException("暂时无法确认输入法状态。");
        var active=current.GetActiveComposition();
        return active==null?null:active.GetText(DraftLimit+1);
    }
    protected string BoundedDraft() {
        var draft=Text.DocumentRange.GetText(DraftLimit+1);
        return draft!=null && draft.Length<=DraftLimit?draft:null;
    }
    bool IsComposing() {
        if(Composition==null) return desktop.ImmActive(Window);
        return ime.IsActive(RangeText,Stopwatch.GetTimestamp(),BoundedDraft);
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class EditHandler : IUIAutomationTextEditTextChangedEventHandler,IUIAutomationEventHandler {
        readonly DraftEditor owner;
        internal EditHandler(DraftEditor owner) {this.owner=owner;}
        public void HandleTextEditTextChangedEvent(IUIAutomationElement sender,TextEditChangeType kind,string[] strings) {
            bool pending=kind==TextEditChangeType.TextEditChangeType_Composition;
            try {
                owner.ime.Changed(pending,strings==null?null:string.Concat(strings),Stopwatch.GetTimestamp(),
                                  owner.RangeText,owner.BoundedDraft);
            } catch(COMException) {} // Closing the editor can invalidate these ranges.
        }
        // Older Chromium versions only emit the IME events if TextChanged also has a listener.
        public void HandleAutomationEvent(IUIAutomationElement sender,int eventId) {}
    }
    protected void Subscribe(IUIAutomation3 api) {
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
    protected void Unsubscribe() {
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
    [DllImport("user32.dll")] protected static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] protected static extern bool IsWindowVisible(IntPtr hwnd);
    internal static bool ActiveWindow(IntPtr window) {
        return window!=IntPtr.Zero && window==Selection.GetForegroundWindow() && IsWindowVisible(window) && !IsIconic(window);
    }
    protected static bool InWindow(IUIAutomation api,IUIAutomationElement root,IUIAutomationElement input) {
        var walker=api.RawViewWalker;
        for(var item=input;item!=null;item=walker.GetParentElement(item))
            if(api.CompareElements(item,root)!=0) return true;
        return false;
    }
    internal static Task<DraftEditor> OpenAsync(IntPtr window) {
        return eventThread.Value.InvokeAsync(()=>Open(window)).Task;
    }
    static DraftEditor Open(IntPtr window) {
        if(!ActiveWindow(window)) return null;
        using(var self=Process.GetCurrentProcess())
            if(Selection.Pid(window)==self.Id) return null;
        var api=(IUIAutomation)new CUIAutomation8();
        var options=(IUIAutomation2)api;
        options.ConnectionTimeout=600; options.TransactionTimeout=600;
        var root=api.ElementFromHandle(window);
        if(root==null) return null;
        DraftEditor result=QqEditor.IsQq(window) ? (DraftEditor)QqEditor.TryOpen(window,api,root,DraftDesktop.Native) :
            UiaDraftEditor.TryOpen(window,api,root,DraftDesktop.Native);
        if(result==null || !result.SameEditor()) return null;
        if(result.Composition!=null) result.Subscribe((IUIAutomation3)api);
        return result;
    }
    internal void Close() {
        if(Composition!=null) eventThread.Value.BeginInvoke(new Action(Unsubscribe));
    }

    internal sealed class Snapshot {
        internal DraftSentence Sentence;
        internal bool Composing, Retry;
        internal Rect Bounds=Rect.Empty, CaretBounds=Rect.Empty;
    }
    internal Snapshot ReadPreview() {
        try { return Read(); }
        catch(COMException) {
            // UIA can invalidate a range between two calls during a DOM update.
            // Retry only the original editor. Never retry a write.
            return desktop.Active(Window) ? new Snapshot{Retry=true} : null;
        }
    }
    IUIAutomationTextRange InsertionPoint() {
        var selection=Text.GetSelection();
        if(selection!=null && selection.Length>0) {
            if(selection.Length!=1) return null;
            var range=selection.GetElement(0);
            return range!=null && range.CompareEndpoints(Start,range,End)==0 ? range : null;
        }
        // Some providers omit the degenerate selection while rebuilding an editable paragraph.
        // Never substitute the caret for a real selection or an inactive editor.
        var extended=(IUIAutomationTextPattern2)OptionalPattern(editor,TextPattern2Id);
        if(extended==null) return null;
        int active;
        var caret=extended.GetCaretRange(out active);
        return active!=0 && caret!=null && caret.CompareEndpoints(Start,caret,End)==0 ? caret : null;
    }
    static Rect ReadCaretBounds(IUIAutomationTextRange caret) {
        try {
            var values=caret.GetBoundingRectangles();
            if(values!=null && values.Length>=4 && values.Take(4).All(v=>!double.IsNaN(v) && !double.IsInfinity(v)) &&
               values[2]>=0 && values[3]>0) return new Rect(values[0],values[1],Math.Max(1,values[2]),values[3]);
        } catch(COMException) {} // Geometry is optional even when text ranges work.
        return Rect.Empty;
    }
    internal Snapshot Read() {
        if (!SameEditor()) return null;
        var rect=editor.CurrentBoundingRectangle;
        if (rect.right<=rect.left || rect.bottom<=rect.top) return new Snapshot{Retry=true};
        var bounds=new Rect(rect.left,rect.top,rect.right-rect.left,rect.bottom-rect.top);
        // Rich editors can replace their empty paragraph on the first keystroke.
        // Resolve its current text provider without changing the identity of the focused editor.
        var current=(IUIAutomationTextPattern)OptionalPattern(editor,TextPatternId);
        if(current==null) return new Snapshot{Retry=true};
        Text=current;
        var shot=new Snapshot{Bounds=bounds,Composing=IsComposing()};
        var caret=InsertionPoint();
        if(caret==null) return shot;
        shot.CaretBounds=ReadCaretBounds(caret);
        if(!shot.Composing) shot.Sentence=ReadSentence(caret);
        return shot;
    }
    protected DraftSentence ReadSentence(IUIAutomationTextRange caret) {
        var doc=Text.DocumentRange;
        string draft=doc.GetText(DraftLimit+1);
        if (string.IsNullOrWhiteSpace(draft) || draft.Length>DraftLimit) return null;
        var before=doc.Clone();
        before.MoveEndpointByRange(End,caret,Start);
        string prefix=before.GetText(DraftLimit+1);
        if (prefix==null || !draft.StartsWith(prefix,StringComparison.Ordinal)) return null;
        var sentence=DraftSentence.At(draft,prefix.Length);
        return sentence!=null && sentence.Text.Length<=4000 ? sentence : null;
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
        if (shown==null || string.IsNullOrWhiteSpace(english) || english.Length>8000 || english.Any(char.IsControl)) return false;
        var current=Read();
        if (current==null || !shown.Matches(current.Sentence)) return false;
        var range=FindSentence(shown);
        if (range==null || !stillActive() || !SameEditor() || IsComposing()) return false;
        var insertion=InsertionPoint();
        if(insertion==null) return false;
        var caret=insertion.Clone();
        bool typed=false;
        try {
            range.Select();
            for(int attempt=0;attempt<12;attempt++) {
                if(!stillActive() || !SameEditor() || IsComposing()) return false;
                if(SelectionMatches(shown)) {
                    if(!SameEditor() || IsComposing() || !SelectionMatches(shown) ||
                       !stillActive() || !desktop.Active(Window)) return false;
                    uint count=desktop.Send(english);
                    typed=count>0;
                    if(count!=english.Length*2) throw new InvalidOperationException("编辑器没有收到完整的文字输入。");
                    break;
                }
                if(attempt<11) Thread.Sleep(15);
            }
            if(!typed) return false;
            string expected=shown.Draft.Remove(shown.Start,shown.Text.Length).Insert(shown.Start,english);
            for(int attempt=0;attempt<20;attempt++) {
                if(!stillActive() || !SameEditor()) return false;
                if(Text.DocumentRange.GetText(expected.Length+1)==expected) return true;
                Thread.Sleep(20);
            }
            throw new InvalidOperationException("编辑器未确认草稿已替换。");
        } finally {
            if(!typed && stillActive() && SameEditor() && !IsComposing() && BoundedDraft()==shown.Draft) caret.Select();
        }
    }
    bool SelectionMatches(DraftSentence shown) {
        var doc=Text.DocumentRange;
        if(doc.GetText(DraftLimit+1)!=shown.Draft) return false;
        var selection=Text.GetSelection();
        if(selection==null || selection.Length!=1) return false;
        var actual=selection.GetElement(0);
        if(actual.GetText(4001)!=shown.Text) return false;
        doc.MoveEndpointByRange(End,actual,Start);
        if(doc.GetText(DraftLimit+1).Length!=shown.Start) return false;
        doc.MoveEndpointByRange(End,actual,End);
        return doc.GetText(DraftLimit+1).Length==shown.Start+shown.Text.Length;
    }
    internal static uint SendUnicode(string english) {
        var input=new Input[english.Length*2];
        for(int i=0;i<english.Length;i++) {
            input[i*2]=Key(english[i],4); input[i*2+1]=Key(english[i],6);
        }
        return SendInput((uint)input.Length,input,Marshal.SizeOf(typeof(Input)));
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

internal sealed class UiaDraftEditor : DraftEditor {
    const int ValuePatternId=10002, ReadOnlyAttribute=40015, EditControlType=50004;
    readonly IUIAutomation api;
    readonly IUIAutomationElement root;

    UiaDraftEditor(IntPtr window,IUIAutomation api,IUIAutomationElement root,IUIAutomationElement input,
                   DraftDesktop desktop) : base(window,input,desktop) {
        this.api=api; this.root=root;
    }
    // ValuePattern alone can include preedit. Require an English clause AND a
    // complete Latin word with a non-pinyin ending or internal consonant cluster.
    // Check the active word itself: an English prefix must not clear a new "ni hao".
    static readonly Regex LatinRange=new Regex(@"\A[A-Za-z]+(?: +[A-Za-z]+)*\z");
    static readonly Regex EnglishWord=new Regex(@"[bcdfhjklmpqstvwxyz]\z|[bcdfhjklmpqstvwxyz][bcdfgjklmnpqrstvwxyz]");
    static readonly Regex EnglishContext=new Regex(@"\b(i|we|he|she|you|they|the|this|that|is|am|are|was|were|and|to|of|at|it|in|my|your|for|with|have|has|will|can)\b",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    protected override bool ConfirmCommittedEnglish(string rangeText) {
        string fragment=rangeText.Trim(' ');
        if(fragment.Length<3 || fragment.Length>4000 || !LatinRange.IsMatch(fragment)) return false;
        string last=fragment.Substring(fragment.LastIndexOf(' ')+1).ToLowerInvariant();
        if(last.Length<3 || last.IndexOfAny(new[]{'a','e','i','o','u'})<0 || !EnglishWord.IsMatch(last)) return false;
        if(desktop.ImmActive(Window)) return false;
        var selection=Text.GetSelection();
        if(selection==null || selection.Length!=1) return false;
        var sentence=ReadSentence(selection.GetElement(0));
        if(sentence==null || !EnglishContext.IsMatch(sentence.Text)) return false;
        string clause=sentence.Text.TrimEnd('.','!','?').Replace(',',' ');
        if(!clause.Contains(" ") || !LatinRange.IsMatch(clause) ||
           !(" "+clause+" ").Contains(" "+fragment+" ")) return false;
        var value=(IUIAutomationValuePattern)OptionalPattern(editor,ValuePatternId);
        string reported=value==null ? null : value.CurrentValue;
        return reported!=null && reported.TrimEnd('\r','\n')==sentence.Draft.TrimEnd('\r','\n') &&
               BoundedDraft()==sentence.Draft && !desktop.ImmActive(Window);
    }
    static IUIAutomationElement Focused(IUIAutomation api,IUIAutomationElement root) {
        var focus=api.GetFocusedElement();
        if(focus==null || api.CompareElements(focus,api.GetRootElement())!=0 || api.CompareElements(focus,root)!=0) {
            var child=root.FindFirst(TreeScope.TreeScope_Descendants,api.CreatePropertyCondition(30008,true));
            if(child!=null) return child;
        }
        return focus;
    }
    static bool Available(IUIAutomationElement input) {
        return input!=null && input.CurrentIsPassword==0 && input.CurrentHasKeyboardFocus!=0 &&
               input.CurrentIsEnabled!=0 && input.CurrentIsOffscreen==0;
    }
    bool Writable() {
        var value=(IUIAutomationValuePattern)OptionalPattern(editor,ValuePatternId);
        if(value!=null) return value.CurrentIsReadOnly==0;
        // Rich editors may expose only TextPattern. A mixed document can contain protected ranges.
        object readOnly=Text.DocumentRange.GetAttributeValue(ReadOnlyAttribute);
        if(readOnly is bool) return !(bool)readOnly;
        var selection=Text.GetSelection();
        if(selection!=null && selection.Length==1) {
            readOnly=selection.GetElement(0).GetAttributeValue(ReadOnlyAttribute);
            if(readOnly is bool) return !(bool)readOnly;
        }
        return editor.CurrentControlType==EditControlType;
    }
    internal static UiaDraftEditor TryOpen(IntPtr window,IUIAutomation api,IUIAutomationElement root,
                                           DraftDesktop desktop) {
        var input=Focused(api,root);
        if(!Available(input) || !InWindow(api,root,input)) return null;
        var result=new UiaDraftEditor(window,api,root,input,desktop);
        return result.Text!=null && result.Writable() ? result : null;
    }
    protected override bool SameEditor() {
        if(!desktop.Active(Window) || !Available(editor)) return false;
        var focus=Focused(api,root);
        return focus!=null && api.CompareElements(focus,editor)!=0 && Writable();
    }
}

// Native desktop operations are the boundary between UIA range inspection and real keyboard input.
internal sealed class DraftDesktop {
    internal static readonly DraftDesktop Native=new DraftDesktop(DraftEditor.ActiveWindow,ImmComposition.IsActive,DraftEditor.SendUnicode);
    internal readonly Func<IntPtr,bool> Active,ImmActive;
    internal readonly Func<string,uint> Send;
    internal DraftDesktop(Func<IntPtr,bool> active,Func<IntPtr,bool> immActive,Func<string,uint> send) {
        Active=active; ImmActive=immActive; Send=send;
    }
}

internal static class ImmComposition {
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo {
        internal int size,flags;
        internal IntPtr active,focus,capture,menuOwner,moveSize,caret;
        internal int left,top,right,bottom;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread,ref GuiThreadInfo info);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("imm32.dll")] static extern IntPtr ImmGetContext(IntPtr hwnd);
    [DllImport("imm32.dll")] static extern int ImmGetCompositionStringW(IntPtr context,uint index,IntPtr buffer,uint size);
    [DllImport("imm32.dll")] static extern bool ImmReleaseContext(IntPtr hwnd,IntPtr context);
    internal static bool IsActive(IntPtr window) {
        var info=new GuiThreadInfo{size=Marshal.SizeOf(typeof(GuiThreadInfo))};
        if(!GetGUIThreadInfo(0,ref info) || info.focus==IntPtr.Zero || GetAncestor(info.focus,2)!=window) return false;
        var context=ImmGetContext(info.focus);
        if(context==IntPtr.Zero) return false;
        try { return ImmGetCompositionStringW(context,8,IntPtr.Zero,0)>0; } // GCS_COMPSTR length in bytes
        finally { ImmReleaseContext(info.focus,context); }
    }
}
