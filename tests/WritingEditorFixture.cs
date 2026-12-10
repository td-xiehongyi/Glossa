using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.Remoting;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;

// In-memory UIA objects. Select only records a call; the session vetoes every
// subsequent replacement step. No desktop selection or keyboard input is used.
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
    readonly string draft=new string('长',180)+"ni已经上屏。明天见。";
    string active="已经";
    bool selected;
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    WritingEditorFixture(Assembly app) {this.app=app;}
    object Stub(string type,Func<IMethodCallMessage,object> call,Extent span=null) {
        return new Proxy(app.GetType("QQAutomation.IUIAutomation"+type,true),call,span).GetTransparentProxy();
    }
    object Range(int start,int end) {
        var span=new Extent{Start=start,End=end};
        return Stub("TextRange",m=>{
            switch(m.MethodName) {
                case "GetText": return draft.Substring(span.Start,Math.Min(span.End-span.Start,(int)m.Args[0]));
                case "Clone": return Range(span.Start,span.End);
                case "CompareEndpoints":
                case "MoveEndpointByRange":
                    var other=((Proxy)RemotingServices.GetRealProxy(m.Args[1])).Span;
                    int offset=other.Endpoint(m.Args[2]);
                    if(m.MethodName=="CompareEndpoints") return span.Endpoint(m.Args[0]).CompareTo(offset);
                    if(Convert.ToInt32(m.Args[0])==0) span.Start=offset; else span.End=offset;
                    return null;
                case "FindText":
                    string needle=(string)m.Args[0];
                    int found=draft.IndexOf(needle,span.Start,span.End-span.Start,StringComparison.Ordinal);
                    return found<0?null:Range(found,found+needle.Length);
                case "Select": selected=true; return null;
                default: throw new NotSupportedException(m.MethodName);
            }
        },span);
    }
    object EditorElement() {
        var selection=Stub("TextRangeArray",m=>{
            if(m.MethodName=="get_Length") return 1;
            if(m.MethodName=="GetElement") return Range(draft.Length,draft.Length);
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
        return Stub("Element",m=>{
            switch(m.MethodName) {
                case "get_CurrentName": return "test conversation";
                case "get_CurrentHasKeyboardFocus": return 1;
                case "get_CurrentIsPassword": case "get_CurrentIsOffscreen": return 0;
                case "GetCurrentPattern": return (int)m.Args[0]==10014?text:edit;
                case "get_CurrentBoundingRectangle":
                    var rect=Activator.CreateInstance(((MethodInfo)m.MethodBase).ReturnType);
                    rect.GetType().GetField("right").SetValue(rect,240);
                    rect.GetType().GetField("bottom").SetValue(rect,80);
                    return rect;
                default: throw new NotSupportedException(m.MethodName);
            }
        });
    }
    public static void Verify(Assembly app) {new WritingEditorFixture(app).Verify();}
    void Verify() {
        var element=EditorElement();
        var type=app.GetType("QqEditor",true);
        // SameEditor checks the foreground handle. All UIA data comes from the stubs.
        var hwnd=app.GetType("Selection").GetMethod("GetForegroundWindow").Invoke(null,null);
        var editor=type.GetConstructors(Private)[0].Invoke(new[]{hwnd,element,element,null});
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
    }
}
