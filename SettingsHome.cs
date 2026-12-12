using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

partial class App {
    // Keep the first three page indices stable for existing shortcuts and desktop tests.
    const int KeysPage = 0, AppearancePage = 1, EnginePage = 2, HomePage = 3, WritingPage = 4, AboutPage = 5;

    void InitializeSettingsHome(Window w, Border shell, bool showEngine) {
        if (SystemParameters.HighContrast) {
            var resources = shell.Resources;
            foreach (string name in new[] { "Paper", "Sidebar", "HomePaper", "Key" })
                resources["Settings" + name] = SystemColors.WindowBrush;
            foreach (string name in new[] { "Ink", "Muted", "Line", "Edge", "KeyBorder", "Warning" })
                resources["Settings" + name] = SystemColors.WindowTextBrush;
            resources["SettingsReady"] = resources["SettingsBlue"] = SystemColors.HighlightBrush;
            resources["SettingsAccentText"] = SystemColors.HighlightTextBrush;
            resources["SettingsHover"] = resources["SettingsSelected"] = SystemColors.WindowBrush;
        }
        using (var stream = typeof(App).Assembly.GetManifestResourceStream("app-icon.png")) {
            if (stream != null)
                ((Image)shell.FindName("BrandIcon")).Source = BitmapFrame.Create(stream,
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        var version = typeof(App).Assembly.GetName().Version;
        ((TextBlock)shell.FindName("BuildInfo")).Text = version == null || version == new Version(0,0,0,0)
            ? "本地构建版" : "版本 " + version;

        var maximize = (Button)shell.FindName("MaximizeButton");
        Action changeSize = () => w.WindowState = w.WindowState == WindowState.Maximized
            ? WindowState.Normal : WindowState.Maximized;
        maximize.Click += (s,e) => changeSize();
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
        ((DockPanel)shell.FindName("TitleBar")).MouseLeftButtonDown += drag;
        ((StackPanel)shell.FindName("Brand")).MouseLeftButtonDown += drag;
        ((Button)shell.FindName("MinimizeButton")).Click += (s,e) => w.WindowState = WindowState.Minimized;
        ((Button)shell.FindName("CloseButton")).Click += (s,e) => w.Close();
        ((Button)shell.FindName("HomeDone")).Click += (s,e) => w.Close();

        var pages = (TabControl)shell.FindName("Pages");
        var heading = (TextBlock)shell.FindName("PageHeading");
        var side = (ColumnDefinition)shell.FindName("SidebarColumn");
        var paper = (Border)shell.FindName("PagePaper");
        var header = (Border)shell.FindName("HeaderPaper");
        var brand = (StackPanel)shell.FindName("Brand");
        var brandName = (TextBlock)shell.FindName("BrandName");
        var choices = (ComboBox)((Border)((TabItem)pages.Items[KeysPage]).Content).FindName("BindingChoice");
        var componentsNav = (RadioButton)shell.FindName("NavComponents");
        var nav = Array.ConvertAll(new[] {"NavKeys", "NavAppearance", "NavTranslate", "NavHome", "NavWriting", "NavAbout", "NavGlossary"},
            name => (RadioButton)shell.FindName(name));
        Action<int> edit = key => {
            pages.SelectedIndex = KeysPage;
            choices.SelectedIndex = key;
            choices.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                if (choices.IsVisible) { choices.BringIntoView(); choices.Focus(); }
            }));
        };
        // Both views share the same installer, detection state and cancellation token.
        // Keep management independent of the current (possibly unsaved) engine choice.
        Action<bool> componentView = managing => {
            foreach (var name in new[] { "ManageIntro", "BasicHeading", "ModelHeading", "ComponentNote" })
                ((UIElement)shell.FindName(name)).Visibility = managing ? Visibility.Visible : Visibility.Collapsed;
            foreach (var name in new[] { "SetupIntro", "ArgosChoice", "OllamaChoice", "TrialPanel", "EngineActions" })
                ((UIElement)shell.FindName(name)).Visibility = managing ? Visibility.Collapsed : Visibility.Visible;
        };
        Action<string> manage = name => {
            componentsNav.IsChecked = true;
            pages.SelectedIndex = EnginePage;
            heading.Text = (string)componentsNav.Content;
            componentView(true);
            var item = (FrameworkElement)shell.FindName(name);
            item.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => {
                if (!item.IsVisible || componentsNav.IsChecked != true) return;
                item.BringIntoView();
                if (item.IsEnabled) item.Focus();
            }));
        };
        var shortcutRows = (StackPanel)shell.FindName("HomeShortcuts");
        Action sync = () => {
            int index = pages.SelectedIndex;
            if (index < 0) return;
            bool managing = index == EnginePage && componentsNav.IsChecked == true;
            if(index == EnginePage) componentView(managing);
            var current = managing ? componentsNav : nav[index];
            current.IsChecked = true;
            heading.Text = managing ? (string)componentsNav.Content : (string)((TabItem)pages.Items[index]).Header;
            // GlassAppearance clips only its sample, so no solid backing may sit below it.
            paper.Visibility = index == AppearancePage ? Visibility.Collapsed : Visibility.Visible;
            paper.SetResourceReference(Border.BackgroundProperty, index == HomePage ? "SettingsHomePaper" : "SettingsPaper");
            header.Background = index == AppearancePage ? (Brush)shell.Resources["SettingsPaper"] : Brushes.Transparent;
            if (index == HomePage) {
                shortcutRows.Children.Clear();
                AddSettingShortcut(shell, shortcutRows, "划词翻译", "\uE8C1", 0, edit);
                AddSettingShortcut(shell, shortcutRows, "截图翻译", null, ScreenshotAction + 1, edit);
                AddSettingShortcut(shell, shortcutRows, "写作预览", "\uE70F", PreviewAction + 1, edit);
                AddSettingShortcut(shell, shortcutRows, "采纳当前句", "\uE73A", ReplaceAction + 1, edit);
            }
        };
        for (int i = 0; i < nav.Length; i++) {
            int index = i;
            nav[i].Checked += (s,e) => {
                if (pages.SelectedIndex != index) pages.SelectedIndex = index;
                else if (index == EnginePage) {
                    componentView(false);
                    heading.Text = (string)((TabItem)pages.Items[index]).Header;
                }
            };
        }
        componentsNav.Click += (s,e) => manage("InstallBasic");
        pages.SelectionChanged += (s,e) => { if (e.Source == pages) sync(); };
        ((Button)shell.FindName("TranslationRow")).Click += (s,e) => nav[EnginePage].IsChecked = true;
        ((Button)shell.FindName("RecognitionRow")).Click += (s,e) => manage("InstallBasic");
        ((Button)shell.FindName("ProofreadingRow")).Click += (s,e) => manage("InstallModel");
        ((Button)shell.FindName("WritingModel")).Click += (s,e) => manage("InstallModel");
        ((Button)shell.FindName("WritingKeys")).Click += (s,e) => edit(PreviewAction + 1);
        ((Button)shell.FindName("AcceptKeys")).Click += (s,e) => edit(ReplaceAction + 1);
        new GlossaryPanel(this, shell);
        int start = showEngine ? EnginePage : HomePage;
        if (pages.SelectedIndex != start) pages.SelectedIndex = start;
        else sync();

        var icon = (Image)shell.FindName("BrandIcon");
        var allNav = new System.Collections.Generic.List<RadioButton>(nav) { componentsNav };
        shell.SizeChanged += (s,e) => {
            bool compact = shell.ActualWidth < 670;
            bool low = shell.ActualHeight < 575;
            side.Width = new GridLength(compact ? 79 : 220);
            brand.Margin = new Thickness(compact ? 0 : 22,0,0,6);
            brand.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Stretch;
            brand.Height = low ? 68 : 116;
            icon.Width = icon.Height = compact ? 38 : 49;
            brandName.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            heading.Margin = low ? new Thickness(26,0,26,10) : new Thickness(26,7,26,22);
            foreach (var item in allNav) {
                item.HorizontalContentAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Left;
                item.Height = low ? 40 : 49;
                item.Margin = low ? new Thickness(8,2,8,2) : new Thickness(10,4,10,4);
            }
        };
    }

    void AddSettingShortcut(Border shell, StackPanel rows, string label, string glyph, int action, Action<int> edit) {
        uint flags = action == 0 ? mods : actionMods[action-1];
        uint key = action == 0 ? vk : actionKeys[action-1];
        bool active = action == 0 ? (IsSide(key) ? mouseHook != IntPtr.Zero : keyboardRegistered) : actionRegistered[action-1];
        var row = new DockPanel();
        if (glyph == null) {
            var frame = new System.Windows.Shapes.Rectangle {
                Width=21, Height=21, RadiusX=2, RadiusY=2, Margin=new Thickness(3,0,18,0),
                StrokeThickness=1.7, StrokeDashArray=new DoubleCollection {3,2}
            };
            frame.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "SettingsBlue");
            row.Children.Add(frame);
        } else row.Children.Add(new TextBlock { Style=(Style)shell.Resources["RowIcon"], Text=glyph });
        var description = new StackPanel { Width=150, VerticalAlignment=VerticalAlignment.Center };
        description.Children.Add(new TextBlock {Text=label});
        row.Children.Add(description);
        var keys = new WrapPanel { VerticalAlignment=VerticalAlignment.Center };
        string shortcut = "";
        foreach (string name in new[] { (flags&2)!=0 ? "Ctrl" : null, (flags&1)!=0 ? "Alt" : null,
                (flags&4)!=0 ? "Shift" : null, IsSide(key) ? "鼠标侧键 " + (key - 4) : KeyName(key) }) {
            if (name == null) continue;
            if (shortcut != "") {
                keys.Children.Add(new TextBlock { Text="+", Width=24, TextAlignment=TextAlignment.Center,
                    FontSize=15, VerticalAlignment=VerticalAlignment.Center });
                shortcut += " + ";
            }
            var cap = new Border { MinWidth=35, Margin=new Thickness(0,2,0,2), Padding=new Thickness(12,3,12,4),
                BorderThickness=new Thickness(1,1,1,1.5), CornerRadius=new CornerRadius(6),
                Child=new TextBlock {Text=name, FontSize=16, TextAlignment=TextAlignment.Center} };
            cap.SetResourceReference(Border.BackgroundProperty, "SettingsKey");
            cap.SetResourceReference(Border.BorderBrushProperty, "SettingsKeyBorder");
            keys.Children.Add(cap);
            shortcut += name;
        }
        if (!active) {
            var warning = new TextBlock { Text="未启用", FontSize=13 };
            warning.SetResourceReference(TextBlock.ForegroundProperty, "SettingsMuted");
            description.Children.Add(warning);
            shortcut += "，未启用";
        }
        row.Children.Add(keys);
        var button = new Button { Style=(Style)shell.Resources["SettingRow"], Content=row, MinHeight=56,
            ToolTip="修改" + label + "快捷键" };
        AutomationProperties.SetName(button, label + "，" + shortcut + "，点击修改");
        button.Click += (s,e) => edit(action);
        rows.Children.Add(button);
        var line = new Border { Height=1 };
        line.SetResourceReference(Border.BackgroundProperty, "SettingsLine");
        rows.Children.Add(line);
    }
}
