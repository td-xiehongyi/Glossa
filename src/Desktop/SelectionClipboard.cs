using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

partial class Selection {
    [DllImport("user32")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr info);
    [DllImport("user32")] internal static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32")] static extern bool OpenClipboard(IntPtr hwnd);
    [DllImport("user32")] static extern bool CloseClipboard();
    [DllImport("user32")] static extern uint EnumClipboardFormats(uint fmt);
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
        static bool Bitmap(uint format) { return format==2 || format==9 || format==0x82; }
        static bool Metafile(uint format) { return format==14 || format==0x8e; }

        // Caller holds the clipboard open throughout capture or restore.
        public void Capture(){
            long total=0;
            for(uint f=EnumClipboardFormats(0);f!=0;f=EnumClipboardFormats(f)){
                bool memory=!Bitmap(f) && !Metafile(f);
                // Private handles, owner-display and metafile pictures need producer-specific cleanup.
                if(memory && !(f==1 || f>=4 && f<=17 && f!=14 || f==0x81 || f>=0xc000))
                    throw new InvalidOperationException("剪贴板含有无法备份的专用格式，已保留原内容。");
                var data=GetClipboardData(f);
                if(data==IntPtr.Zero)throw new InvalidOperationException("原剪贴板数据暂不可读，请重试。");
                if(memory){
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
                if(Bitmap(entry.Format))DeleteObject(entry.Handle);
                else if(Metafile(entry.Format))DeleteEnhMetaFile(entry.Handle);
                else GlobalFree(entry.Handle);
            }
        }
    }
    public static async Task<Selection> CopyFallback(IntPtr original,IntPtr app,Func<int> activity,CancellationToken token){
        for(int i=0;i<50 && Desktop.Modifiers()!=0;i++) await Task.Delay(10,token);
        token.ThrowIfCancellationRequested();
        if(original!=GetForegroundWindow() || Desktop.Modifiers()!=0)return null;
        string process=Desktop.ProcessName(Pid(original));
        var shortcut=Desktop.FallbackCopyShortcut(process);
        bool ownerlessPlain=Desktop.AllowsOwnerlessPlainClipboard(process);
        var pdf=Desktop.PdfProcesses(original,process);
        int epoch=activity(); uint before;
        using(var backup=new ClipboardBackup()){
            if(!OpenClipboard(app))return null;
            try{
                backup.Capture();
                before=GetClipboardSequenceNumber();
            }finally{CloseClipboard();}
            token.ThrowIfCancellationRequested();
            if(activity()!=epoch || before!=GetClipboardSequenceNumber() || original!=GetForegroundWindow()) return null;
            keybd_event(17,0,0,UIntPtr.Zero);
            if(shortcut==CopyShortcut.CtrlShiftC) keybd_event(16,0,0,UIntPtr.Zero);
            byte copyKey=(byte)(shortcut==CopyShortcut.CtrlInsert ? 45 : 67);
            keybd_event(copyKey,0,0,UIntPtr.Zero);
            keybd_event(copyKey,0,2,UIntPtr.Zero);
            if(shortcut==CopyShortcut.CtrlShiftC) keybd_event(16,0,2,UIntPtr.Zero);
            keybd_event(17,0,2,UIntPtr.Zero);
            // Finish the clipboard transaction even if the translation request is cancelled.
            int attempts=pdf.Count>0?90:35;
            for(int i=0;i<attempts;i++){
                await Task.Delay(12);
                if(activity()!=epoch || original!=GetForegroundWindow())return null;
                if(GetClipboardSequenceNumber()==before || !OpenClipboard(app))continue;
                try{
                    var owner=GetClipboardOwner();
                    // GPUI and some terminals write selections with OpenClipboard(None).
                    var ownerId=Pid(owner);
                    if(owner==IntPtr.Zero ? !ownerlessPlain : ownerId!=Pid(original) && !pdf.Contains(ownerId))return null;
                    var s=ClipboardText();
                    if(string.IsNullOrWhiteSpace(s))return null;
                    if(owner==IntPtr.Zero){
                        // Leave unrelated rich clipboard updates untouched.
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
