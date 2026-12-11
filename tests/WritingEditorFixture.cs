using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Remoting;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;

// In-memory UIA providers and native desktop operations. No keyboard input reaches the desktop.
public sealed class WritingEditorFixture {
    sealed class Extent {
        public int Start,End;
        public int Endpoint(object endpoint) {return Convert.ToInt32(endpoint)==0?Start:End;}
    }
    sealed class Proxy : RealProxy {
        readonly Func<IMethodCallMessage,object> call;
        public readonly Extent Span;
        public Proxy(Type type,Func<IMethodCallMessage,object> call,Extent span) : base(type) {
            this.call=call; Span=span;
        }
        public override IMessage Invoke(IMessage message) {
            var method=(IMethodCallMessage)message;
            var result=method.MethodName=="GetType"?GetProxiedType():call(method);
            return new ReturnMessage(result,null,0,method.LogicalCallContext,method);
        }
    }
    readonly Assembly app;
    string draft=new string('长',180)+"ni已经上屏。明天见。";
    string active="已经",title="test conversation",contactClass="recent-contact-item--selected";
    bool selected,readOnly,password,disabled,noTextEdit,noValue,noText,imm,confirm,wrongEnd,foreground=true;
    int selectionStart,selectionEnd,selectionReads,restored,sends,immReads;
    double[] caretBox={100,20,1,18};
    object focus;
    readonly IntPtr window=new IntPtr(42);
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    WritingEditorFixture(Assembly app) {this.app=app; selectionStart=selectionEnd=draft.Length;}
    object Stub(string type,Func<IMethodCallMessage,object> call,Extent span=null) {
        return new Proxy(app.GetType("QQAutomation.IUIAutomation"+type,true),call,span).GetTransparentProxy();
    }
    object Range(int start,int end) {
        var span=new Extent{Start=start,End=end};
        return Stub("TextRange",m=>{
            switch(m.MethodName) {
                case "GetText": return draft.Substring(span.Start,Math.Min(span.End-span.Start,(int)m.Args[0]));
                case "GetBoundingRectangles": return caretBox;
                case "GetAttributeValue": return readOnly;
                case "Clone": return Range(span.Start,span.End);
                case "CompareEndpoints":
                case "MoveEndpointByRange":
                    var other=((Proxy)RemotingServices.GetRealProxy(m.Args[1])).Span;
                    int offset=other.Endpoint(m.Args[2]);
                    if(wrongEnd && other.End>other.Start && Convert.ToInt32(m.Args[2])==1) offset--;
                    if(m.MethodName=="CompareEndpoints") return span.Endpoint(m.Args[0]).CompareTo(offset);
                    if(Convert.ToInt32(m.Args[0])==0) span.Start=offset; else span.End=offset;
                    return null;
                case "FindText":
                    string needle=(string)m.Args[0];
                    int found=draft.IndexOf(needle,span.Start,span.End-span.Start,StringComparison.Ordinal);
                    return found<0?null:Range(found,found+needle.Length);
                case "Select":
                    if(span.Start==span.End) restored++; else selected=true;
                    if(confirm || span.Start==span.End) {selectionStart=span.Start; selectionEnd=span.End;}
                    return null;
                default: throw new NotSupportedException(m.MethodName);
            }
        },span);
    }
    object EditorElement() {
        var selection=Stub("TextRangeArray",m=>{
            if(m.MethodName=="get_Length") return 1;
            if(m.MethodName=="GetElement") {if(selected) selectionReads++; return Range(selectionStart,selectionEnd);}
            throw new NotSupportedException(m.MethodName);
        });
        var text=Stub("TextPattern",m=>{
            if(m.MethodName=="GetSelection") return selection;
            if(m.MethodName=="get_DocumentRange") return Range(0,draft.Length);
            throw new NotSupportedException(m.MethodName);
        });
        var edit=Stub("TextEditPattern",m=>{
            if(m.MethodName!="GetActiveComposition") throw new NotSupportedException(m.MethodName);
            int offset=draft.IndexOf(active,StringComparison.Ordinal);
            return Range(offset,offset+active.Length);
        });
        var value=Stub("ValuePattern",m=>{
            if(m.MethodName=="get_CurrentIsReadOnly") return readOnly?1:0;
            throw new NotSupportedException(m.MethodName);
        });
        return Stub("Element",m=>{
            switch(m.MethodName) {
                case "get_CurrentName": return title;
                case "get_CurrentClassName": return contactClass;
                case "get_CurrentHasKeyboardFocus": return 1;
                case "get_CurrentIsPassword": return password?1:0;
                case "get_CurrentIsEnabled": return disabled?0:1;
                case "get_CurrentIsOffscreen": return 0;
                case "GetCurrentPattern":
                    switch((int)m.Args[0]) {
                        case 10014: return noText?null:text;
                        case 10032: return noTextEdit?null:edit;
                        case 10002: return noValue?null:value;
                        default: throw new NotSupportedException("pattern");
                    }
                case "get_CurrentBoundingRectangle":
                    var rect=Activator.CreateInstance(((MethodInfo)m.MethodBase).ReturnType);
                    rect.GetType().GetField("right").SetValue(rect,240);
                    rect.GetType().GetField("bottom").SetValue(rect,80);
                    return rect;
                default: throw new NotSupportedException(m.MethodName);
            }
        });
    }
    object Desktop() {
        Func<IntPtr,bool> isActive=w=>w==window && foreground;
        Func<IntPtr,bool> immActive=w=>{if(w!=window) throw new Exception("Wrong IMM window"); immReads++; return imm;};
        Func<string,uint> send=english=>{
            sends++;
            draft=draft.Remove(selectionStart,selectionEnd-selectionStart).Insert(selectionStart,english);
            selectionStart+=english.Length; selectionEnd=selectionStart;
            return (uint)english.Length*2;
        };
        return app.GetType("DraftDesktop",true).GetConstructors(Private)[0].Invoke(new object[]{isActive,immActive,send});
    }
    public static void Verify(Assembly app) {new WritingEditorFixture(app).Verify();}
    void Verify() {
        var element=EditorElement();
        var type=app.GetType("QqEditor",true);
        var editor=type.GetConstructors(Private)[0].Invoke(new object[]{window,element,element,element,Desktop()});
        var read=type.GetMethod("Read",Private);
        var replace=type.GetMethod("Replace",Private);
        var initial=read.Invoke(editor,null);
        var sentenceField=initial.GetType().GetField("Sentence",Private);
        var composing=initial.GetType().GetField("Composing",Private);
        var shown=sentenceField.GetValue(initial);
        if((bool)composing.GetValue(initial) || shown==null ||
           (string)shown.GetType().GetField("Text",Private).GetValue(shown)!="明天见。")
            throw new Exception("Residual range blocked or changed the current sentence");

        active="ni"; // Valid phonetic text, but the range is in the previous sentence.
        var waiting=read.Invoke(editor,null);
        if(!(bool)composing.GetValue(waiting) || sentenceField.GetValue(waiting)!=null)
            throw new Exception("Displaced preedit produced a translatable sentence");
        Func<bool> vetoAfterSelect=()=>!selected;
        if((bool)replace.Invoke(editor,new object[]{shown,"See you tomorrow.",vetoAfterSelect}) || selected)
            throw new Exception("Stale preview selected a range during preedit");

        active="已经";
        Func<bool> beginPreedit=()=>{active="ni"; return !selected;};
        if((bool)replace.Invoke(editor,new object[]{shown,"See you tomorrow.",beginPreedit}) || selected)
            throw new Exception("Preedit starting after Read was missed by replacement");
        active="已经";
        if((bool)replace.Invoke(editor,new object[]{shown,"See you tomorrow.",vetoAfterSelect}) || !selected)
            throw new Exception("Committed residue blocked the verified replacement range");

        var handlers=new Dictionary<string,object>();
        var attached=new HashSet<object>();
        var client=Stub("3",m=>{
            switch(m.MethodName) {
                case "AddAutomationEventHandler":
                    if((int)m.Args[0]!=20015) throw new Exception("Missing TextChanged listener");
                    attached.Add(m.Args[4]); return null;
                case "AddTextEditTextChangedEventHandler":
                    if(!ReferenceEquals(m.Args[0],element) || Convert.ToInt32(m.Args[1])!=1)
                        throw new Exception("IME subscription escaped the test editor");
                    handlers.Add(m.Args[2].ToString(),m.Args[4]);
                    attached.Add(m.Args[4]); return null;
                case "RemoveAutomationEventHandler": case "RemoveTextEditTextChangedEventHandler":
                    if(!attached.Remove(m.Args[m.ArgCount-1])) throw new Exception("Wrong handler removed");
                    return null;
                default: throw new NotSupportedException(m.MethodName);
            }
        });
        type.GetMethod("Subscribe",Private).Invoke(editor,new[]{client});
        if(attached.Count!=3) throw new Exception("Missing editor event subscriptions");
        foreach(string change in new[]{"Composition","CompositionFinalized"}) {
            string kind="TextEditChangeType_"+change;
            var handler=handlers[kind];
            var callback=handler.GetType().GetMethod("HandleTextEditTextChangedEvent");
            var changeType=Enum.Parse(callback.GetParameters()[1].ParameterType,kind);
            callback.Invoke(handler,new object[]{element,changeType,new[]{active}});
            var snapshot=read.Invoke(editor,null);
            if((bool)composing.GetValue(snapshot)!=(change=="Composition"))
                throw new Exception("Editor ignored "+kind+" for the same Han range");
        }
        type.GetMethod("Unsubscribe",Private).Invoke(editor,null);
        if(attached.Count!=0) throw new Exception("Editor retained an event subscription");
        title="other contact";
        if(read.Invoke(editor,null)!=null) throw new Exception("Changed QQ header accepted");
        title="test conversation"; contactClass="recent-contact-item";
        if(read.Invoke(editor,null)!=null) throw new Exception("Deselected QQ contact accepted");
    }

    public static void VerifyGeneric(Assembly app) {new WritingEditorFixture(app).Generic();}
    void Generic() {
        var element=EditorElement();
        object desktopRoot=Stub("Element",m=>{throw new NotSupportedException(m.MethodName);});
        object root=Stub("Element",m=>{
            if(m.MethodName=="FindFirst") return element;
            throw new NotSupportedException(m.MethodName);
        });
        object walker=Stub("TreeWalker",m=>{
            if(m.MethodName=="GetParentElement") return ReferenceEquals(m.Args[0],element)?root:null;
            throw new NotSupportedException(m.MethodName);
        });
        var api=Stub("",m=>{
            switch(m.MethodName) {
                case "GetFocusedElement": return focus;
                case "GetRootElement": return desktopRoot;
                case "get_RawViewWalker": return walker;
                case "CompareElements": return ReferenceEquals(m.Args[0],m.Args[1])?1:0;
                case "CreatePropertyCondition":
                    if((int)m.Args[0]!=30008 || !(bool)m.Args[1]) throw new Exception("Wrong focus fallback condition");
                    return null;
                default: throw new NotSupportedException(m.MethodName);
            }
        });
        var type=app.GetType("UiaDraftEditor",true);
        var tryOpen=type.GetMethod("TryOpen",BindingFlags.Static|BindingFlags.NonPublic);
        Func<object> open=()=>tryOpen.Invoke(null,new object[]{window,api,root,Desktop()});
        focus=desktopRoot; noTextEdit=true;
        readOnly=true;
        if(open()!=null) throw new Exception("Read-only ValuePattern opened");
        noValue=true;
        if(open()!=null) throw new Exception("Read-only TextPattern opened");
        readOnly=false; noValue=false;
        password=true;
        if(open()!=null) throw new Exception("Password opened");
        password=false; disabled=true;
        if(open()!=null) throw new Exception("Disabled editor opened");
        disabled=false; noText=true;
        if(open()!=null) throw new Exception("Editor without TextPattern opened");
        noText=false;
        focus=EditorElement();
        if(open()!=null) throw new Exception("Focused element from another tree opened");
        focus=desktopRoot;
        var editor=open();
        if(editor==null) throw new Exception("Desktop focus fallback missed the editor");
        Func<object> read=()=>type.GetMethod("Read",Private).Invoke(editor,null);
        title="updated window title";
        var shot=read();
        var composing=shot.GetType().GetField("Composing",Private);
        var sentence=shot.GetType().GetField("Sentence",Private);
        var geometry=shot.GetType().GetField("CaretBounds",Private);
        var empty=geometry.FieldType.GetProperty("IsEmpty");
        if((bool)empty.GetValue(geometry.GetValue(shot),null)) throw new Exception("Caret geometry lost");
        caretBox[2]=0;
        if(!(bool)empty.GetValue(geometry.GetValue(read()),null)) throw new Exception("Zero-width caret accepted");
        var shown=sentence.GetValue(shot);
        var replace=type.GetMethod("Replace",Private);
        Func<bool> attempt=()=>(bool)replace.Invoke(editor,new object[]{shown,"Tomorrow.",(Func<bool>)(()=>true)});

        imm=true;
        if(!(bool)composing.GetValue(read()) || immReads==0 || attempt() || selected)
            throw new Exception("IMM preedit was ignored");
        imm=false; readOnly=true;
        if(read()!=null || attempt() || selected) throw new Exception("Change to read-only ignored");
        readOnly=false; focus=EditorElement();
        if(read()!=null || attempt() || selected) throw new Exception("Focus changed to another editor");
        focus=element; foreground=false;
        if(read()!=null || attempt()) throw new Exception("Background editor accepted");
        foreground=true;
        if(attempt() || !selected || selectionReads!=12 || restored!=1 || sends!=0 || selectionStart!=draft.Length)
            throw new Exception("Unconfirmed range did not restore caret after twelve reads");

        confirm=true; wrongEnd=true;
        if(attempt() || restored!=2 || sends!=0 || selectionStart!=draft.Length)
            throw new Exception("Matched text and start but accepted wrong end offset");
        wrongEnd=false;
        string expected=draft.Substring(0,draft.Length-"明天见。".Length)+"Tomorrow.";
        if(!attempt() || draft!=expected || sends!=1) throw new Exception("Confirmed replacement failed");
        noTextEdit=false; imm=true; active="已经";
        int previousReads=immReads;
        if((bool)composing.GetValue(type.GetMethod("Read",Private).Invoke(open(),null)) || immReads!=previousReads)
            throw new Exception("TextEditPattern did not take precedence over IMM");
    }
}
