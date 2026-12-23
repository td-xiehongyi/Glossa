using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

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
