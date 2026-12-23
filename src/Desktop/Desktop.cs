using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

internal enum CopyShortcut { CtrlC, CtrlShiftC, CtrlInsert }

internal static class Desktop {
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32")] static extern IntPtr GetAncestor(IntPtr hwnd,uint flags);
    [DllImport("user32")] static extern IntPtr WindowFromPoint(System.Drawing.Point point);
    [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] internal static extern bool IsIconic(IntPtr hwnd);
    delegate bool EnumWindow(IntPtr window,IntPtr state);
    [DllImport("user32")] static extern bool EnumChildWindows(IntPtr window,EnumWindow callback,IntPtr state);

    internal static IntPtr Root(IntPtr hwnd) { return GetAncestor(hwnd,2); }
    internal static IntPtr WindowAt(System.Drawing.Point point) { return Root(WindowFromPoint(point)); }
    internal static uint Pid(IntPtr hwnd) { uint id; GetWindowThreadProcessId(hwnd,out id); return id; }
    internal static string ProcessName(uint id) {
        try {
            using(var process=Process.GetProcessById((int)id)) return process.ProcessName.ToLowerInvariant();
        } catch(ArgumentException) { return null; }
          catch(InvalidOperationException) { return null; }
    }
    // Avoid sending Ctrl+C (SIGINT) to terminals when UIA falls back to clipboard copy.
    internal static CopyShortcut FallbackCopyShortcut(string process) {
        if(String.IsNullOrEmpty(process)) return CopyShortcut.CtrlC;
        switch(process.ToLowerInvariant()) {
            case "pebrel":
            case "windowsterminal":
            case "alacritty":
            case "wezterm-gui":
            case "kitty":
            case "tabby":
            case "hyper":
            case "rio":
            case "warp":
            case "foot":
                return CopyShortcut.CtrlShiftC;
            case "conhost":
            case "openconsole":
            case "cmd":
            case "powershell":
            case "pwsh":
            case "mintty":
            case "mobaxterm":
                return CopyShortcut.CtrlInsert;
            default:
                return CopyShortcut.CtrlC;
        }
    }
    internal static bool AllowsOwnerlessPlainClipboard(string process) {
        return FallbackCopyShortcut(process)!=CopyShortcut.CtrlC;
    }
    static readonly char[] AppSeparators = {'\r', '\n', ',', ';', '，', '；', ' ', '\t'};
    internal static HashSet<string> ParseExcludedApps(string raw) {
        var set=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(String.IsNullOrWhiteSpace(raw)) return set;
        foreach(var part in raw.Split(AppSeparators, StringSplitOptions.RemoveEmptyEntries)) {
            string name=part.Trim().ToLowerInvariant();
            if(name.EndsWith(".exe", StringComparison.Ordinal)) name=name.Substring(0, name.Length-4);
            if(name.Length>0) set.Add(name);
        }
        return set;
    }
    internal static string FormatExcludedApps(IEnumerable<string> names) {
        if(names==null) return "";
        return String.Join("\r\n", ParseExcludedApps(String.Join("\n", names)).OrderBy(x=>x, StringComparer.Ordinal));
    }
    // WPS can host visible PDF renderers in other processes.
    internal static HashSet<uint> PdfProcesses(IntPtr window,string name) {
        var pdf=new HashSet<uint>();
        if(name=="wpspdf") pdf.Add(Pid(window));
        if(name!="wps") return pdf;
        var seen=new HashSet<uint> { Pid(window) };
        EnumChildWindows(window,(child,state)=>{
            if(!IsWindowVisible(child)) return true;
            uint id=Pid(child);
            if(seen.Add(id) && ProcessName(id)=="wpspdf") pdf.Add(id);
            return true;
        },IntPtr.Zero);
        return pdf;
    }
    internal static uint Modifiers(){
        uint m=0;
        if(GetAsyncKeyState(17)<0)m|=2;
        if(GetAsyncKeyState(18)<0)m|=1;
        if(GetAsyncKeyState(16)<0)m|=4;
        if(GetAsyncKeyState(91)<0 || GetAsyncKeyState(92)<0)m|=8;
        return m;
    }
}
