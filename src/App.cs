using System;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using F=System.Windows.Forms;

partial class App : Application {
    readonly LocalTranslator translator = new LocalTranslator();
    ComponentSetup components = ComponentSetup.Default;
    ArgosTranslator argos = new ArgosTranslator();
    bool useArgos;
    GlassAppearance appearance;
    HwndSource sink;
    F.NotifyIcon tray;

    string config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "划词翻译", "hotkey.txt");
    string ConfigFile(string name) { return Path.Combine(Path.GetDirectoryName(config), name); }
    string EnginePath { get { return ConfigFile("engine.txt"); } }
    string WelcomePath { get { return ConfigFile("welcome-v1.txt"); } }
    string GlossaryPath { get { return ConfigFile("glossary.json"); } }
    bool NeedsWelcome { get { return !File.Exists(EnginePath) && !File.Exists(WelcomePath); } }

    [STAThread]
    static void Main() {
        bool first;
        using (var single = new Mutex(true, @"Local\SimpleSelectionTranslator_01", out first))
            if (first) new App().Run();
    }

    protected override void OnStartup(StartupEventArgs e) {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        appearance = GlassAppearance.Load(ConfigFile("appearance.xml"));
        useArgos = File.Exists(EnginePath) ? AtomicFile.ReadSetting(EnginePath).Trim() == "argos" : components.BasicReady;
        if (Array.IndexOf(e.Args, "--engine-settings") >= 0 || NeedsWelcome)
            Dispatcher.BeginInvoke(new Action(() => ShowSettingsPage(true)));

        sink = new HwndSource(new HwndSourceParameters("SelectionTranslatorMessageSink") { WindowStyle=0, Width=0, Height=0 });
        sink.AddHook(Message);
        var menu = new TrayMenu(
            BeginScreenshot,
            () => ShowSettingsSection(GlossaryPageIndex, false),
            () => SetHotkeysPaused(!HotkeysPaused),
            ToggleStartup,
            ShowSettings,
            Shutdown);
        menu.Opening += (s, args) => menu.RefreshState(HotkeysPaused, AutoStart.IsEnabled());
        tray = new F.NotifyIcon {
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(F.Application.ExecutablePath),
            Text="译澈 Glossa · 翻译与写作", Visible=true, ContextMenuStrip=menu
        };
        tray.DoubleClick += (s,args) => ShowSettings();
        StartHotkeys();
    }

    void ToggleStartup() {
        try {
            bool next = !AutoStart.IsEnabled();
            AutoStart.SetEnabled(next);
            if (tray != null)
                tray.ShowBalloonTip(1800, "译澈", next ? "已开启开机自启。" : "已关闭开机自启。", F.ToolTipIcon.Info);
        } catch (Exception ex) {
            if (tray != null)
                tray.ShowBalloonTip(2400, "译澈", "无法更新开机自启：" + ex.Message, F.ToolTipIcon.Warning);
        }
    }

    void SelectEngine(bool basic) {
        AtomicFile.Save(EnginePath, basic ? "argos" : "ollama");
        if (useArgos && !basic) ReloadArgos();
        useArgos = basic;
    }
    void ReloadArgos() {
        argos.Dispose();
        argos = new ArgosTranslator(components.TranslationRoot);
    }

    // Every action takes exclusive ownership of the same card.
    void Dismiss() {
        EndWriting();
        Cancel();
        ClearScreenshot();
        selectedRange = null;
        selectedWindow = IntPtr.Zero;
        source = answer = null;
        if (card != null) {
            SetSpinner(false);
            ResetPopup();
            card.Hide();
            body.Text = "";
        }
        UnregisterHotKey(sink.Handle, EscapeId);
        UpdateMouse();
    }

    protected override void OnExit(ExitEventArgs e) {
        Dismiss();
        StopHotkeys();
        if (tray != null) {
            tray.Visible = false;
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
        }
        argos.Dispose();
        translator.Dispose();
        sink.Dispose();
        base.OnExit(e);
    }
}
