using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using System.Windows;

class Selection {
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr info);
    [DllImport("user32")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32")] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32")] static extern bool CloseClipboard();
    [DllImport("user32")] static extern uint EnumClipboardFormats(uint fmt);
    [DllImport("user32")] static extern int CountClipboardFormats();
    [DllImport("user32")] static extern bool EmptyClipboard();
    [DllImport("user32")] static extern IntPtr GetClipboardData(uint fmt);
    [DllImport("user32")] static extern IntPtr SetClipboardData(uint fmt,IntPtr data);
    [DllImport("ole32")] static extern IntPtr OleDuplicateData(IntPtr source,ushort format,uint flags);
    [DllImport("gdi32")] static extern bool DeleteObject(IntPtr handle);
    [DllImport("gdi32")] static extern bool DeleteEnhMetaFile(IntPtr handle);
    [DllImport("kernel32")] static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32")] static extern IntPtr GlobalLock(IntPtr h);
    [DllImport("kernel32")] static extern bool GlobalUnlock(IntPtr h);
    [DllImport("kernel32")] static extern IntPtr GlobalFree(IntPtr h);
    [DllImport("kernel32")] static extern UIntPtr GlobalSize(IntPtr h);
    public string Text; public Rect Bounds=Rect.Empty;
    public static uint Pid(IntPtr h){uint p;GetWindowThreadProcessId(h,out p);return p;}
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    static bool IsPebrel(IntPtr window) {
        try {
            using(var process=System.Diagnostics.Process.GetProcessById((int)Pid(window)))
                return string.Equals(process.ProcessName,"pebrel",StringComparison.OrdinalIgnoreCase);
        }catch(ArgumentException){return false;}catch(InvalidOperationException){return false;}
    }
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr window,EnumWindow callback,IntPtr state);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr window);

    // WPS embeds the PDF renderer's native windows inside a separate wps.exe frame.
    static HashSet<uint> PdfProcesses(IntPtr window){
        var pdf=new HashSet<uint>();
        var host=Pid(window);
        try{
            using(var frame=System.Diagnostics.Process.GetProcessById((int)host)){
                if(string.Equals(frame.ProcessName,"wpspdf",StringComparison.OrdinalIgnoreCase)){pdf.Add(host);return pdf;}
                if(!string.Equals(frame.ProcessName,"wps",StringComparison.OrdinalIgnoreCase))return pdf;
            }
            var seen=new HashSet<uint>{host};
            EnumChildWindows(window,delegate(IntPtr child,IntPtr state){
                if(!IsWindowVisible(child))return true;
                var id=Pid(child);
                if(seen.Add(id)){
                    try{
                        using(var renderer=System.Diagnostics.Process.GetProcessById((int)id))
                            if(string.Equals(renderer.ProcessName,"wpspdf",StringComparison.OrdinalIgnoreCase))pdf.Add(id);
                    }catch(ArgumentException){}catch(InvalidOperationException){}
                }
                return true;
            },IntPtr.Zero);
        }catch(ArgumentException){}catch(InvalidOperationException){}
        return pdf;
    }
    public static Selection ReadDirect(IntPtr window,Point point) {
        bool qq=false;
        try {
            using(var process=System.Diagnostics.Process.GetProcessById((int)Pid(window)))
                qq=string.Equals(process.ProcessName,"QQ",StringComparison.OrdinalIgnoreCase);
            var pdf=PdfProcesses(window);
            var focused=AutomationElement.FocusedElement;
            if(focused!=null && focused.Current.IsPassword)return new Selection();
            // QQ can leave keyboard focus in the editor while text is selected in a message.
            if((qq || pdf.Count>0) && GetAncestor(WindowFromPoint(new System.Drawing.Point((int)point.X,(int)point.Y)),2)==window){
                try{
                    var hit=ReadPath(AutomationElement.FromPoint(point),window,pdf,focused);
                    if(hit!=null && (hit.Text!=null || hit.BlockCopy))return hit;
                }catch(ElementNotAvailableException){}
            }
            var result=ReadPath(focused,window,pdf,focused);
            if((qq || pdf.Count>0 || IsPebrel(window)) && result!=null && !result.BlockCopy && result.Text==null)return null;
            return result;
        }catch(Exception){return null;}
    }
    bool BlockCopy;
    static Selection ReadPath(AutomationElement e,IntPtr window,HashSet<uint> pdf,AutomationElement focus) {
            bool emptySelection=false;
            for(int i=0;e!=null && i<8;i++,e=TreeWalker.ControlViewWalker.GetParent(e)){
                var id=(uint)e.Current.ProcessId;
                if(id!=Pid(window) && !pdf.Contains(id))break; if(e.Current.IsPassword)return new Selection{BlockCopy=true};
                object pattern;
                if(!e.TryGetCurrentPattern(TextPattern.Pattern,out pattern))continue;
                var ranges=((TextPattern)pattern).GetSelection();
                emptySelection=true; if(ranges.Length==0)continue;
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
            if(emptySelection)return new Selection();
        return null;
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
            if(hwnd!=IntPtr.Zero)return GetAncestor(hwnd,2)==window;
            element=TreeWalker.RawViewWalker.GetParent(element);
        }
        return false;
    }
    TextPatternRange CurrentSelection(IntPtr original) {
        if(original!=contextWindow || original!=GetForegroundWindow() || !IsWindowVisible(original))return null;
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
            if(left!=null && right!=null &&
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

    internal enum CopyResult { Copied, Busy, Changed, Failed }

    // Publish a fully rendered Unicode string in one open/close transaction. WPF's
    // SetDataObject(..., true) needs a second OLE flush that can lose a clipboard race.
    internal static CopyResult TryCopyText(IntPtr owner, string text, uint sequence) {
        const uint CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2;
        if (owner == IntPtr.Zero || String.IsNullOrEmpty(text) || text.IndexOf('\0') >= 0)
            return CopyResult.Failed;
        if (!OpenClipboard(owner)) return CopyResult.Busy;
        IntPtr memory = IntPtr.Zero;
        try {
            // A copy in another app while we waited takes priority.
            if (GetClipboardSequenceNumber() != sequence) return CopyResult.Changed;
            var chars = (text.Replace("\r\n","\n").Replace('\r','\n').Replace("\n","\r\n") + "\0").ToCharArray();
            memory = GlobalAlloc(GMEM_MOVEABLE, (UIntPtr)checked((uint)chars.Length * 2));
            if (memory == IntPtr.Zero) return CopyResult.Failed;
            var address = GlobalLock(memory);
            if (address == IntPtr.Zero) return CopyResult.Failed;
            try { Marshal.Copy(chars, 0, address, chars.Length); }
            finally { GlobalUnlock(memory); }
            // Don't empty the old clipboard until the entire replacement is ready.
            if (!EmptyClipboard() || SetClipboardData(CF_UNICODETEXT, memory) == IntPtr.Zero)
                return CopyResult.Failed;
            memory = IntPtr.Zero; // Windows owns the allocation on success.
            return CopyResult.Copied;
        } finally {
            CloseClipboard();
            if (memory != IntPtr.Zero) GlobalFree(memory);
        }
    }

    static string ClipboardText(){
        var h=GetClipboardData(13);
        if(h==IntPtr.Zero || GlobalSize(h).ToUInt64()>8*1024*1024)return null;
        var p=GlobalLock(h);if(p==IntPtr.Zero)return null;
        try{return Marshal.PtrToStringUni(p);}finally{GlobalUnlock(h);}
    }
    sealed class ClipboardBackup : IDisposable {
        sealed class Entry { public uint Format; public IntPtr Handle; }
        readonly List<Entry> entries=new List<Entry>();

        // Caller holds the clipboard open throughout capture or restore.
        public void Capture(){
            long total=0;
            for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f)){
                bool bitmap=f==2 || f==9 || f==0x82;
                bool enhanced=f==14 || f==0x8e;
                // Private handles, owner-display and metafile pictures need producer-specific cleanup.
                if(!bitmap && !enhanced && !(f==1 || f>=4 && f<=17 && f!=14 || f==0x81 || f>=0xc000))
                    throw new InvalidOperationException("剪贴板含有无法备份的专用格式，已保留原内容。");
                var data=GetClipboardData(f);
                if(data==IntPtr.Zero)throw new InvalidOperationException("原剪贴板数据暂不可读，请重试。");
                if(!bitmap && !enhanced){
                    var size=GlobalSize(data).ToUInt64();
                    if(size==0 || size>(ulong)(67108864-total))
                        throw new InvalidOperationException("原剪贴板数据过大或无法备份，已保留原内容。");
                    total+=(long)size;
                }
                var copy=OleDuplicateData(data,(ushort)f,2);
                if(copy==IntPtr.Zero)throw new InvalidOperationException("无法备份原剪贴板，请重试。");
                entries.Add(new Entry{Format=f,Handle=copy});
            }
        }
        public void Restore(){
            if(!EmptyClipboard())throw new InvalidOperationException("无法恢复原剪贴板。");
            bool failed=false;
            foreach(var entry in entries){
                if(SetClipboardData(entry.Format,entry.Handle)!=IntPtr.Zero)entry.Handle=IntPtr.Zero;
                else failed=true;
            }
            if(failed)throw new InvalidOperationException("部分原剪贴板格式未能恢复。");
        }
        public void Dispose(){
            foreach(var entry in entries){
                if(entry.Handle==IntPtr.Zero)continue;
                if(entry.Format==2 || entry.Format==9 || entry.Format==0x82)DeleteObject(entry.Handle);
                else if(entry.Format==14 || entry.Format==0x8e)DeleteEnhMetaFile(entry.Handle);
                else GlobalFree(entry.Handle);
            }
        }
    }
    public static async Task<Selection> CopyFallback(IntPtr original,IntPtr app,Func<int> activity,CancellationToken token){
        for(int i=0;i<50 && new[]{16,17,18,91,92}.Any(k=>GetAsyncKeyState(k)<0);i++) await Task.Delay(10,token);
        token.ThrowIfCancellationRequested();
        if(original!=GetForegroundWindow() || new[]{16,17,18,91,92}.Any(k=>GetAsyncKeyState(k)<0))return null;
        bool pebrel=IsPebrel(original);
        var pdf=PdfProcesses(original);
        int epoch=activity(); uint before;
        using(var backup=new ClipboardBackup()){
            if(!OpenClipboard(app))return null;
            try{
                backup.Capture();
                before=GetClipboardSequenceNumber();
            }finally{CloseClipboard();}
            token.ThrowIfCancellationRequested();
            if(activity()!=epoch)return null;
            if(before!=GetClipboardSequenceNumber() || original!=GetForegroundWindow())return null;
            keybd_event(17,0,0,UIntPtr.Zero);
            if(pebrel)keybd_event(16,0,0,UIntPtr.Zero);
            keybd_event(67,0,0,UIntPtr.Zero);
            keybd_event(67,0,2,UIntPtr.Zero);
            if(pebrel)keybd_event(16,0,2,UIntPtr.Zero);
            keybd_event(17,0,2,UIntPtr.Zero);
            // Finish the clipboard transaction even if the translation request is cancelled.
            int attempts=pdf.Count>0?90:35;
            for(int i=0;i<attempts;i++){
                await Task.Delay(12);
                if(activity()!=epoch || original!=GetForegroundWindow())return null;
                if(GetClipboardSequenceNumber()==before || !OpenClipboard(app))continue;
                try{
                    var owner=GetClipboardOwner();
                    // GPUI writes terminal selections with OpenClipboard(None).
                    var ownerId=Pid(owner);
                    if(owner==IntPtr.Zero ? !pebrel : ownerId!=Pid(original) && !pdf.Contains(ownerId))return null;
                    var s=ClipboardText();
                    if(string.IsNullOrWhiteSpace(s))return null;
                    if(owner==IntPtr.Zero){
                        // Pebrel writes only plain text. Leave unrelated rich updates untouched.
                        for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f))
                            if(f!=1 && f!=7 && f!=13 && f!=16)return null;
                    }
                    backup.Restore();
                    return new Selection{Text=s.Trim()};
                }finally{CloseClipboard();}
            }
            return null;
        }
    }
}

