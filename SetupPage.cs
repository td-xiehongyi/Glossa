using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using State = LocalTranslator.Availability;

partial class App {
    string WelcomePath { get { return Path.Combine(Path.GetDirectoryName(config), "welcome-v1.txt"); } }
    bool NeedsWelcome { get { return !File.Exists(EnginePath) && !File.Exists(WelcomePath); } }

    void SelectEngine(bool basic) {
        ComponentSetup.Save(EnginePath, basic ? "argos" : "ollama");
        if (useArgos && !basic) ReloadArgos();
        useArgos = basic;
    }
    void ReloadArgos() {
        argos.Dispose();
        argos = new ArgosTranslator(components.TranslationRoot);
    }

    sealed class EnginePanel {
        readonly App app;
        readonly Window window;
        readonly Button install, model, cancel, skip, save, test;
        readonly RadioButton basicChoice, modelChoice;
        readonly TextBlock intro, packInfo, modelInfo, status, result;
        readonly ProgressBar progress;
        readonly TabItem home;
        readonly ContentControl translation, recognition, proofreading;
        readonly Button translationRow;
        readonly Style primary, secondary;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        CancellationTokenSource running;
        State? state;
        bool welcome, closed, closeAfterCancel, detecting, repair;
        int detection;

        internal EnginePanel(App app, Window window, Border shell, bool welcome) {
            this.app = app;
            this.window = window;
            this.welcome = welcome;
            var styles = ((DockPanel)shell.FindName("EngineFrame")).Resources;
            primary = (Style)styles["InstallButton"];
            secondary = (Style)styles["SetupButton"];
            install = (Button)shell.FindName("InstallBasic");
            model = (Button)shell.FindName("InstallModel");
            cancel = (Button)shell.FindName("CancelSetup");
            skip = (Button)shell.FindName("SkipSetup");
            save = (Button)shell.FindName("SaveEngine");
            test = (Button)shell.FindName("TryEngine");
            basicChoice = (RadioButton)shell.FindName("ArgosChoice");
            modelChoice = (RadioButton)shell.FindName("OllamaChoice");
            intro = (TextBlock)shell.FindName("SetupIntro");
            packInfo = (TextBlock)shell.FindName("PackStatus");
            modelInfo = (TextBlock)shell.FindName("ModelStatus");
            status = (TextBlock)shell.FindName("EngineStatus");
            result = (TextBlock)shell.FindName("TestResult");
            progress = (ProgressBar)shell.FindName("SetupProgress");
            home = (TabItem)shell.FindName("HomeTab");
            translation = (ContentControl)shell.FindName("TranslationState");
            recognition = (ContentControl)shell.FindName("RecognitionState");
            proofreading = (ContentControl)shell.FindName("ProofreadingState");
            translationRow = (Button)shell.FindName("TranslationRow");

            if (welcome) {
                intro.Text = "欢迎使用译澈。安装基础组件后，就能在本机离线划词和截图翻译。";
                status.Text = "也可以稍后双击托盘图标，在「组件管理」中继续。";
            }
            basicChoice.IsChecked = welcome || app.useArgos;
            modelChoice.IsChecked = basicChoice.IsChecked != true;
            RefreshBasic();
            Controls();
            basicChoice.Checked += ChoiceChanged;
            modelChoice.Checked += ChoiceChanged;
            install.Click += (s,e) => Run(InstallBasic, install);
            model.Click += (s,e) => Run(PrepareModel, model);
            test.Click += (s,e) => Run(TryEngine, test);
            cancel.Click += (s,e) => Cancel();
            save.Click += (s,e) => Save();
            skip.Click += (s,e) => {
                try { ComponentSetup.Save(app.WelcomePath, "skipped"); window.Close(); }
                catch (Exception ex) { status.Text = "无法记住选择。" + ex.Message; }
            };
            window.Closing += (s,e) => {
                if (running != null && !app.Dispatcher.HasShutdownStarted) {
                    e.Cancel = true; closeAfterCancel = true; Cancel();
                }
            };
            window.Closed += (s,e) => {
                closed = true;
                lifetime.Cancel();
                lifetime.Dispose();
            };
            // Both views use the same read-only loopback probe. It never starts a service or downloads a model.
            var pages = (TabControl)shell.FindName("Pages");
            var engine = (TabItem)shell.FindName("EngineTab");
            window.Loaded += (s,e) => { if (engine.IsSelected || home.IsSelected) Detect(); };
            pages.SelectionChanged += (s,e) => {
                if (!window.IsLoaded || e.Source != pages || (!engine.IsSelected && !home.IsSelected)) return;
                if (engine.IsSelected && app.components.BasicReady) ShowShortcuts();
                if (running == null && !detecting) Detect();
                else if (home.IsSelected) RefreshHome();
            };
        }

        void RefreshHome() {
            // Show the active engine, not an unsaved radio-button selection.
            bool complete = app.components.BasicReady;
            string modelState = detecting ? "检测中…" : !state.HasValue ? "检测失败" :
                state == State.Ready ? "已就绪" : state == State.Stopped ? "待启动" :
                state == State.MissingModel ? "缺少模型" : "待安装";
            bool both = ArgosAvailable && app.argos.Installed("en_zh") && app.argos.Installed("zh_en");
            translationRow.ToolTip = app.useArgos ? "当前翻译引擎为 Argos" : "当前翻译引擎为 Ollama";
            translation.Content = !app.useArgos ? modelState : repair ? "需修复" :
                both ? "已就绪" : ArgosAvailable ? "仅单向可用" : "待安装";
            recognition.Content = repair ? "需修复" : complete ? "已就绪" : ArgosAvailable ? "待补齐" : "待安装";
            proofreading.Content = modelState;
        }

        void ChoiceChanged(object sender, RoutedEventArgs e) {
            result.Text = "用所选引擎试译这句话。";
            status.Text = "";
            Controls();
        }
        bool ArgosAvailable {
            get { return app.argos.RuntimeInstalled && (app.argos.Installed("en_zh") || app.argos.Installed("zh_en")); }
        }
        void Controls() {
            bool busy = running != null;
            bool basic = basicChoice.IsChecked == true;
            bool usable = basic ? ArgosAvailable : state == State.Ready;
            basicChoice.IsEnabled = modelChoice.IsEnabled = install.IsEnabled = !busy;
            model.IsEnabled = !busy && !detecting;
            save.IsEnabled = !busy && usable;
            test.IsEnabled = !busy && usable && (!basic || app.argos.Installed("en_zh"));
            save.Content = welcome ? "开始使用" : "保存";
            save.Visibility = busy ? Visibility.Collapsed : Visibility.Visible;
            skip.Visibility = welcome && !busy && app.NeedsWelcome ? Visibility.Visible : Visibility.Collapsed;
            save.Style = usable ? primary : secondary;
            progress.Visibility = cancel.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
            cancel.IsEnabled = busy;
            if (home.IsSelected) RefreshHome();
        }
        static string Shortcut(uint modifiers, uint key) {
            return ((modifiers & 2) != 0 ? "Ctrl + " : "") + ((modifiers & 1) != 0 ? "Alt + " : "") +
                ((modifiers & 4) != 0 ? "Shift + " : "") + KeyName(key);
        }
        void ShowShortcuts() {
            bool enabled = IsSide(app.vk) ? app.mouseHook != IntPtr.Zero : app.keyboardRegistered;
            intro.Text = (enabled ? "关闭设置后，选中文字按 " + Shortcut(app.mods, app.vk) + " 翻译。" :
                "请在「快捷键」中设置可用的划词按键。") +
                (app.actionRegistered[ScreenshotAction] ?
                    "按 " + Shortcut(app.actionMods[ScreenshotAction], app.actionKeys[ScreenshotAction]) + " 框选截图，按 Esc 取消。" :
                    "请在「快捷键」中设置可用的截图按键。");
        }
        void RefreshBasic() {
            var ready = app.components.BasicReady;
            install.Style = ready ? secondary : primary;
            if (ready) {
                packInfo.Text = "已就绪  ·  可离线划词和截图翻译（简体中文、英文）";
                ShowShortcuts();
                install.Content = "检查组件";
                return;
            }
            var size = app.components.EstimatedDownload;
            var legacy = ArgosAvailable ? "已检测到旧版语言包，可继续翻译。\n" : "";
            packInfo.Text = legacy + "完整下载约 " + ComponentSetup.Size(app.components.FullDownload) + "，预留 650 MB。" +
                (size == 0 ? "检测到缓存，安装前会校验。" :
                size < app.components.FullDownload ? "复用缓存后预计下载 " + ComponentSetup.Size(size) + "。" : "");
            install.Content = ArgosAvailable ? "补齐组件" : "一键安装";
        }
        async void Detect() {
            int id = ++detection;
            detecting = true;
            if (home.IsSelected) RefreshHome();
            model.Content = "检测中…"; model.IsEnabled = false;
            try {
                var detected = await app.translator.Detect(lifetime.Token);
                if (closed || id != detection) return;
                ShowModel(detected);
            } catch (Exception ex) {
                if (closed || id != detection) return;
                state = null;
                modelInfo.Text = ex.Message; model.Content = "重新检测";
            }
            detecting = false;
            Controls();
        }
        void ShowModel(State value) {
            state = value;
            switch (value) {
                case State.Ready:
                    modelInfo.Text = "已就绪  ·  检测到本机 qwen2.5:7b，无需重复下载。";
                    model.Content = "重新检测"; break;
                case State.Stopped:
                    modelInfo.Text = "已检测到 Ollama，启动后可检查模型。";
                    model.Content = "启动并检查"; break;
                case State.MissingModel:
                    modelInfo.Text = "已检测到 Ollama。模型约 4.68 GB，请预留 6 GB。";
                    model.Content = "安装模型"; break;
                default:
                    modelInfo.Text = "尚未安装。运行环境和模型共约 6.45 GB，请预留 13 GB。";
                    model.Content = "安装增强组件"; break;
            }
        }

        void Cancel() {
            if (running == null) return;
            cancel.IsEnabled = false; status.Text = "正在取消…";
            running.Cancel();
        }
        async void Run(Func<CancellationToken, Task> action, Button button) {
            if (running != null || closed) return;
            running = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            var token = running.Token;
            progress.IsIndeterminate = true;
            status.Text = "正在准备…";
            Controls();
            try { await action(token); }
            catch (Exception ex) {
                status.Text = token.IsCancellationRequested ? "操作已取消，已校验的下载可在重试时复用。" : ex.Message;
                if (button == install) {
                    RefreshBasic();
                    if (repair) {
                        packInfo.Text = "组件自检未通过。修复时会重新下载并校验基础组件。";
                        button.Content = "修复组件";
                    } else if (!app.components.BasicReady) button.Content = "重试安装";
                }
                if (button == model) button.Content = "重试";
            } finally {
                running.Dispose(); running = null;
                progress.IsIndeterminate = false; progress.Value = 0;
                if (!closed) {
                    Controls();
                    if (closeAfterCancel) window.Close();
                }
            }
        }

        Action<string,int> Reporter(CancellationToken token) {
            return (message,percent) => window.Dispatcher.BeginInvoke(new Action(() => {
                if (closed || token.IsCancellationRequested || running == null || token != running.Token) return;
                status.Text = message;
                progress.IsIndeterminate = percent < 0;
                if (percent >= 0) progress.Value = percent;
            }));
        }

        void Save() {
            try {
                bool basic = basicChoice.IsChecked == true;
                if (basic ? !ArgosAvailable : state != State.Ready) {
                    status.Text = "请先准备所选引擎。";
                    return;
                }
                app.SelectEngine(basic);
                status.Text = basic ? "已保存，使用 Argos 离线语言包。" : "已保存，使用 Ollama 本地模型。";
                if (welcome) window.Close();
            } catch (Exception ex) { status.Text = "保存失败。" + ex.Message; }
        }

        async Task InstallBasic(CancellationToken token) {
            if (app.components.BasicReady && !repair) {
                status.Text = "正在检查中英双向翻译和文字识别…";
                try {
                    await Task.Run(() => ComponentSetup.Probe(app.components.TranslationRoot, token));
                    status.Text = "基础组件自检通过，无需重新下载。";
                } catch (Exception) {
                    repair = !token.IsCancellationRequested;
                    throw;
                }
                return;
            }
            if (repair && MessageBox.Show(window,
                "将重新准备并检查基础组件，最多下载 206 MB，需预留 650 MB。是否继续？",
                "重新安装基础组件", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) { status.Text = ""; return; }
            if (!File.Exists(app.EnginePath)) basicChoice.IsChecked = true;
            var report = Reporter(token);
            await Task.Run(() => app.components.InstallBasic(report, token));
            repair = false;
            app.ReloadArgos();
            RefreshBasic();
            bool activate = !File.Exists(app.EnginePath) || app.useArgos;
            if (activate) {
                basicChoice.IsChecked = true;
                app.SelectEngine(true);
            }
            status.Text = activate ? "中英双向试译、文字识别自检通过，基础翻译已启用。" :
                "基础组件已就绪。保留原引擎，选中基础翻译并保存即可切换。";
        }

        async Task PrepareModel(CancellationToken token) {
            var report = Reporter(token);
            var previous = state;
            var detected = await app.translator.Detect(token);
            ShowModel(detected);
            if (detected == State.Ready || !previous.HasValue || previous == State.Ready) {
                status.Text = "已刷新模型状态。";
                return;
            }
            if (detected == State.Stopped) {
                await app.translator.StartService(s => status.Text = s, token);
                ShowModel(await app.translator.Detect(token));
                status.Text = state == State.Ready ? "已找到本地模型。" : "已启动服务，请确认是否安装模型。";
                return;
            }
            bool needsRuntime = detected == State.MissingRuntime;
            string prompt = needsRuntime ?
                "将下载 Ollama 独立运行环境（约 1.77 GB）和缺少的 qwen2.5:7b 模型（约 4.68 GB）。请预留 13 GB。" :
                "将通过本机 Ollama 下载 qwen2.5:7b 模型（约 4.68 GB）。请预留 6 GB。";
            if (MessageBox.Show(window, prompt + "\n\n仅需要基础翻译时可以跳过。现在安装吗？",
                "安装可选的本地模型", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) {
                status.Text = "已跳过，未下载增强组件。"; return;
            }
            token.ThrowIfCancellationRequested();
            var models = LocalTranslator.ModelsPath;
            bool sameDrive = String.Equals(Path.GetPathRoot(app.components.Home), Path.GetPathRoot(models), StringComparison.OrdinalIgnoreCase);
            if (needsRuntime) {
                ComponentSetup.CheckSpace(app.components.Home, sameDrive ? 13000000000L : 7000000000L);
                ComponentSetup.CheckSpace(models, 6000000000L);
                await Task.Run(() => app.components.InstallOllama(report, token));
                await app.translator.StartService(s => status.Text = s, token);
                ShowModel(await app.translator.Detect(token));
            }
            if (state == State.MissingModel) {
                ComponentSetup.CheckSpace(models, 6000000000L);
                status.Text = "正在获取模型信息…";
                await Task.Run(() => app.translator.PullModel(report, token));
                ShowModel(await app.translator.Detect(token));
            }
            if (state != State.Ready) throw new IOException("未检测到完整的 qwen2.5:7b 模型，请重试。");
            status.Text = "模型已就绪，可直接使用英文纠错。切换翻译引擎需另行保存。";
        }

        async Task TryEngine(CancellationToken token) {
            const string sample = "The library will open tomorrow morning.";
            status.Text = "正在试译…";
            result.Text = "";
            var text = basicChoice.IsChecked == true ?
                await app.argos.Translate(sample, "中文", token) :
                await app.translator.Translate(sample, "中文", s => status.Text = s, token);
            token.ThrowIfCancellationRequested();
            result.Text = text;
            status.Text = "试译完成。";
        }
    }
}
