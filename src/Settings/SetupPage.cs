using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using State = LocalTranslator.Availability;

partial class App {
    sealed class EnginePanel {
        readonly App app;
        readonly Window window;
        readonly Button install, model, cancel, skip, save, test, translationRow, cleanStorage;
        readonly RadioButton basicChoice, modelChoice;
        readonly TextBlock intro, packInfo, modelInfo, status, result, storageInfo;
        readonly ProgressBar progress;
        readonly TabItem home;
        readonly ContentControl translation, recognition, proofreading;
        readonly Style primary, secondary;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        CancellationTokenSource running;
        State? state;
        readonly bool welcome;
        bool closed, closeAfterCancel, detecting, repair;
        long reclaimableBytes;

        internal EnginePanel(App app, Window window, Border shell, bool welcome) {
            this.app = app;
            this.window = window;
            this.welcome = welcome;
            primary = (Style)shell.Resources["PageAction"];
            secondary = (Style)shell.Resources["PageSecondary"];
            install = shell.OnClick("InstallBasic", () => Run(InstallBasic, install));
            model = shell.OnClick("InstallModel", () => Run(PrepareModel, model));
            test = shell.OnClick("TryEngine", () => Run(TryEngine, test));
            cleanStorage = shell.OnClick("CleanStorage", () => Run(CleanStorage, cleanStorage));
            shell.OnClick("OpenDataFolder", OpenDataFolder);
            cancel = shell.OnClick("CancelSetup", Cancel);
            save = shell.OnClick("SaveEngine", Save);
            skip = shell.OnClick("SkipSetup", () => {
                try { AtomicFile.Save(app.WelcomePath, "skipped"); window.Close(); }
                catch (Exception ex) { status.Text = "无法记住选择。" + ex.Message; }
            });
            basicChoice = shell.Find<RadioButton>("ArgosChoice");
            modelChoice = shell.Find<RadioButton>("OllamaChoice");
            intro = shell.Find<TextBlock>("SetupIntro");
            packInfo = shell.Find<TextBlock>("PackStatus");
            modelInfo = shell.Find<TextBlock>("ModelStatus");
            status = shell.Find<TextBlock>("EngineStatus");
            result = shell.Find<TextBlock>("TestResult");
            storageInfo = shell.Find<TextBlock>("StorageStatus");
            progress = shell.Find<ProgressBar>("SetupProgress");
            home = shell.Find<TabItem>("HomeTab");
            translation = shell.Find<ContentControl>("TranslationState");
            recognition = shell.Find<ContentControl>("RecognitionState");
            proofreading = shell.Find<ContentControl>("ProofreadingState");
            translationRow = shell.Find<Button>("TranslationRow");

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
            window.Closing += (s,e) => {
                if (running != null && !app.Dispatcher.HasShutdownStarted) {
                    e.Cancel = true; closeAfterCancel = true; Cancel();
                }
            };
            window.Closed += (s,e) => { closed = true; lifetime.Cancel(); lifetime.Dispose(); };
            // Both views use the same read-only loopback probe. It never starts a service or downloads a model.
            var pages = shell.Find<TabControl>("Pages");
            var engine = shell.Find<TabItem>("EngineTab");
            window.Loaded += (s,e) => {
                if (engine.IsSelected || home.IsSelected) Detect();
                if (engine.IsSelected) RefreshStorage();
            };
            pages.SelectionChanged += (s,e) => {
                if (!window.IsLoaded || e.Source != pages || (!engine.IsSelected && !home.IsSelected)) return;
                if (engine.IsSelected) {
                    if (app.components.BasicReady) ShowShortcuts();
                    RefreshStorage();
                }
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
            bool english = app.argos.Available("en_zh"), chinese = app.argos.Available("zh_en");
            translationRow.ToolTip = app.useArgos ? "当前翻译引擎为 Argos" : "当前翻译引擎为 Ollama";
            translation.Content = !app.useArgos ? modelState : repair ? "需修复" :
                english && chinese ? "已就绪" : english || chinese ? "仅单向可用" : "待安装";
            recognition.Content = repair ? "需修复" : complete ? "已就绪" : english || chinese ? "待补齐" : "待安装";
            proofreading.Content = modelState;
        }

        void ChoiceChanged(object sender, RoutedEventArgs e) {
            result.Text = "用所选引擎试译这句话。";
            status.Text = "";
            Controls();
        }
        bool ArgosAvailable { get { return app.argos.Available("en_zh") || app.argos.Available("zh_en"); } }
        bool CanUse(bool basic) { return basic ? ArgosAvailable : state == State.Ready; }
        void Controls() {
            bool busy = running != null, basic = basicChoice.IsChecked == true;
            bool usable = CanUse(basic);
            basicChoice.IsEnabled = modelChoice.IsEnabled = install.IsEnabled = !busy;
            model.IsEnabled = !busy && !detecting;
            cleanStorage.IsEnabled = !busy && reclaimableBytes > 0;
            save.IsEnabled = !busy && usable;
            test.IsEnabled = !busy && usable && (!basic || app.argos.Available("en_zh"));
            save.Content = welcome ? "开始使用" : "保存";
            save.Visibility = View.Visible(!busy);
            skip.Visibility = View.Visible(welcome && !busy && app.NeedsWelcome);
            save.Style = usable ? primary : secondary;
            progress.Visibility = cancel.Visibility = View.Visible(busy);
            cancel.IsEnabled = busy;
            if (home.IsSelected) RefreshHome();
        }
        void ShowShortcuts() {
            intro.Text = (app.ShortcutEnabled(SelectionAction) ? "关闭设置后，选中文字按 " + String.Join(" + ",app.ShortcutKeys(SelectionAction)) + " 翻译。" :
                "请在「快捷键」中设置可用的划词按键。") +
                (app.ShortcutEnabled(ScreenshotAction) ?
                    "按 " + String.Join(" + ",app.ShortcutKeys(ScreenshotAction)) + " 框选截图，按 Esc 取消。" :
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
            bool available = ArgosAvailable;
            var legacy = available ? "已检测到旧版语言包，可继续翻译。\n" : "";
            packInfo.Text = legacy + "完整下载约 " + ComponentSetup.Size(app.components.FullDownload) + "，预留 650 MB。" +
                (size == 0 ? "检测到缓存，安装前会校验。" :
                size < app.components.FullDownload ? "复用缓存后预计下载 " + ComponentSetup.Size(size) + "。" : "");
            install.Content = available ? "补齐组件" : "一键安装";
        }
        async void Detect() {
            if (closed || detecting) return;
            detecting = true;
            if (home.IsSelected) RefreshHome();
            model.Content = "检测中…"; model.IsEnabled = false;
            try {
                var detected = await app.translator.Detect(lifetime.Token);
                if (closed) return;
                ShowModel(detected);
            } catch (Exception ex) {
                if (closed) return;
                state = null;
                modelInfo.Text = ex.Message; model.Content = "重新检测";
            }
            detecting = false;
            Controls();
        }
        void ShowModel(State value) {
            state = value;
            modelInfo.Text = value == State.Ready ? "已就绪  ·  检测到本机 qwen2.5:7b，无需重复下载。" :
                value == State.Stopped ? "已检测到 Ollama，启动后可检查模型。" :
                value == State.MissingModel ? "已检测到 Ollama。模型约 4.68 GB，请预留 6 GB。" :
                "尚未安装。运行环境和模型共约 6.45 GB，请预留 13 GB。";
            model.Content = value == State.Ready ? "重新检测" : value == State.Stopped ? "启动并检查" :
                value == State.MissingModel ? "安装模型" : "安装增强组件";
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
                if (!CanUse(basic)) { status.Text = "请先准备所选引擎。"; return; }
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
            RefreshStorage();
        }

        void OpenDataFolder() {
            try {
                Directory.CreateDirectory(app.components.Home);
                Process.Start("explorer.exe", app.components.Home);
            } catch (Exception ex) { status.Text = "无法打开组件目录。" + ex.Message; }
        }

        async void RefreshStorage() {
            if (closed || app.components == null) return;
            try {
                var info = await Task.Run(() => app.components.InspectStorage());
                if (closed) return;
                reclaimableBytes = info.ReclaimableBytes;
                storageInfo.Text = "当前组件占用 " + ComponentSetup.Size(info.ActiveBytes) +
                    (reclaimableBytes > 0 ? "  ·  可清理旧版/缓存 " + ComponentSetup.Size(reclaimableBytes) : "  ·  无冗余旧版或缓存");
                Controls();
            } catch (Exception) {
                if (!closed) storageInfo.Text = "无法统计组件空间。";
            }
        }

        async Task CleanStorage(CancellationToken token) {
            var info = await Task.Run(() => app.components.InspectStorage(), token);
            if (info.ReclaimableBytes <= 0) {
                status.Text = "没有可清理的旧版组件或下载缓存。";
                RefreshStorage();
                return;
            }
            if (MessageBox.Show(window,
                "将清理不再使用的旧版组件与下载缓存（约 " + ComponentSetup.Size(info.ReclaimableBytes) + "），当前启用的翻译和截图组件不受影响。是否继续？",
                "清理旧版与缓存", MessageBoxButton.OKCancel, MessageBoxImage.Question,
                MessageBoxResult.Cancel) != MessageBoxResult.OK) { status.Text = ""; return; }
            status.Text = "正在清理旧版组件与下载缓存…";
            long freed = await Task.Run(() => app.components.CleanReclaimable(), token);
            RefreshBasic();
            RefreshStorage();
            status.Text = freed > 0 ? "已释放约 " + ComponentSetup.Size(freed) + " 空间。" : "清理完成。";
        }

        async Task PrepareModel(CancellationToken token) {
            var previous = state;
            var detected = await app.translator.Detect(token);
            ShowModel(detected);
            if (detected == State.Ready || !previous.HasValue || previous == State.Ready) {
                status.Text = "已刷新模型状态。"; return;
            }
            if (detected == State.Stopped) {
                ShowModel(await app.translator.StartAndDetect(s => status.Text = s, token));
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
            var report = Reporter(token);
            var models = LocalTranslator.ModelsPath;
            bool sameDrive = String.Equals(Path.GetPathRoot(app.components.Home), Path.GetPathRoot(models), StringComparison.OrdinalIgnoreCase);
            if (needsRuntime) {
                ComponentSetup.CheckSpace(app.components.Home, sameDrive ? 13000000000L : 7000000000L);
                ComponentSetup.CheckSpace(models, 6000000000L);
                await Task.Run(() => app.components.InstallOllama(report, token));
                ShowModel(await app.translator.StartAndDetect(s => status.Text = s, token));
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
