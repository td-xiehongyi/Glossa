using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows;

partial class Selection {
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    public static uint Pid(IntPtr window) { return Desktop.Pid(window); }
    public string Text;
    public Rect Bounds=Rect.Empty;
    bool BlockCopy;

    public static Selection ReadDirect(IntPtr window,Point point) {
        try {
            string name=Desktop.ProcessName(Pid(window));
            if(name==null) return null;
            var pdf=Desktop.PdfProcesses(window,name);
            bool useCursor=name=="qq" || pdf.Count>0;
            var focused=AutomationElement.FocusedElement;
            if(focused!=null && focused.Current.IsPassword)return new Selection();
            // QQ can leave keyboard focus in the editor while text is selected in a message.
            if(useCursor && Desktop.WindowAt(new System.Drawing.Point((int)point.X,(int)point.Y))==window){
                try{
                    var hit=ReadPath(AutomationElement.FromPoint(point),window,pdf,focused);
                    if(hit!=null && (hit.Text!=null || hit.BlockCopy))return hit;
                }catch(ElementNotAvailableException){}
            }
            var result=ReadPath(focused,window,pdf,focused);
            if((useCursor || name=="pebrel") && result!=null && !result.BlockCopy && result.Text==null)return null;
            return result;
        }catch(Exception){return null;}
    }
    static Selection ReadPath(AutomationElement e,IntPtr window,HashSet<uint> pdf,AutomationElement focus) {
        bool emptySelection=false;
        for(int i=0;e!=null && i<8;i++,e=TreeWalker.ControlViewWalker.GetParent(e)){
            var id=(uint)e.Current.ProcessId;
            if(id!=Pid(window) && !pdf.Contains(id))break;
            if(e.Current.IsPassword)return new Selection{BlockCopy=true};
            object pattern;
            if(!e.TryGetCurrentPattern(TextPattern.Pattern,out pattern))continue;
            var ranges=((TextPattern)pattern).GetSelection();
            emptySelection=true;
            if(ranges.Length==0) continue;
            var raw=string.Join("\n",ranges.Select(r=>r.GetText(4001)));
            var selected=raw.Trim();
            if(selected.Length==0)continue;
            var result=new Selection { Text=selected };
            if(ranges.Length==1 && focus!=null && raw.Length<=4000 && raw.IndexOfAny(ParagraphBreaks)<0){
                result.contextWindow=window;
                result.contextControl=e;
                result.contextFocus=focus;
                result.contextRange=ranges[0];
                result.contextSelection=raw;
            }
            try{
                var rects=ranges[0].GetBoundingRectangles();
                if(rects.Length>0)result.Bounds=rects[rects.Length-1];
            }catch(InvalidOperationException){}catch(NotSupportedException){}
            return result;
        }
        return emptySelection ? new Selection() : null;
    }
    // ReadDirect retains only the selected text and its UIA identity. No adjacent text
    // is requested until the user explicitly asks for context on this card.
    const int ContextLimit=160;
    static readonly char[] ParagraphBreaks={'\r','\n','\v','\f','\u0085','\u2028','\u2029','\uFFFC'};
    IntPtr contextWindow;
    AutomationElement contextControl,contextFocus;
    TextPatternRange contextRange;
    string contextSelection;

    public bool CanReadContext { get { return contextRange!=null; } }

    static bool InOriginalWindow(AutomationElement element,IntPtr window) {
        if(!object.Equals(element.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty,true),false))return false;
        for(int depth=0;element!=null && depth<48;depth++){
            if(element.Current.IsPassword)return false;
            var hwnd=new IntPtr(element.Current.NativeWindowHandle);
            if(hwnd!=IntPtr.Zero)return Desktop.Root(hwnd)==window;
            element=TreeWalker.RawViewWalker.GetParent(element);
        }
        return false;
    }
    TextPatternRange CurrentSelection(IntPtr original) {
        if(original!=contextWindow || original!=GetForegroundWindow() || !Desktop.IsWindowVisible(original))return null;
        var focus=AutomationElement.FocusedElement;
        if(focus==null || !Automation.Compare(contextFocus,focus) ||
           !InOriginalWindow(focus,original) || !InOriginalWindow(contextControl,original))return null;
        var ranges=contextRange.TextPattern.GetSelection();
        if(ranges.Length!=1 || !contextRange.Compare(ranges[0]) ||
           ranges[0].GetText(4001)!=contextSelection || Text!=contextSelection.Trim())return null;
        return original==GetForegroundWindow() ? ranges[0] : null;
    }
    static string ReadSide(TextPatternRange selection,TextPatternRange paragraph,bool before) {
        var edge=before ? TextPatternRangeEndpoint.Start : TextPatternRangeEndpoint.End;
        var opposite=before ? TextPatternRangeEndpoint.End : TextPatternRangeEndpoint.Start;
        var side=selection.Clone();
        side.MoveEndpointByRange(opposite,selection,edge);
        int sign=before ? -1 : 1;
        if(side.CompareEndpoints(edge,paragraph,edge)==0)return "";
        int moved=side.MoveEndpointByUnit(edge,TextUnit.Character,sign*ContextLimit);
        if(moved==0 || Math.Sign(moved)!=sign)return null;
        if(Math.Sign(side.CompareEndpoints(edge,paragraph,edge))==sign)
            side.MoveEndpointByRange(edge,paragraph,edge);
        if(side.CompareEndpoints(opposite,selection,edge)!=0 || side.GetChildren().Length!=0)return null;
        // Some providers substitute a larger text unit. Never keep a truncated,
        // potentially non-adjacent prefix from one of those providers.
        return side.GetText(ContextLimit+1);
    }
    static string JoinContext(string left,string selected,string right) {
        if(left==null || right==null || left.Length>ContextLimit || right.Length>ContextLimit ||
           string.IsNullOrWhiteSpace(selected) || selected.Length>4000 ||
           selected.IndexOfAny(ParagraphBreaks)>=0)return null;
        // Providers without paragraph navigation can return a larger enclosing unit.
        left=left.Substring(left.LastIndexOfAny(ParagraphBreaks)+1);
        int end=right.IndexOfAny(ParagraphBreaks);
        if(end>=0)right=right.Substring(0,end);
        if(string.IsNullOrWhiteSpace(left) && string.IsNullOrWhiteSpace(right))return null;
        string value=(left+selected+right).Trim();
        if(char.IsLowSurrogate(value[0]) || char.IsHighSurrogate(value[value.Length-1]))return null;
        return value;
    }
    internal async Task<string> ReadContextAsync(IntPtr window,CancellationToken token) {
        using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)) {
            var reading=timeout.Token;
            var read=Task.Run(()=>ReadContext(window,reading),reading);
            if(await Task.WhenAny(read,Task.Delay(1400,token))!=read) {
                timeout.Cancel();
                return null;
            }
            return GetForegroundWindow()==window ? await read : null;
        }
    }
    public string ReadContext(IntPtr original,CancellationToken token) {
        if(!CanReadContext || original==IntPtr.Zero)return null;
        try{
            var current=CurrentSelection(original);
            if(current==null || token.IsCancellationRequested)return null;
            var paragraph=current.Clone();
            paragraph.ExpandToEnclosingUnit(TextUnit.Paragraph);
            const TextPatternRangeEndpoint start=TextPatternRangeEndpoint.Start,end=TextPatternRangeEndpoint.End;
            if(paragraph.CompareEndpoints(start,current,start)>0 || paragraph.CompareEndpoints(end,current,end)<0)return null;
            if(token.IsCancellationRequested)return null;
            string left=ReadSide(current,paragraph,true);
            if(left==null || token.IsCancellationRequested || original!=GetForegroundWindow())return null;
            string right=ReadSide(current,paragraph,false);
            if(token.IsCancellationRequested || CurrentSelection(original)==null)return null;
            // When the same word occurs twice, don't let a nearby use in a
            // different sentence override the sense at the actual selection.
            if(right!=null &&
               (left.IndexOf(Text,StringComparison.OrdinalIgnoreCase)>=0 ||
                right.IndexOf(Text,StringComparison.OrdinalIgnoreCase)>=0)) {
                var boundaries=new[]{'.','!','?',';','。','！','？','；'};
                left=left.Substring(left.LastIndexOfAny(boundaries)+1);
                int endOfSentence=right.IndexOfAny(boundaries);
                if(endOfSentence>=0)right=right.Substring(0,endOfSentence+1);
            }
            return JoinContext(left,contextSelection,right);
        }catch(Exception){return null;} // Unsupported, stale or inaccessible UIA providers.
    }
}
