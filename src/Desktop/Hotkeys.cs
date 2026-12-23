using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Threading;
using System.Threading.Tasks;
using F=System.Windows.Forms;

partial class App {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr w,int id,uint mod,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr w,int id);
    delegate IntPtr Hook(int code,IntPtr msg,IntPtr data);
    [DllImport("user32",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type,Hook fn,IntPtr module,uint thread);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr msg,IntPtr data);
    IntPtr mouseHook;
    Hook mouseFn, keyFn;
    Action[] actions;
    int activity, hotkeyId=1;
    bool copying, keyboardRegistered, hotkeysPaused;
    uint pressedSide, mods, vk=5;
    HashSet<string> excludedApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    string ExcludedAppsPath { get { return ConfigFile("excluded-apps.txt"); } }
    void LoadExcludedApps() {
        excludedApps = Desktop.ParseExcludedApps(AtomicFile.ReadSetting(ExcludedAppsPath));
    }
    internal bool IsSideButtonExcluded(string foregroundProcess, string cursorProcess) {
        if(excludedApps==null || excludedApps.Count==0) return false;
        return (foregroundProcess!=null && excludedApps.Contains(foregroundProcess)) ||
               (cursorProcess!=null && excludedApps.Contains(cursorProcess));
    }
    bool IsSideButtonExcludedAt(System.Drawing.Point point) {
        if(excludedApps==null || excludedApps.Count==0) return false;
        string fg=Desktop.ProcessName(Desktop.Pid(Selection.GetForegroundWindow()));
        string hit=Desktop.ProcessName(Desktop.Pid(Desktop.WindowAt(point)));
        return IsSideButtonExcluded(fg, hit);
    }
    const int EscapeId=2;
    const uint NoRepeat=0x4000;
    bool RegisterEscape() { return RegisterHotKey(sink.Handle,EscapeId,NoRepeat,27); }
    static bool IsSide(uint k){return k==5 || k==6;}
    static bool ValidBinding(uint m,uint k){
        return m<8 && (IsSide(k) || m!=0 && (k>=65&&k<=90 || k>=48&&k<=57 || k>=112&&k<=123));
    }
    static string KeyName(uint k){
        if(IsSide(k))return k==5 ? "鼠标侧键 1（后退）" : "鼠标侧键 2（前进）";
        if(k>=112)return "F"+(k-111);
        return ((char)k).ToString();
    }
    static IEnumerable<string> KeyNames(uint flags,uint key,bool compact=false) {
        if((flags&2)!=0) yield return "Ctrl";
        if((flags&1)!=0) yield return "Alt";
        if((flags&4)!=0) yield return "Shift";
        yield return compact && IsSide(key) ? "鼠标侧键 "+(key-4) : KeyName(key);
    }
    bool SelectionEnabled { get { return IsSide(vk) ? mouseHook!=IntPtr.Zero : keyboardRegistered; } }

    // The first combo-box entry is the only binding that also accepts mouse buttons.
    const int SelectionAction = -1, PreviewAction = 0, ReplaceAction = 1, ScreenshotAction = 2;
    static readonly string[] actionFiles = {"writing-preview.txt", "writing-replace.txt", "screenshot.txt"};
    static readonly string[] actionLabels = {"写作预览", "单句替换", "截图翻译"};
    readonly uint[] actionMods={6,6,6}, actionKeys={'K','L','J'};
    readonly int[] actionIds={10,12,14};
    readonly bool[] actionRegistered=new bool[actionFiles.Length];
    string BindingPath(int action) { return action==SelectionAction ? config : ConfigFile(actionFiles[action]); }
    bool ShortcutEnabled(int action) { return action==SelectionAction ? SelectionEnabled : actionRegistered[action]; }
    IEnumerable<string> ShortcutKeys(int action,bool compact=false) {
        return action==SelectionAction ? KeyNames(mods,vk,compact) : KeyNames(actionMods[action],actionKeys[action]);
    }
    static bool Allowed(int action,uint m,uint k) { return ValidBinding(m,k) && (action==SelectionAction || !IsSide(k)); }
    void ReadBinding(int action, ref uint flags, ref uint key) {
        var fields=AtomicFile.ReadSetting(BindingPath(action)).Split(',');
        uint m,k;
        if(fields.Length!=2 || !uint.TryParse(fields[0],out m) || !uint.TryParse(fields[1],out k)) return;
        if(Allowed(action,m,k)) { flags=m; key=k; }
    }
    void StartHotkeys() {
        mouseFn=Mouse;
        keyFn=Keyboard;
        actions=new Action[] {ToggleWriting, ReplaceWriting, BeginScreenshot};
        LoadExcludedApps();
        ReadBinding(SelectionAction,ref mods,ref vk);
        UpdateMouse();
        if(!IsSide(vk)) keyboardRegistered=RegisterHotKey(sink.Handle,hotkeyId,mods|NoRepeat,vk);
        for(int i=0;i<actionKeys.Length;i++) {
            ReadBinding(i,ref actionMods[i],ref actionKeys[i]);
            if(!BindKeyboard(i,actionMods[i],actionKeys[i]))
                tray.ShowBalloonTip(2400,"译澈",actionLabels[i]+"快捷键被占用，请在设置中更换。",F.ToolTipIcon.Info);
        }
        if(!SelectionEnabled && tray!=null)
            tray.ShowBalloonTip(2800,"译澈","划词翻译快捷键被占用或无法启用，请在设置中更换。",F.ToolTipIcon.Info);
    }
    void StopHotkeys() {
        if(mouseHook!=IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook=IntPtr.Zero; }
        if(keyboardRegistered) { UnregisterHotKey(sink.Handle,hotkeyId); keyboardRegistered=false; }
        for(int i=0;i<actionKeys.Length;i++)
            if(actionRegistered[i]) { UnregisterHotKey(sink.Handle,actionIds[i]); actionRegistered[i]=false; }
    }
    internal bool HotkeysPaused { get { return hotkeysPaused; } }
    internal void SetHotkeysPaused(bool paused) {
        if(hotkeysPaused==paused) return;
        hotkeysPaused=paused;
        if(paused) {
            Dismiss();
            if(keyboardRegistered) { UnregisterHotKey(sink.Handle,hotkeyId); keyboardRegistered=false; }
            for(int i=0;i<actionKeys.Length;i++)
                if(actionRegistered[i]) { UnregisterHotKey(sink.Handle,actionIds[i]); actionRegistered[i]=false; }
            pressedSide=0;
            UpdateMouse();
        } else {
            if(!IsSide(vk)) keyboardRegistered=RegisterHotKey(sink.Handle,hotkeyId,mods|NoRepeat,vk);
            for(int i=0;i<actionKeys.Length;i++) BindKeyboard(i,actionMods[i],actionKeys[i]);
            UpdateMouse();
        }
        if(tray!=null) tray.Text=paused ? "译澈 Glossa（已暂停快捷键）" : "译澈 Glossa · 翻译与写作";
    }
    bool ActivateBinding(uint m,uint k) {
        if(IsSide(k)) {
            if(!ValidBinding(m,k) || !EnsureMouseHook()) return false;
            if(keyboardRegistered) UnregisterHotKey(sink.Handle,hotkeyId);
            keyboardRegistered=false;
        } else if(!BindKeyboard(SelectionAction,m,k)) return false;
        mods=m; vk=k;
        UpdateMouse();
        return true;
    }
    bool BindKeyboard(int action,uint m,uint k) {
        if(IsSide(k) || !ValidBinding(m,k)) return false;
        bool selection=action==SelectionAction;
        if(!selection && mods==m && vk==k) return false;
        for(int i=0;i<actionKeys.Length;i++)
            if(actionRegistered[i] && actionMods[i]==m && actionKeys[i]==k) return i==action;
        if(selection && keyboardRegistered && mods==m && vk==k) return true;

        // Register the replacement first. Failed changes leave the old combination working.
        int id=selection ? hotkeyId : actionIds[action];
        bool registered=selection ? keyboardRegistered : actionRegistered[action];
        // Selection alternates IDs 1 and 3. Each other action owns an even/odd pair.
        int next=selection ? (id==1 ? 3 : 1) : (registered ? id^1 : id);
        if(!RegisterHotKey(sink.Handle,next,m|NoRepeat,k)) return false;
        if(registered) UnregisterHotKey(sink.Handle,id);
        if(selection) { keyboardRegistered=true; hotkeyId=next; }
        else {
            actionRegistered[action]=true; actionIds[action]=next;
            actionMods[action]=m; actionKeys[action]=k;
        }
        return true;
    }
    IntPtr Message(IntPtr w,int msg,IntPtr id,IntPtr lp,ref bool handled) {
        if(msg!=0x312) return IntPtr.Zero;
        handled=true;
        int number=id.ToInt32();
        if(number==EscapeId) Dismiss();
        else if(number==hotkeyId && keyboardRegistered) DispatchKey(mods,vk,BeginSelection);
        else {
            int i=Array.IndexOf(actionIds,number);
            if(i>=0 && actionRegistered[i]) DispatchKey(actionMods[i],actionKeys[i],actions[i]);
        }
        return IntPtr.Zero;
    }
    void DispatchKey(uint flags,uint key,Action run) {
        if(!setting) run();
        else if(recordCurrentHotkey!=null) recordCurrentHotkey(flags,key);
    }
    async Task<Selection> CopySelection(IntPtr original,CancellationToken token) {
        copying=true;
        UpdateMouse();
        var keyHook=SetWindowsHookEx(13,keyFn,GetModuleHandle(null),0);
        try {
            if(keyHook==IntPtr.Zero || mouseHook==IntPtr.Zero) return null;
            return await Selection.CopyFallback(original,sink.Handle,()=>activity,token);
        } finally {
            if(keyHook!=IntPtr.Zero) UnhookWindowsHookEx(keyHook);
            copying=false;
            UpdateMouse();
        }
    }
    IntPtr Keyboard(int code,IntPtr m,IntPtr d){
        if(code>=0 && copying && (Marshal.ReadInt32(d,8)&16)==0 && (m.ToInt32()==256 || m.ToInt32()==260))activity++;
        return CallNextHookEx(IntPtr.Zero,code,m,d);
    }
    IntPtr Mouse(int code,IntPtr m,IntPtr d){
        int msg=m.ToInt32();
        if(code>=0 && (msg==0x20B || msg==0x20C)){
            uint side=(uint)(Marshal.ReadInt32(d,8)>>16)+4;
            if(msg==0x20B && !setting && !hotkeysPaused && side==vk && IsSide(side) && Desktop.Modifiers()==mods){
                var clickPoint=new System.Drawing.Point(Marshal.ReadInt32(d),Marshal.ReadInt32(d,4));
                if(!IsSideButtonExcludedAt(clickPoint)) {
                    pressedSide=side;return new IntPtr(1);
                }
            }
            if(msg==0x20C && pressedSide==side){
                pressedSide=0;
                if(!setting && !hotkeysPaused && side==vk)Dispatcher.BeginInvoke(new Action(BeginSelection));
                return new IntPtr(1);
            }
        }
        if(code>=0 && (msg==513 || msg==516 || msg==519 || msg==523)){
            if(copying)activity++;
            var point=new System.Drawing.Point(Marshal.ReadInt32(d),Marshal.ReadInt32(d,4));
            var hwnd=card!=null && card.IsVisible ? new WindowInteropHelper(card).Handle : IntPtr.Zero;
            if(writing!=null && writing.Editor!=null) {
                var hit=Desktop.WindowAt(point);
                bool onCard=hwnd!=IntPtr.Zero && hit==hwnd;
                if(!onCard && (hit!=writing.Editor.Window || !writing.Bounds.Contains(point.X,point.Y))) Dismiss();
            } else if(!pinned && hwnd!=IntPtr.Zero) {
                try {
                    var bounds=isScreenshot ? ScreenPixels.CardRectangle(hwnd) : ScreenPixels.WindowRectangle(hwnd);
                    if(!bounds.Contains(point)) Dismiss();
                } catch(System.ComponentModel.Win32Exception) {}
            }
        }
        return CallNextHookEx(IntPtr.Zero,code,m,d);
    }
    bool EnsureMouseHook() {
        if(mouseHook==IntPtr.Zero) mouseHook=SetWindowsHookEx(14,mouseFn,GetModuleHandle(null),0);
        return mouseHook!=IntPtr.Zero;
    }
    void UpdateMouse() {
        bool needed=(!hotkeysPaused && IsSide(vk)) || copying || writing!=null || card!=null && card.IsVisible;
        if(needed) EnsureMouseHook();
        else if(mouseHook!=IntPtr.Zero) {
            UnhookWindowsHookEx(mouseHook);
            mouseHook=IntPtr.Zero;
        }
    }
}
