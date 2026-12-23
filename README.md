# 译澈 Glossa

译澈是 Windows 上的中英翻译工具。能选中的文字，划词后按鼠标后退侧键。图片、扫描件或暂停的视频画面，在开发版按 `Ctrl + Shift + J` 框选。译文显示在选区旁，按 `Esc` 收起。

## 术语与语境翻译 · 本地体验版

在项目根目录运行 `.\build.ps1`，再打开新生成的 `Glossa.exe`。仓库中的 `译澈-术语版.exe` 保留原有版本。各版本共用单实例，切换时先从托盘退出当前程序。[查看术语版界面](docs/terms-wpf.png)（用固定示例渲染的 WPF 控件，左侧展示同一浮窗的三个状态）。

- 在「设置 → 个人术语」新增、修改或删除中英词条。词表保存在 `%LOCALAPPDATA%\划词翻译\glossary.json`，优先于内置的 57 条计算机与 AI 映射。英文按完整单词或词组匹配，忽略大小写。多条英文共用一个中文译法时，不强行指定反向译法。
- 划词和截图都可直接命中术语。整句可展开「术语参考」。基础引擎会检查每个术语占位符，校验失败就按原句重新翻译。增强模型只接收匹配的术语提示，最终措辞可能有差异。写作和英文纠错保持原有行为。
- 划词默认只用选区。支持 Windows UI 自动化取词的单段选区可点「结合上下文」，在原控件中核对选区后读取同段前后各至多 160 个 UTF-16 单元。比如 `token` 在语言模型中可译成「词元」，在接口鉴权中可译成「令牌」。点「仅看选区」立即恢复原译文。截图只处理框内文字，剪贴板回退取词不提供上下文。
- 语境优先使用本地规则。需要进一步分析时，只调用已运行的本机 Ollama 与 `qwen2.5:7b`。不会自动下载或更换默认引擎。无法确认原选区、缺少模型或处理失败时保留原译文。周边文字不写入个人词表。

在 Windows PowerShell 5.1 的 STA 会话中，从项目根目录运行以下检查。显式传入刚构建的程序，避免测试脚本默认加载旧版。桌面检查打开一个临时输入窗口，最后一项需已装好的基础包及运行中的本地模型。

```powershell
.\tests\Verify-Glossary.ps1 -Exe .\Glossa.exe
.\tests\Verify-GlossaryUi.ps1 -Exe .\Glossa.exe
.\tests\Verify-ContextSelection.ps1 -Exe .\Glossa.exe -Desktop
.\tests\Verify-TermTranslation.ps1 -Exe .\Glossa.exe -Argos -Ollama
```

## 冰蓝界面 · 已验收版本

仓库内 `译澈-冰蓝版.exe` 对应提交 `4ee7d7c`。若译澈已经在运行，请先从托盘退出，再打开新程序。两个版本共用本机设置。下面的截图预览包和正式版保留旧界面。

- 双击托盘图标打开「常规」，查看翻译、截图识别和英文纠错的实际状态。点快捷键行直接修改对应按键。首次使用仍从引擎安装引导开始。
- 在「翻译」选择引擎、试译并保存，在「组件管理」检查和补齐本地组件。「外观」可预览玻璃效果。
- 划词或截图后，点标题栏的方向切换译文。截图卡上可单独复制原文和译文。点「…」展开重新翻译和重新框选。
- 图钉让翻译卡在点击别处时保留。写作卡的图钉只固定当前编辑框内的显示位置。可单独复制建议，采纳当前句仍需手动按键。切换输入框时写作预览会关闭。

[查看冰蓝界面预览](docs/ice-blue-wpf.png) · [界面验证记录](design-qa.md)

预览图由 `tests\Verify-GlossaUi.ps1` 使用固定示例渲染，实际使用时只显示当前任务的卡片。可在 Windows PowerShell 5.1 下运行 `.\tests\Verify-GlossaUi.ps1 -Exe .\译澈-冰蓝版.exe` 核对页面跳转和卡片状态。

## 当前开发版 · 首次使用

截图翻译预览版支持 Windows x64，提供[单文件程序](release/screenshot-preview/译澈.exe)、[便携 ZIP](release/screenshot-preview/Glossa-Screenshot-Preview.zip) 和 [MSI 安装包](release/screenshot-preview/Glossa-Screenshot-Preview.msi)。这些截图版安装文件未包含英文输入纠错。英文纠错请使用最新源码构建版。下方 GitHub v1.1.0 下载仍是旧版，暂未包含一键安装和截图翻译。

1. 打开「译澈 Glossa」或解压后双击 `译澈.exe`。首次启动会打开「翻译引擎」。选「暂时跳过」后，可双击托盘图标回到设置。
2. 点击「一键安装」。完整下载约 206 MB，请预留 650 MB。译澈会准备独立运行环境、Argos 中英双向语言包和中英文文字识别组件。无需自己安装 Python、Ollama 或运行命令。
3. 双向试译和文字识别自检通过后，新用户会自动启用基础翻译。点击「试译」查看示例，或点「开始使用」。安装完成后可断网划词和截图翻译。
4. 选中文字，按鼠标后退侧键查看翻译，按 `Esc` 收起。没有侧键时，可在「翻译快捷键」设置 `Ctrl + Shift + F8` 等组合。

![开发版首次启动时的翻译引擎设置，示例电脑已安装 Ollama 模型](docs/first-run.png)

**已有用户**会保留原引擎选择。不需要重新配置快捷键。旧版 Argos 仍可使用，点「补齐组件」时会校验并复用原有语言包。已安装后点「检查组件」可离线自检，失败后再点「修复组件」。

**安装未完成**时可取消或重试。重试会复用已经完整下载且校验通过的文件。新组件通过自检后才启用。翻译失败时，也可以从卡片点「引擎设置」。

### 截图翻译

1. 打开网页图片、软件界面或暂停视频。按 `Ctrl + Shift + J` 后，拖动十字光标框住要翻译的文字。按 `Esc`、右键或再次按截图快捷键可以取消。
2. 松开左键，译澈在选框旁显示译文。展开「识别原文」可核对文字。可分别点「复制原文」或「复制译文」。点「重新翻译」会复用已识别的文字。方向不对时点「译成英文」或「译成中文」。
3. 按 `Esc` 或点击卡片外收起。要翻译下一处，再按一次快捷键。按键可以在「设置 → 翻译快捷键 → 截图翻译 · 框选区域」修改。

<img src="docs/screenshot-translation.png" alt="截图翻译卡片展开识别原文，提供切换方向、复制译文、复制原文和重新翻译" width="374">

只在松开鼠标时截取框内像素，画面不会冻结。截图在内存中交给本机文字识别组件处理，只有识别结果会送到当前选择的本地翻译引擎。译澈不保存或上传截图，不自动写入剪贴板，也不持续监视屏幕。

首版面向简体中文和英文。一次最多 4,000 个识别字符、16,777,216 个像素，单边不超过 16,384 像素。多栏页面建议逐栏框选。文字模糊、背景复杂或画面受截屏限制时可能无法正确识别。

### 可选的本地模型

打开「翻译引擎」会检测本机 `127.0.0.1:11434`。服务未运行时可点「启动并检查」。已有 `qwen2.5:7b` 时可直接选中并试译，点击「保存」切换。缺少模型时，应用会显示预计下载量和所需空间，确认后才下载，可跳过或重试。

| 检测结果 | 预计下载 | 建议预留空间 |
| --- | ---: | ---: |
| 有 Ollama，缺少模型 | 4.68 GB | 6 GB |
| 同时缺少运行环境和模型 | 6.45 GB | 13 GB |

基础组件与独立运行环境位于 `%LOCALAPPDATA%\Glossa`。旧版 `argos` 子目录仍保留。模型文件由 Ollama 管理，支持 `OLLAMA_MODELS`。应用使用[嵌入式 Python](https://docs.python.org/3/using/windows.html#the-embeddable-package)、[Tesseract](https://www.nuget.org/packages/Tesseract/5.2.0)、[识别语言数据](https://github.com/tesseract-ocr/tessdata_fast)和可选的 [Ollama 独立运行环境](https://docs.ollama.com/windows#standalone-cli)。下载源、精确字节数和 SHA-256 见 [components.json](components.json)。

## 源码结构

从 [src/App.cs](src/App.cs) 进入。它管理单实例、启动与退出、引擎选择和任务收起。各功能通过 `partial class App` 连接 WPF 事件，共用一个浮窗。取词、术语匹配、草稿校验与引擎通信各有独立的类。

| 模块 | 职责与入口 |
| --- | --- |
| [Desktop](src/Desktop) | `Hotkeys.cs` 分派快捷键。`Selection.cs` 读取选区，`SelectionClipboard.cs` 处理复制回退，`RegionPicker.cs` 负责框选与像素坐标。 |
| [Translation](src/Translation) | 划词和截图识别后都从 `TranslateSource` 进入。`Glossary` 匹配词条，`TermTranslation.Resolve` 决定直接返回、用 Argos 或调用本地模型。 |
| [Writing](src/Writing) | `WritingPreview.cs` 跟踪当前编辑框和草稿版本。`DraftText.cs` 判断当前句与输入法状态，`DraftEditor` 在用户手动采纳时复核并替换。 |
| [Engines](src/Engines) | `ArgosTranslator` 通过内嵌 Python 进程执行翻译和 OCR。`LocalTranslator` 调用本机 Ollama。`ComponentSetup` 校验和安装组件。 |
| [Popup](src/Popup) | `PopupCard.cs` 管理窗口、焦点、定位和复制反馈。`TranslationCard.cs` 和 `WritingCard.cs` 更新各自的卡片内容。 |
| [Settings](src/Settings) | `SettingsHome.cs` 负责导航。快捷键、外观、个人术语和组件管理各自维护页面状态。 |

[View.cs](src/View.cs) 负责加载 XAML、查找控件和复用按键模板。[AtomicFile.cs](src/AtomicFile.cs) 先写临时文件，写完才替换目标。切换任务会取消旧请求。只有用户主动点击「结合上下文」才读取同段文字，写作建议必须手动采纳。

[build.ps1](build.ps1) 编译 `src` 下的 C#，按文件名嵌入 XAML、`argos_worker.py` 和根目录的资源。每个 XAML 文件名需唯一。[tests](tests) 下的模拟窗口和验证脚本独立运行，不进入应用程序。

<details>
<summary>开发版构建和测试</summary>

Windows x64 上使用桌面 .NET Framework 编译。下面的命令供开发者使用。

```powershell
.\build.ps1 -OutputPath .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-Setup.ps1 -Exe .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-Setup.ps1 -Exe .\Glossa.exe -Scenario Model
powershell.exe -NoProfile -Sta -File .\tests\Verify-ScreenshotOcr.ps1 -Exe .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-ScreenshotDesktop.ps1 -Exe .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-WritingSentence.ps1 -Exe .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-EnglishProofreading.ps1 -Exe .\Glossa.exe
powershell.exe -NoProfile -Sta -File .\tests\Verify-WritingDesktop.ps1 -Exe .\Glossa.exe
```

第一组测试验证首次引导、跳过、损坏文件和下载失败。第二组通过内存中的模拟服务验证模型下载确认、跳过、中断与重试。要复测完整离线安装，给 `Verify-Setup.ps1` 传入 `-Packages` 目录，放入清单中除 Ollama 外的 10 个文件，文件名使用小写 SHA-256，不加扩展名。用 `-Scenario FirstRun`、`ExistingOllama` 和 `Recovery` 分别验证首次自动启用、原配置保留和安装恢复。

写作测试中，`Verify-WritingSentence.ps1` 检查当前句、输入法状态和替换范围。`Verify-EnglishProofreading.ps1` 默认离线测试语言判断、改动标记和输出校验，加 `-LiveModel` 可用正在运行的本机 qwen2.5:7b 复测。

`Verify-WritingDesktop.ps1` 使用独立的 Windows 测试编辑框和临时配置，需要已安装的基础翻译组件和本机模型。加 `-MissingModel` 可以通过模拟服务检查缺模型提示和跳过操作。默认使用临时快捷键，退出其他译澈实例后可加 `-DefaultHotkeys` 测试默认键。测试会操作测试窗口的键盘和鼠标，请在可交互桌面上运行，期间请勿切换窗口。

截图测试需要已安装的基础组件。`Verify-ScreenshotOcr.ps1` 在内存中生成中英文样例并检查坐标换算。`Verify-ScreenshotDesktop.ps1` 需要可交互桌面和空闲的默认快捷键。它会临时移动鼠标，在专用测试窗口中框选文字，检查双向翻译、展开、取消和重试，默认保留系统剪贴板。测试时请勿操作鼠标键盘。若已有正在运行的 Ollama 和 qwen2.5:7b，可增加 `-Engine ollama` 验证该引擎。

**仅在允许覆盖当前剪贴板时**给桌面测试增加 `-TestClipboard`。测试会点击卡片的复制按钮，将原文和译文粘贴到独立文本框逐字比对，同时检查剪贴板占用、快速切换、超时重试和收起卡片后的取消行为。

制作本地测试包可运行 `.\package-preview.ps1 -WixBin <WiX 3.14 工具目录>`。输出在 `release\screenshot-preview`。MSI 使用 1.1.3 作为升级测试版本号，沿用 v1.1.0 的按用户安装目录与升级标识。

</details>

## 正式版 v1.1.0 下载

[下载安装版（MSI）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-1.1.0-Windows.msi) · [下载便携版（ZIP）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-v1.1.0-Windows.zip) · [v1.1.0 发布说明](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.1.0)

例如，在 WPS PDF 里选中 `apple`，卡片会这样显示：

<img src="docs/translation.png" alt="apple 的翻译卡片，显示“苹果”，下方有“译成英文”和“复制”按钮" width="350">

## v1.1.0 旧版安装步骤

1. **安装译澈。** 使用 MSI 的用户，从开始菜单打开「译澈 Glossa」。使用便携版的用户，先完整解压 ZIP，再双击 `译澈.exe`。
2. **准备一个引擎。** 按下面的 Argos 或 Ollama 步骤完成其中一种。
3. **选择引擎。** 双击通知区域的译澈图标，打开「设置 → 翻译引擎」，选中已准备好的引擎并点「保存」。保存后立即生效，下次打开也会沿用。首次启动且没有引擎配置时，默认选择 Ollama。
4. **试译。** 在浏览器或记事本里选中 `The library will open tomorrow morning.`，按鼠标后退侧键查看中文。没有侧键时，可以在「设置 → 翻译快捷键」中保存键盘组合，例如 `Ctrl + Shift + F8`。

### Argos 离线语言包

首次安装需要联网，并准备 **Windows x64 和 64 位 Python**。本版在 Python 3.14 下验证；使用期间请保留该 Python。打开 PowerShell，进入包含 `setup-argos.ps1` 的目录。便携版脚本位于解压目录，MSI 默认安装目录可用下面的命令进入：

```powershell
Set-Location "$env:LOCALAPPDATA\Programs\Glossa"
```

运行安装脚本：

```powershell
.\setup-argos.ps1
```

脚本会建立译澈专用的 Python 环境，安装 CPU 推理依赖，并下载、校验 Argos 1.9 的英译中和中译英语言包。两个语言包的下载量合计约 145 MB，运行依赖另计。文件保存在 `%LOCALAPPDATA%\Glossa\argos`。完成后重新打开设置，在「翻译引擎」中确认两个方向都显示「已安装」，选择「Argos 离线语言包」并保存。此后翻译可以断网使用。

### Ollama 本地模型

安装并打开 [Ollama for Windows](https://ollama.com/download/windows)，在 PowerShell 运行：

```powershell
ollama pull qwen2.5:7b
```

已有该模型可以直接在设置中选择「Ollama 本地模型」。译澈请求本机 `127.0.0.1:11434` 上的服务。模型准备完成后支持离线翻译。

## 源码构建版 · 写作预览与英文纠错

在 Windows 的 Codex 输入框、QQ 聊天输入框等支持的编辑框中，按 `Ctrl + Shift + K` 开启写作预览。可以先开启再输入，也可以写好后开启。停顿约半秒后，译澈开始检查光标所在的一句。再次按键、离开输入框或切换会话会关闭预览。

开启后，光标上方会保留一个带绿点的「写作已开启」小标记。使用输入法选词时会显示「等待上屏」，较慢的英文检查会显示「英文检查中」。有建议时标记会让位给卡片，手动采纳或继续输入后恢复。上方空间不足时，标记和卡片会移到下方。编辑器未提供光标坐标时，会靠近输入框显示。

如果没看到标记或卡片，请先点进可编辑的正文区域，再按一次快捷键。切换输入框后需重新开启。编辑器短暂刷新时，译澈会撤掉旧建议，在原输入框内重试读取，不会自动重试替换。

| 输入 | 预览和采纳 |
| --- | --- |
| `hello` | 保留小标记。单个小写单词仅首字母大小写发生变化时，不弹纠错卡。 |
| `hello yestoday i go to supermarket` | **Hello, yesterday I went** to **the** supermarket（停顿后即可检查，无需补句号或按回车）。 |
| `hello ,i go to supermarket yestodey` | **Hello, I went** to **the** supermarket **yesterday**（从 `hello` 继续输入也会重新检查，保留原句末尾的标点习惯）。 |
| `i go to supermarket yestoday.` | **I went** to **the** supermarket **yesterday**. |
| `He go to school yesterday.` | 显示 He **went** to school yesterday.，高亮改动并用中文解释时态。 |
| `He went to school yesterday.` | 未发现错误时保持安静。 |
| `He use 微信 every day.` | 建议 He **uses** 微信 every day.，保留中文名称。 |
| `这个 API 返回 404` | 依据主要语言使用当前翻译引擎给出英文参考。 |

- **手动采纳**。仅在看到建议时按 `Ctrl + Shift + L`，只替换当前句。前后句保留，解释和高亮不会写入草稿。改字后请等新建议出现，再按一次。译澈不会自动发送。两组按键可以在「设置 → 翻译快捷键」中修改。
- **等待上屏**。输入法正在选词时暂停检查。在 Codex 这类编辑框中，如果残留的英文看起来像拼音，译澈会核对当前句、编辑框文本和输入法状态。能确认是已输入的英文时恢复检查。输入法仍在组词或无法核实草稿时，不会替换文字。
- **中英混排**。难以判断主要语言时，点「中译英」或「英文纠错」选择当前句的处理方式。混合句的建议卡上也可以切换。
- **本机模型**。中文翻译沿用已选引擎。英文纠错独立使用本机 `qwen2.5:7b`，选择 Argos 也能用。缺少模型时可点「引擎设置」，核对下载量和空间后再确认安装，或者点「本次跳过」继续使用中文翻译。下次开启写作预览会重新检查。
- **适用范围**。写作预览依赖 Windows UI 自动化提供可编辑文本与光标。密码框、只读框和无法核实的范围不会被替换。程序会读取编辑框草稿来核对位置，只将当前句送入本地引擎。模型可能误判时态、专有名称或口语表达，采纳前请核对。

## 日常使用

- **中英互译。** 含汉字的选区默认译成英文，纯英文默认译成中文。点卡片上的「译成英文」或「译成中文」可以换方向。
- **复制译文。** 点「复制」可将结果粘贴到笔记里。按 `Esc` 或点卡片外可收起。
- **翻译 PDF。** 先选中可复制的正文，长文按段选择，每次最多 4,000 个字符。开发版可对扫描页直接框选翻译。
- **调整卡片。** 在「设置 → 玻璃外观」中调整颜色、透明度和模糊程度。

## 版本更新

- **[v1.1.0](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.1.0) · 2026-12-02** — 新增 Argos 1.9 双向离线语言包支持，以及「翻译引擎」设置页。可查看两个语言包的安装状态，在 Argos 与 Ollama 之间切换，并保存选择。MSI 和 ZIP 均附带语言包安装脚本。
- **[v1.0.2](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.0.2)** — 改进 WPS PDF 划词取词，提供 Windows 安装版和便携版。

## 遇到问题

| 现象 | 可以先试什么 |
| --- | --- |
| Argos 未就绪 | 开发版打开「翻译引擎」并点「一键安装」「补齐组件」或「检查组件」。v1.1.0 请参照旧版安装步骤。 |
| 提示本地 Ollama 翻译失败 | 在开发版「翻译引擎」中重新检测或启动服务，确认已有 `qwen2.5:7b`。只安装了语言包时，请在设置中选择 Argos 并保存。 |
| 提示「未获取到选中文字」 | 确认选区是可复制的正文。在 WPS PDF 中可以先双击选中一个单词，再按翻译键。 |
| 截图提示缺少文字识别组件 | 点卡片里的「引擎设置」，选择「一键安装」或「补齐组件」。原来的引擎选择会保留。 |
| 未识别到清晰文字 | 放大文字，排除图标和无关背景，点击「重新框选」。对视频请先暂停。 |
| 复制按钮显示「重试中…」 | 其他程序正在使用剪贴板，译澈会自动重试约两秒。如果显示「剪贴板忙」，稍后再点一次。等待时收起卡片会取消复制。 |
| 快捷键没有反应 | 确认译澈正在通知区域运行。如果组合键已被占用，可在设置中换一组并保存。 |

离线语言包来自 [Argos Translate 官方语言包目录](https://github.com/argosopentech/argospm-index)，本机推理使用 [CTranslate2](https://github.com/OpenNMT/CTranslate2) 和 [SentencePiece](https://github.com/google/sentencepiece)。
