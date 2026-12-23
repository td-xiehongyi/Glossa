using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

partial class App {
    Window settingsWindow;
    void ShowSettings(){ ShowSettingsSection(HomePage, false); }
    void ShowSettingsPage(bool showEngine){ ShowSettingsSection(showEngine ? EnginePage : HomePage, false); }
    void ShowSettingsSection(int initialPage, bool manageComponents){
        if(settingsWindow!=null){
            if(settingsWindow.WindowState==WindowState.Minimized)settingsWindow.WindowState=WindowState.Normal;
            var root=(Border)settingsWindow.Content;
            if(manageComponents) root.Find<RadioButton>("NavComponents").IsChecked=true;
            else if(initialPage==EnginePage) root.Find<RadioButton>("NavTranslate").IsChecked=true;
            root.Find<TabControl>("Pages").SelectedIndex=initialPage;
            settingsWindow.Activate();return;
        }
        Dismiss();
        var w=new Window{Title="Glossa 设置",Width=Math.Min(720,SystemParameters.WorkArea.Width),Height=Math.Min(760,SystemParameters.WorkArea.Height),
            MaxWidth=SystemParameters.WorkArea.Width,MaxHeight=SystemParameters.WorkArea.Height,WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,
            Topmost=true,WindowStartupLocation=WindowStartupLocation.CenterScreen,ResizeMode=ResizeMode.NoResize};
        var shell=View.Load<Border>("Settings.xaml");
        var panel=View.Load<Border>("Hotkeys.xaml");
        w.Content=shell;
        var pages=shell.Find<TabControl>("Pages");
        ((TabItem)pages.Items[KeysPage]).Content=panel;
        ((TabItem)pages.Items[AppearancePage]).Content=appearance.CreatePage(w,ConfigFile("appearance.xml"),chosen=>{
            appearance=chosen;
            if(card!=null){card.Close();card=null;}
        });
        bool welcome = initialPage == EnginePage && !manageComponents && NeedsWelcome;
        new EnginePanel(this, w, shell, welcome);
        BindHotkeyPage(w,panel);
        InitializeSettingsHomeAt(w,shell,initialPage,manageComponents);
        settingsWindow=w;setting=true;
        w.StateChanged+=(s,e)=>{
            setting=w.WindowState!=WindowState.Minimized;
            if(setting)Dismiss();
        };
        try{w.ShowDialog();}finally{settingsWindow=null;recordCurrentHotkey=null;setting=false;}
    }
    Action<uint,uint> recordCurrentHotkey;
    bool setting;

    // Keep the first three page indices stable for existing shortcuts and desktop tests.
    const int KeysPage = 0, AppearancePage = 1, EnginePage = 2, HomePage = 3, GlossaryPageIndex = 6;

    void InitializeSettingsHome(Window w, Border shell, bool showEngine) {
        InitializeSettingsHomeAt(w, shell, showEngine ? EnginePage : HomePage, false);
    }
    void InitializeSettingsHomeAt(Window w, Border shell, int initialPage, bool manageComponents) {
        if (SystemParameters.HighContrast) {
            var resources = shell.Resources;
            foreach (string name in new[] { "Paper", "Sidebar", "HomePaper", "Key", "Hover", "Selected" })
                resources["Settings" + name] = SystemColors.WindowBrush;
            foreach (string name in new[] { "Ink", "Muted", "Line", "Edge", "KeyBorder", "Warning" })
                resources["Settings" + name] = SystemColors.WindowTextBrush;
            resources["SettingsReady"] = resources["SettingsBlue"] = SystemColors.HighlightBrush;
            resources["SettingsAccentText"] = SystemColors.HighlightTextBrush;
        }
        var icon = shell.Find<Image>("BrandIcon");
        using (var stream = typeof(App).Assembly.GetManifestResourceStream("app-icon.png"))
            if (stream != null) icon.Source = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var version = typeof(App).Assembly.GetName().Version;
        shell.Find<TextBlock>("BuildInfo").Text = version == null || version == new Version(0,0,0,0)
            ? "本地构建版" : "版本 " + (version.Revision == 0 ? version.ToString(3) : version.ToString());

        Action changeSize = () => w.WindowState = w.WindowState == WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized;
        var maximize = shell.OnClick("MaximizeButton", changeSize);
        w.StateChanged += (s,e) => {
            bool expanded = w.WindowState == WindowState.Maximized;
            maximize.Content = expanded ? "\uE923" : "\uE922";
            maximize.ToolTip = expanded ? "向下还原" : "最大化";
            AutomationProperties.SetName(maximize, (string)maximize.ToolTip);
        };
        MouseButtonEventHandler drag = (s,e) => {
            if (e.ClickCount == 2) changeSize();
            else if (w.WindowState == WindowState.Normal && e.LeftButton == MouseButtonState.Pressed) w.DragMove();
        };
        shell.Find<DockPanel>("TitleBar").MouseLeftButtonDown += drag;
        var brand = shell.Find<StackPanel>("Brand");
        brand.MouseLeftButtonDown += drag;
        shell.OnClick("MinimizeButton", () => w.WindowState = WindowState.Minimized);
        shell.OnClick("CloseButton", w.Close);
        shell.OnClick("HomeDone", w.Close);

        var pages = shell.Find<TabControl>("Pages");
        var heading = shell.Find<TextBlock>("PageHeading");
        var side = shell.Find<ColumnDefinition>("SidebarColumn");
        var paper = shell.Find<Border>("PagePaper");
        var header = shell.Find<Border>("HeaderPaper");
        var brandName = shell.Find<TextBlock>("BrandName");
        var choices = ((Border)((TabItem)pages.Items[KeysPage]).Content).Find<ComboBox>("BindingChoice");
        var componentsNav = shell.Find<RadioButton>("NavComponents");
        var nav = Array.ConvertAll(new[] {"NavKeys", "NavAppearance", "NavTranslate", "NavHome", "NavWriting", "NavAbout", "NavGlossary"},
            name => shell.Find<RadioButton>(name));
        Action<int> edit = key => {
            pages.SelectedIndex = KeysPage;
            choices.SelectedIndex = key + 1;
            FocusPageItem(choices, () => true);
        };
        var shortcutRows = shell.Find<StackPanel>("HomeShortcuts");
        Action sync = () => {
            int index = pages.SelectedIndex;
            if (index < 0) return;
            // The two views share the installer without changing the selected engine.
            bool managing = index == EnginePage && componentsNav.IsChecked == true;
            if (index == EnginePage) {
                foreach (var name in new[] { "ManageIntro", "BasicHeading", "ModelHeading", "ComponentNote", "StoragePanel" })
                    shell.Find<UIElement>(name).Visibility = View.Visible(managing);
                foreach (var name in new[] { "SetupIntro", "ArgosChoice", "OllamaChoice", "TrialPanel", "EngineActions" })
                    shell.Find<UIElement>(name).Visibility = View.Visible(!managing);
            }
            var current = managing ? componentsNav : nav[index];
            current.IsChecked = true;
            heading.Text = managing ? (string)componentsNav.Content : (string)((TabItem)pages.Items[index]).Header;
            // GlassAppearance clips only its sample, so no solid backing may sit below it.
            paper.Visibility = View.Visible(index != AppearancePage);
            paper.SetResourceReference(Border.BackgroundProperty, index == HomePage ? "SettingsHomePaper" : "SettingsPaper");
            header.Background = index == AppearancePage ? (Brush)shell.Resources["SettingsPaper"] : Brushes.Transparent;
            if (index == HomePage) {
                shortcutRows.Children.Clear();
                AddSettingShortcut(shell, shortcutRows, "划词翻译", "\uE8C1", SelectionAction, edit);
                AddSettingShortcut(shell, shortcutRows, "截图翻译", null, ScreenshotAction, edit);
                AddSettingShortcut(shell, shortcutRows, "写作预览", "\uE70F", PreviewAction, edit);
                AddSettingShortcut(shell, shortcutRows, "采纳当前句", "\uE73A", ReplaceAction, edit);
            }
        };
        Action<int> navigate = index => {
            if (pages.SelectedIndex == index) sync();
            else pages.SelectedIndex = index;
        };
        foreach (var item in nav) item.Checked += (s,e) => {
            int index = Array.IndexOf(nav, item);
            if (pages.SelectedIndex != index || index == EnginePage) navigate(index);
        };
        Action<string> manage = name => {
            componentsNav.IsChecked = true;
            navigate(EnginePage);
            FocusPageItem(shell.Find<FrameworkElement>(name), () => componentsNav.IsChecked == true);
        };
        componentsNav.Click += (s,e) => manage("InstallBasic");
        pages.SelectionChanged += (s,e) => { if (e.Source == pages) sync(); };
        shell.OnClick("TranslationRow", () => nav[EnginePage].IsChecked = true);
        shell.OnClick("RecognitionRow", () => manage("InstallBasic"));
        shell.OnClick("ProofreadingRow", () => manage("InstallModel"));
        shell.OnClick("WritingModel", () => manage("InstallModel"));
        shell.OnClick("WritingKeys", () => edit(PreviewAction));
        shell.OnClick("AcceptKeys", () => edit(ReplaceAction));
        var autoStart = shell.Find<CheckBox>("AutoStartToggle");
        var autoStartStatus = shell.Find<TextBlock>("AutoStartStatus");
        bool syncingStartup = true;
        autoStart.IsChecked = AutoStart.IsEnabled();
        syncingStartup = false;
        RoutedEventHandler toggleStartup = (s,e) => {
            if (syncingStartup) return;
            bool enable = autoStart.IsChecked == true;
            try {
                AutoStart.SetEnabled(enable);
                autoStartStatus.Text = enable ? "已开启开机自启。" : "已关闭开机自启。";
                autoStartStatus.SetResourceReference(TextBlock.ForegroundProperty, "SettingsMuted");
                autoStartStatus.Visibility = Visibility.Visible;
            } catch (Exception ex) {
                syncingStartup = true;
                autoStart.IsChecked = !enable;
                syncingStartup = false;
                autoStartStatus.Text = "无法更新开机自启：" + ex.Message;
                autoStartStatus.SetResourceReference(TextBlock.ForegroundProperty, "SettingsWarning");
                autoStartStatus.Visibility = Visibility.Visible;
            }
        };
        autoStart.Checked += toggleStartup;
        autoStart.Unchecked += toggleStartup;
        new GlossaryPanel(this, shell);
        if (manageComponents) componentsNav.IsChecked = true;
        navigate(initialPage);

        var allNav = new System.Collections.Generic.List<RadioButton>(nav) { componentsNav };
        shell.SizeChanged += (s,e) => {
            bool compact = shell.ActualWidth < 670;
            bool low = shell.ActualHeight < 575;
            side.Width = new GridLength(compact ? 79 : 220);
            brand.Margin = new Thickness(compact ? 0 : 22,0,0,6);
            brand.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            brand.Height = low ? 68 : 116;
            icon.Width = icon.Height = compact ? 38 : 49;
            brandName.Visibility = View.Visible(!compact);
            heading.Margin = low ? new Thickness(26,0,26,10) : new Thickness(26,7,26,22);
            foreach (var item in allNav) {
                item.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                item.Height = low ? 40 : 49;
                item.Margin = low ? new Thickness(8,2,8,2) : new Thickness(10,4,10,4);
            }
        };
    }

    static void FocusPageItem(FrameworkElement item, Func<bool> stillSelected) {
        item.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
            if (!item.IsVisible || !stillSelected()) return;
            item.BringIntoView();
            if (item.IsEnabled) item.Focus();
        }));
    }

    void AddSettingShortcut(Border shell, StackPanel rows, string label, string glyph, int action, Action<int> edit) {
        var row = shell.Create<Button>("ShortcutRow");
        rows.Children.Add(row);
        var icon = row.Find<TextBlock>("Glyph");
        icon.Text = glyph;
        icon.Visibility = View.Visible(glyph != null);
        row.Find<UIElement>("Frame").Visibility = View.Visible(glyph == null);
        row.Find<TextBlock>("Label").Text = label;
        bool enabled = ShortcutEnabled(action);
        row.Find<TextBlock>("Warning").Visibility = View.Visible(!enabled);
        var names = ShortcutKeys(action, true);
        row.Find<WrapPanel>("Keys").AddKeys(names);
        row.ToolTip = "修改" + label + "快捷键";
        string shortcut = String.Join(" + ", names) + (enabled ? "" : "，未启用");
        AutomationProperties.SetName(row, label + "，" + shortcut + "，点击修改");
        row.Click += (s,e) => edit(action);
        rows.Children.Add(new Border { Style=(Style)shell.Resources["Rule"], Margin=new Thickness(0) });
    }
}
