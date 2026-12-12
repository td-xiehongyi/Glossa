using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Automation;
using F=System.Windows.Forms;

partial class App : Application {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr w,int id,uint mod,uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr w,int id);
    delegate IntPtr Hook(int code,IntPtr msg,IntPtr data);
    [DllImport("user32",SetLastError=true)] static extern IntPtr SetWindowsHookEx(int type,Hook fn,IntPtr module,uint thread);
    [DllImport("kernel32",CharSet=CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr h,int code,IntPtr msg,IntPtr data);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd,out WinRect rect);
    [StructLayout(LayoutKind.Sequential)] struct WinRect { public int left,top,right,bottom; }
    readonly LocalTranslator translator=new LocalTranslator();
    ComponentSetup components = ComponentSetup.Default;
    ArgosTranslator argos = new ArgosTranslator();
    bool useArgos;
    string EnginePath { get { return Path.Combine(Path.GetDirectoryName(config), "engine.txt"); } }
    readonly SemaphoreSlim capture=new SemaphoreSlim(1,1);
    HwndSource sink; F.NotifyIcon tray; Window card;
    TextBlock body; ScrollViewer scroll; Button copy,retry,language,configure;
    System.Windows.Shapes.Path tip;
    double selectionTop;
    string source,target,answer; CancellationTokenSource current;
    IntPtr mouseHook,keyHook; Hook mouseFn,keyFn; int activity; bool copying;
    int hotkeyId=1;
    bool keyboardRegistered;
    uint pressedSide;
    [DllImport("user32")] static extern short GetAsyncKeyState(int key);
    uint mods=0,vk=5; Point anchor;
    string config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"划词翻译","hotkey.txt");
    [STAThread] static void Main(){bool first;using(var single=new Mutex(true,"Local\\SimpleSelectionTranslator_01",out first)){if(first)new App().Run();}}
    protected override void OnStartup(StartupEventArgs e){
        base.OnStartup(e);ShutdownMode=ShutdownMode.OnExplicitShutdown;
        appearance=GlassAppearance.Load(AppearancePath);
        try { useArgos = File.Exists(EnginePath) ? File.ReadAllText(EnginePath).Trim() == "argos" : components.BasicReady; }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (Array.IndexOf(e.Args, "--engine-settings") >= 0 || NeedsWelcome)
            Dispatcher.BeginInvoke(new Action(() => ShowSettingsPage(true)));
        sink=new HwndSource(new HwndSourceParameters("SelectionTranslatorMessageSink"){WindowStyle=0,Width=0,Height=0});
        sink.AddHook(Message);
        if(File.Exists(config)){try{var parts=File.ReadAllText(config).Split(',');uint m,k;if(parts.Length==2&&uint.TryParse(parts[0],out m)&&uint.TryParse(parts[1],out k)&&ValidBinding(m,k)){mods=m;vk=k;}}catch(Exception){}}
        tray=new F.NotifyIcon {Icon=System.Drawing.Icon.ExtractAssociatedIcon(F.Application.ExecutablePath),Text="译澈 Glossa · 翻译与写作",Visible=true,ContextMenuStrip=new TrayMenu(ShowSettings,()=>Shutdown())};
        tray.DoubleClick+=(s,a)=>ShowSettings();
        mouseFn=Mouse;keyFn=Keyboard;
        UpdateMouse();
        if(!IsSide(vk))keyboardRegistered=RegisterHotKey(sink.Handle,hotkeyId,mods|0x4000,vk);
        PrepareActionKeys();
        if(IsSide(vk) ? mouseHook==IntPtr.Zero : !keyboardRegistered)MessageBox.Show("无法启用翻译快捷键，请在托盘菜单中修改。","Glossa");
    }
    static bool IsSide(uint k){return k==5 || k==6;}
    static bool ValidBinding(uint m,uint k){
        return m<8 && (IsSide(k) || m!=0 && (k>=65&&k<=90 || k>=48&&k<=57 || k>=112&&k<=123));
    }
    static string KeyName(uint k){
        if(IsSide(k))return SideName(k);
        if(k>=112)return "F"+(k-111);
        return ((char)k).ToString();
    }
    bool ActivateBinding(uint m,uint k){
        if(!ValidBinding(m,k))return false;
        for(int i=0;i<actionKeys.Length;i++) if(actionRegistered[i] && actionMods[i]==m && actionKeys[i]==k)return false;
        if(IsSide(k)){
            if(mouseHook==IntPtr.Zero)mouseHook=SetWindowsHookEx(14,mouseFn,GetModuleHandle(null),0);
            if(mouseHook==IntPtr.Zero)return false;
        }else{
            if(keyboardRegistered && mods==m && vk==k)return true;
            int next=hotkeyId==1?3:1;
            if(!RegisterHotKey(sink.Handle,next,m|0x4000,k))return false;
            if(keyboardRegistered)UnregisterHotKey(sink.Handle,hotkeyId);
            hotkeyId=next;
        }
        if(IsSide(k) && keyboardRegistered)UnregisterHotKey(sink.Handle,hotkeyId);
        keyboardRegistered=!IsSide(k);
        mods=m;vk=k;UpdateMouse();
        return true;
    }
    // BindingChoice lists selection first, followed by these keyboard-only actions.
    const int PreviewAction = 0, ReplaceAction = 1, ScreenshotAction = 2;
    static readonly string[] actionFiles = {"writing-preview.txt", "writing-replace.txt", "screenshot.txt"};
    static readonly string[] actionLabels = {"写作预览", "单句替换", "截图翻译"};
    readonly uint[] actionMods={6,6,6}, actionKeys={'K','L','J'};
    readonly int[] actionIds={10,12,14};
    readonly bool[] actionRegistered=new bool[actionFiles.Length];
    string BindingPath(int action) {
        return action==0 ? config : Path.Combine(Path.GetDirectoryName(config),actionFiles[action-1]);
    }
    void PrepareActionKeys() {
        for(int i=0;i<actionKeys.Length;i++) {
            string path=BindingPath(i+1);
            try {
                if(File.Exists(path)) {
                    var fields=File.ReadAllText(path).Split(',');
                    uint m,k;
                    if(fields.Length==2 && uint.TryParse(fields[0],out m) && uint.TryParse(fields[1],out k) && !IsSide(k) && ValidBinding(m,k)) {
                        actionMods[i]=m; actionKeys[i]=k;
                    }
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            if(!SetActionKey(i,actionMods[i],actionKeys[i]))
                tray.ShowBalloonTip(2400,"译澈",actionLabels[i]+"快捷键被占用，请在设置中更换。",F.ToolTipIcon.Info);
        }
    }
    bool SetActionKey(int i,uint m,uint k) {
        if(IsSide(k) || !ValidBinding(m,k) || (mods==m && vk==k)) return false;
        for(int other=0;other<actionKeys.Length;other++)
            if(other!=i && actionRegistered[other] && actionKeys[other]==k && actionMods[other]==m) return false;
        if(actionRegistered[i] && actionMods[i]==m && actionKeys[i]==k) return true;
        int id=actionIds[i];
        int next=actionRegistered[i] ? (id%2==0?id+1:id-1) : id;
        if(!RegisterHotKey(sink.Handle,next,m|0x4000,k)) return false;
        if(actionRegistered[i]) UnregisterHotKey(sink.Handle,id);
        actionRegistered[i]=true; actionIds[i]=next; actionKeys[i]=k; actionMods[i]=m;
        return true;
    }

    Window settingsWindow;
    void ShowSettings(){ ShowSettingsPage(false); }
    void ShowSettingsPage(bool showEngine){
        if(settingsWindow!=null){
            if(settingsWindow.WindowState==WindowState.Minimized)settingsWindow.WindowState=WindowState.Normal;
            if(showEngine)((TabControl)((Border)settingsWindow.Content).FindName("Pages")).SelectedIndex=EnginePage;
            settingsWindow.Activate();return;
        }
        Dismiss();
        var w=new Window{Title="Glossa 设置",Width=Math.Min(720,SystemParameters.WorkArea.Width),Height=Math.Min(760,SystemParameters.WorkArea.Height),
            MaxWidth=SystemParameters.WorkArea.Width,MaxHeight=SystemParameters.WorkArea.Height,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            Topmost=true,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize};
        Border shell,panel;
        using(var stream=typeof(App).Assembly.GetManifestResourceStream("Settings.xaml"))
            shell=(Border)System.Windows.Markup.XamlReader.Load(stream);
        using(var stream=typeof(App).Assembly.GetManifestResourceStream("Hotkeys.xaml"))
            panel=(Border)System.Windows.Markup.XamlReader.Load(stream);
        w.Content=shell;
        var pages=(TabControl)shell.FindName("Pages");
        ((TabItem)pages.Items[0]).Content=panel;
        ((TabItem)pages.Items[1]).Content=appearance.CreatePage(w,AppearancePath,chosen=>{
            appearance=chosen;
            if(card!=null){card.Close();card=null;}
        });
        new EnginePanel(this, w, shell, showEngine && NeedsWelcome);
        if (showEngine) pages.SelectedItem = shell.FindName("EngineTab");
        var rows=(StackPanel)panel.FindName("KeyboardRows");
        var caps=(WrapPanel)panel.FindName("SelectionCaps");
        var status=(TextBlock)panel.FindName("Status");
        var save=(Button)panel.FindName("SaveButton");
        uint m=mods,k=vk;
        var bindingChoice=(ComboBox)panel.FindName("BindingChoice");
        int action=0;
        var buttons=new System.Collections.Generic.List<System.Windows.Controls.Primitives.ToggleButton>();
        var capFill=SystemParameters.HighContrast?SystemColors.ControlBrush:new SolidColorBrush(Color.FromRgb(247,251,255));
        var capBorder=SystemParameters.HighContrast?SystemColors.ActiveBorderBrush:new SolidColorBrush(Color.FromRgb(162,186,214));
        var capInk=SystemParameters.HighContrast?SystemColors.ControlTextBrush:new SolidColorBrush(Color.FromRgb(20,45,73));
        Action<uint> refresh=held=>{
            caps.Children.Clear();
            foreach(var b in buttons){
                int code=(int)b.Tag;
                bool selected=code<0?(m&(uint)-code)!=0:k==(uint)code;
                b.IsChecked=code<0 && held!=0?(held&(uint)-code)!=0:selected;
            }
            foreach(var name in new[]{(m&2)!=0?"Ctrl":null,(m&1)!=0?"Alt":null,(m&4)!=0?"Shift":null,KeyName(k)}){
                if(name==null)continue;
                if(caps.Children.Count!=0)caps.Children.Add(new TextBlock{Text="+",Margin=new Thickness(5,0,5,0),VerticalAlignment=VerticalAlignment.Center});
                caps.Children.Add(new Border{Background=capFill,BorderBrush=capBorder,
                    BorderThickness=new Thickness(1,1,1,2),CornerRadius=new CornerRadius(5),Padding=new Thickness(10,4,10,4),
                    Child=new TextBlock{Text=name,FontWeight=FontWeights.SemiBold,Foreground=capInk}});
            }
            save.IsEnabled=ValidBinding(m,k) && (action==0 || !IsSide(k));
            status.Text=save.IsEnabled?"":"请选择 Ctrl、Alt 或 Shift 搭配键盘主键。";
            status.Visibility=save.IsEnabled?Visibility.Collapsed:Visibility.Visible;
        };
        Action<int[],int> addRow=(codes,indent)=>{
            var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(indent,0,0,0)};
            rows.Children.Add(row);
            foreach(int code in codes){
                string name=code==-2?"Ctrl":code==-1?"Alt":code==-4?"Shift":KeyName((uint)code);
                var b=new System.Windows.Controls.Primitives.ToggleButton{Content=name,Tag=code};
                if(code<0)b.Width=68;
                if(code==5 || code==6)b.Width=128;
                if(code==116 || code==120 || code==5)b.Margin=new Thickness(12,2,2,2);
                AutomationProperties.SetName(b,name);
                b.Click+=(s,e)=>{
                    if(code<0)m^=(uint)-code;
                    else{k=(uint)code;uint held=(uint)System.Windows.Input.Keyboard.Modifiers;if(held>0 && held<8)m=held;}
                    refresh(0);
                };
                row.Children.Add(b);buttons.Add(b);
            }
        };
        addRow(new[]{112,113,114,115,116,117,118,119,120,121,122,123},0);
        foreach(var line in new[]{"1234567890","QWERTYUIOP","ASDFGHJKL","ZXCVBNM"}){
            addRow(Array.ConvertAll(line.ToCharArray(),c=>(int)c),line[0]=='1'?0:line[0]=='Q'?12:line[0]=='A'?24:44);
        }
        addRow(new[]{-2,-1,-4,5,6},0);
        refresh(0);
        bindingChoice.SelectionChanged+=(s,e)=>{
            action=bindingChoice.SelectedIndex;
            m=action==0?mods:actionMods[action-1]; k=action==0?vk:actionKeys[action-1];
            refresh(0);
        };
        Action<uint,uint> record=(flags,main)=>{m=flags;k=main;refresh(0);};
        w.PreviewKeyDown+=(s,e)=>{
            if(!panel.IsVisible)return;
            var key=e.Key==Key.System?e.SystemKey:e.Key;
            var flags=(uint)System.Windows.Input.Keyboard.Modifiers;
            if(flags>=8 || key==Key.F4 && flags==1)return;
            uint main=(uint)KeyInterop.VirtualKeyFromKey(key);
            if(main>=160 && main<=165){e.Handled=true;refresh(flags);return;}
            if(!IsSide(main) && ValidBinding(7,main)){e.Handled=true;record(flags,main);}
        };
        w.PreviewKeyUp+=(s,e)=>{
            if(!panel.IsVisible)return;
            uint main=(uint)KeyInterop.VirtualKeyFromKey(e.Key==Key.System?e.SystemKey:e.Key);
            if(main>=160 && main<=165){e.Handled=true;refresh((uint)System.Windows.Input.Keyboard.Modifiers);}
        };
        w.PreviewMouseDown+=(s,e)=>{
            if(!panel.IsVisible)return;
            uint side=e.ChangedButton==MouseButton.XButton1?5u:e.ChangedButton==MouseButton.XButton2?6u:0u;
            uint flags=(uint)System.Windows.Input.Keyboard.Modifiers;
            if(side!=0 && flags<8){e.Handled=true;record(flags,side);}
        };
        save.Click+=(s,e)=>{
            if(!(action==0?ActivateBinding(m,k):SetActionKey(action-1,m,k))){status.Text="组合被占用或无法启用，请换一个。";status.Visibility=Visibility.Visible;return;}
            try{
                Directory.CreateDirectory(Path.GetDirectoryName(config));
                var path=BindingPath(action);var temp=path+".tmp";File.WriteAllText(temp,m+","+k);
                if(File.Exists(path))File.Replace(temp,path,null);else File.Move(temp,path);
                status.Text="快捷键已保存。";status.Visibility=Visibility.Visible;
            }catch(IOException){MessageBox.Show(w,"快捷键已生效，但无法保存。");}
             catch(UnauthorizedAccessException){MessageBox.Show(w,"快捷键已生效，但无法保存。");}
        };
        InitializeSettingsHome(w,shell,showEngine);
        settingsWindow=w;setting=true;
        w.StateChanged+=(s,e)=>{
            setting=w.WindowState!=WindowState.Minimized;
            if(setting)Dismiss();
        };
        recordCurrentHotkey=(flags,key)=>{if(w.IsActive && panel.IsVisible)record(flags,key);};
        try{w.ShowDialog();}finally{settingsWindow=null;recordCurrentHotkey=null;setting=false;}
    }
    Action<uint,uint> recordCurrentHotkey;
    bool setting;
    GlassAppearance appearance;
    string AppearancePath { get { return Path.Combine(Path.GetDirectoryName(config),"appearance.xml"); } }
    static string SideName(uint key){return key==5?"鼠标侧键 1（后退）":"鼠标侧键 2（前进）";}
    static uint MouseModifiers(){
        uint m=0;
        if(GetAsyncKeyState(17)<0)m|=2;
        if(GetAsyncKeyState(18)<0)m|=1;
        if(GetAsyncKeyState(16)<0)m|=4;
        if(GetAsyncKeyState(91)<0 || GetAsyncKeyState(92)<0)m|=8;
        return m;
    }
    IntPtr Message(IntPtr w,int msg,IntPtr id,IntPtr lp,ref bool handled){
        if(msg!=0x312)return IntPtr.Zero;
        handled=true;
        int number=id.ToInt32();
        if(number==hotkeyId && keyboardRegistered){
            if(!setting) BeginSelection(); else if(recordCurrentHotkey!=null)recordCurrentHotkey(mods,vk);
        } else if(number==2) Dismiss();
        else for(int i=0;i<actionKeys.Length;i++){
            if(!actionRegistered[i] || number!=actionIds[i])continue;
            if(setting){if(recordCurrentHotkey!=null)recordCurrentHotkey(actionMods[i],actionKeys[i]);}
            else if(i==ScreenshotAction)BeginScreenshot();
            else if(i==PreviewAction)ToggleWriting();
            else if(i==ReplaceAction)ReplaceWriting();
        }
        return IntPtr.Zero;
    }
    IntPtr Keyboard(int code,IntPtr m,IntPtr d){
        if(code>=0 && copying && (Marshal.ReadInt32(d,8)&16)==0 && (m.ToInt32()==256 || m.ToInt32()==260))activity++;
        return CallNextHookEx(IntPtr.Zero,code,m,d);
    }
    IntPtr Mouse(int code,IntPtr m,IntPtr d){
        int msg=m.ToInt32();
        if(code>=0 && (msg==0x20B || msg==0x20C)){
            uint side=(uint)(Marshal.ReadInt32(d,8)>>16)+4;
            if(msg==0x20B && !setting && side==vk && IsSide(side) && MouseModifiers()==mods){
                pressedSide=side;return new IntPtr(1);
            }
            if(msg==0x20C && pressedSide==side){
                pressedSide=0;
                if(!setting && side==vk)Dispatcher.BeginInvoke(new Action(BeginSelection));
                return new IntPtr(1);
            }
        }
        if(code>=0 && (msg==513 || msg==516 || msg==519 || msg==523)){
            if(copying)activity++;
            if(writing!=null && writing.Editor!=null){
                var point=new System.Drawing.Point(Marshal.ReadInt32(d),Marshal.ReadInt32(d,4));
                var hit=GetAncestor(WindowFromPoint(point),2);
                bool onCard=card!=null && card.IsVisible && hit==new WindowInteropHelper(card).Handle;
                if(!onCard && (hit!=writing.Editor.Window || !writing.Bounds.Contains(point.X,point.Y))) Dismiss();
            } else if(!pinned && card!=null && card.IsVisible){
                int x=Marshal.ReadInt32(d),y=Marshal.ReadInt32(d,4);
                var hwnd=new WindowInteropHelper(card).Handle;
                if(isScreenshot){
                    // The low-level mouse hook and the screenshot use physical screen pixels.
                    try { if(!ScreenPixels.CardRectangle(hwnd).Contains(x,y))Dismiss(); }
                    catch(System.ComponentModel.Win32Exception) { }
                } else {
                    WinRect r;
                    if(GetWindowRect(hwnd,out r) && (x<r.left || x>=r.right || y<r.top || y>=r.bottom))Dismiss();
                }
            }
        }return CallNextHookEx(IntPtr.Zero,code,m,d);
    }
    void UpdateMouse(){if(IsSide(vk) || copying || writing!=null || card!=null&&card.IsVisible){if(mouseHook==IntPtr.Zero)mouseHook=SetWindowsHookEx(14,mouseFn,GetModuleHandle(null),0);}else if(mouseHook!=IntPtr.Zero){UnhookWindowsHookEx(mouseHook);mouseHook=IntPtr.Zero;}}
    void Cancel(){if(current!=null){current.Cancel();current.Dispose();current=null;}}
    void Dismiss(){EndWriting();Cancel();ClearScreenshot();source=answer=null;SetSpinner(false);if(card!=null){ResetPopup();card.Hide();body.Text="";}UnregisterHotKey(sink.Handle,2);UpdateMouse();}
    async void BeginSelection(){
        var original=Selection.GetForegroundWindow();Dismiss();
        var cursor=F.Cursor.Position;anchor=new Point(cursor.X,cursor.Y+12);
        selectionTop=cursor.Y-12;
        current=new CancellationTokenSource();var token=current.Token;
        try{
            await capture.WaitAsync(token);
            Selection value;
            try{
                var selectionPoint=new Point(cursor.X,cursor.Y);
                var direct=Task.Run(()=>Selection.ReadDirect(original,selectionPoint));
                value=await Task.WhenAny(direct,Task.Delay(650,token))==direct?await direct:null;
                token.ThrowIfCancellationRequested();
                if(original!=Selection.GetForegroundWindow())return;
                if(value==null){
                    copying=true;UpdateMouse();keyHook=SetWindowsHookEx(13,keyFn,GetModuleHandle(null),0);
                    try{if(keyHook!=IntPtr.Zero && mouseHook!=IntPtr.Zero)value=await Selection.CopyFallback(original,sink.Handle,()=>activity,token);}
                    finally{if(keyHook!=IntPtr.Zero)UnhookWindowsHookEx(keyHook);keyHook=IntPtr.Zero;copying=false;UpdateMouse();}
                }
            }finally{capture.Release();}
            token.ThrowIfCancellationRequested();
            if(value==null || string.IsNullOrWhiteSpace(value.Text)){Display("未获取到选中文字，请重新选择。");return;}
            if(value.Text.Length>4000){Display("选区较长，请分段选择（每次最多 4000 个字符）。");return;}
            if(!value.Bounds.IsEmpty){
                anchor=new Point(value.Bounds.Left+Math.Min(26,value.Bounds.Width/2),value.Bounds.Bottom+6);
                selectionTop=value.Bounds.Top-6;
            }
            source=value.Text;target=LocalTranslator.Target(source);RunTranslation();
        }catch(OperationCanceledException){}catch(Exception ex){if(!token.IsCancellationRequested)Display("取词失败："+ex.Message);}
    }
    async void RunTranslation(){
        if(source==null)return;Cancel();current=new CancellationTokenSource();var token=current.Token;
        answer=null;Display("翻译中…");SetSpinner(true);
        try{
            var translated=useArgos ? await argos.Translate(source,target,token) : await translator.Translate(source,target,s=>{if(!token.IsCancellationRequested)Display(s);},token);
            if(token.IsCancellationRequested)return;answer=translated;Display(answer);
        }catch(Exception ex){if(!token.IsCancellationRequested){Display("翻译失败。"+ex.Message);retry.Visibility=Visibility.Visible;configure.Visibility=Visibility.Visible;}}
    }
    Button Action(string label,Action click){var b=new Button{Content=label};b.Click+=(s,e)=>click();return b;}
    void BuildCard(){
        card=new Window{Title="Glossa",WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowActivated=false,ShowInTaskbar=false,Topmost=true,SizeToContent=SizeToContent.Height,Width=350,AllowsTransparency=true,Background=Brushes.Transparent};
        DockPanel layout;
        using(var stream=typeof(App).Assembly.GetManifestResourceStream("Popup.xaml"))
            layout=(DockPanel)System.Windows.Markup.XamlReader.Load(stream);
        card.Content=layout;
        tip=(System.Windows.Shapes.Path)layout.FindName("Tip");
        body=(TextBlock)layout.FindName("Body");
        scroll=(ScrollViewer)layout.FindName("Scroll");
        spinner=(FrameworkElement)layout.FindName("Spinner");
        spinnerRotate=(RotateTransform)layout.FindName("SpinnerRotate");
        var row=(WrapPanel)layout.FindName("Actions");
        if(SystemParameters.HighContrast){
            var surface=(Border)layout.FindName("Surface");
            surface.Background=SystemColors.WindowBrush;
            surface.BorderBrush=tip.Stroke=SystemColors.WindowTextBrush;
            tip.Fill=SystemColors.WindowBrush;
            body.Foreground=SystemColors.WindowTextBrush;
            ((Border)layout.FindName("HeaderBand")).Background=SystemColors.WindowBrush;
        }
        BindPopup(layout,row);
        BindScreenshotCard(layout,row);
        BindWritingCard(layout,row);
        card.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){e.Handled=true;Dismiss();}};
        card.SizeChanged+=(s,e)=>Place();
        if(!SystemParameters.HighContrast){
            var style=appearance ?? new GlassAppearance();
            var surface=(Border)layout.FindName("Surface");
            style.Apply(surface,tip,body);
            if(style.Blur)PopupGlass.Attach(card,surface);
        }
    }
    int copyAttempt;
    string CopyLabel(Button button){
        return button==writingCopy?"复制建议":button==copySource?"复制原文":button==shotCopy?"复制译文":"复制";
    }
    async void CopyText(string text, Button button){
        if(string.IsNullOrEmpty(text))return;
        var request=current;
        var attempt=++copyAttempt;
        if(button!=writingCopy){var other=button==copy?copySource:copy;other.Content=CopyLabel(other);}
        uint sequence=Selection.GetClipboardSequenceNumber();
        var result=Selection.TryCopyText(sink.Handle,text,sequence);
        // Yield to the UI while another app holds the clipboard. Only the most
        // recent click on the current card may retry or change its feedback.
        for(int i=1;result==Selection.CopyResult.Busy && i<=12;i++){
            button.Content="重试中…";
            await Task.Delay(Math.Min(250,i*30));
            if(current!=request || copyAttempt!=attempt)return;
            result=Selection.TryCopyText(sink.Handle,text,sequence);
        }
        if(current!=request || copyAttempt!=attempt)return;
        switch(result){
            case Selection.CopyResult.Copied: button.Content="已复制";break;
            case Selection.CopyResult.Busy: button.Content="剪贴板忙";break;
            case Selection.CopyResult.Changed: button.Content="请重新复制";break;
            default: button.Content="复制失败";break;
        }
        await Task.Delay(1200);
        if(current==request && copyAttempt==attempt)button.Content=CopyLabel(button);
    }
    void Display(string message){
        if(card==null)BuildCard();SetSpinner(false);body.Text=message;scroll.ScrollToTop();
        PresentTranslation();
        if(!card.IsVisible){card.Show();RegisterHotKey(sink.Handle,2,0x4000,27);UpdateMouse();}card.UpdateLayout();Place();
    }
    void Place(){if(card==null || !card.IsVisible)return;var src=PresentationSource.FromVisual(card);if(src==null || src.CompositionTarget==null)return;
        if(writing!=null){PlaceWriting(writing,src.CompositionTarget.TransformFromDevice);return;}
        if(!screenshotBounds.IsEmpty && PlaceScreenshot())return;
        var area=F.Screen.FromPoint(new System.Drawing.Point((int)anchor.X,(int)anchor.Y)).WorkingArea;
        var transform=src.CompositionTarget.TransformFromDevice;
        var p=transform.Transform(anchor);var a=transform.Transform(new Point(area.Left,area.Top));var z=transform.Transform(new Point(area.Right,area.Bottom));
        card.Left=Math.Max(a.X,Math.Min(p.X-32,z.X-card.ActualWidth));
        double above=transform.Transform(new Point(anchor.X,selectionTop)).Y;
        bool flip=p.Y+card.ActualHeight>z.Y && above-a.Y>z.Y-p.Y;
        card.Top=Math.Max(a.Y,Math.Min(flip?above-card.ActualHeight:p.Y,z.Y-card.ActualHeight));
        DockPanel.SetDock(tip,flip?Dock.Bottom:Dock.Top);
        tip.RenderTransformOrigin=new Point(.5,.5);
        tip.RenderTransform=flip?new ScaleTransform(1,-1):Transform.Identity;
        tip.Margin=new Thickness(Math.Max(12,Math.Min(p.X-card.Left-13,card.ActualWidth-38)),0,0,0);
    }
    protected override void OnExit(ExitEventArgs e){Dismiss();if(mouseHook!=IntPtr.Zero)UnhookWindowsHookEx(mouseHook);if(tray!=null){tray.Visible=false;tray.ContextMenuStrip.Dispose();tray.Dispose();}UnregisterHotKey(sink.Handle,hotkeyId);for(int i=0;i<actionKeys.Length;i++)if(actionRegistered[i])UnregisterHotKey(sink.Handle,actionIds[i]);argos.Dispose();translator.Dispose();sink.Dispose();base.OnExit(e);}
}

