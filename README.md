# 译澈 Glossa

译澈是 Windows 桌面离线中英翻译与写作辅助工具。支持划词翻译、截图文字识别翻译、编辑框写作预览与英文纠错，以及个人术语与按需语境分析。翻译、OCR 与纠错均在本机运行，不上传文本或截图。

[查看术语与卡片界面](docs/terms-wpf.png) · [查看冰蓝设置界面](docs/ice-blue-wpf.png) · [界面验证记录](design-qa.md)

## 构建与打包（v1.2.0）

在 Windows x64 的 PowerShell 5.1 中运行：

```powershell
# 编译单文件可执行程序 Glossa.exe（默认版本 1.2.0）
.\build.ps1

# 打包便携版 ZIP 与单文件译澈.exe（输出到 release\v1.2.0）
.\package-preview.ps1

# 如已安装 WiX 3.14，可同时生成 MSI 安装包
.\package-preview.ps1 -WixBin <WiX 3.14 工具目录>
```

> 历史正式版下载：[v1.1.0 MSI](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-1.1.0-Windows.msi) · [v1.1.0 便携 ZIP](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-v1.1.0-Windows.zip) · [v1.1.0 发布说明](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.1.0)（不含一键安装、截图翻译、英文纠错、冰蓝界面与个人术语）。

## 首次使用与本地组件

1. 运行 `Glossa.exe`（或安装包启动「译澈 Glossa」）。首次启动会打开引擎引导，点「暂时跳过」可稍后从托盘图标进入设置。
2. 点击「一键安装」准备基础离线组件（约 206 MB，建议预留 650 MB）：独立嵌入式 Python、Argos 1.9 中英双向语言包与中英文 Tesseract 识别组件。通过双向试译和 OCR 自检后自动启用，随后可完全离线使用。
3. 如需使用英文语法纠错或增强语境分析，可在「设置 → 组件管理」检测本机 `127.0.0.1:11434` 上的 Ollama 与 `qwen2.5:7b`（缺失时显示下载量并需二次确认）。

| 检测结果 | 预计下载 | 建议预留空间 |
| --- | ---: | ---: |
| 已有 Ollama，缺少 `qwen2.5:7b` | 4.68 GB | 6 GB |
| 同时缺少 Ollama 与模型 | 6.45 GB | 13 GB |

- 基础组件保存在 `%LOCALAPPDATA%\Glossa`，个人配置与术语表保存在 `%LOCALAPPDATA%\划词翻译`。下载源、字节数与 SHA-256 见 [components.json](components.json)。
- 修复或升级基础组件成功后会自动清理不再使用的旧版目录；在「设置 → 组件管理 → 磁盘空间」可随时查看占用、打开数据目录，或手动清理遗留旧版 `argos` 目录与下载缓存。
- Argos 离线工作进程在连续空闲 5 分钟后会自动退出释放内存，下次翻译时重新拉起。

![开发版首次启动时的翻译引擎设置，示例电脑已安装 Ollama 模型](docs/first-run.png)

## 核心功能

### 划词翻译与终端保护
- 选中文字后按鼠标后退侧键翻译，按 `Esc` 或点击卡片外收起；无侧键时可在「设置 → 快捷键」绑定键盘组合（如 `Ctrl + Shift + F8`）。
- 浮窗支持点击图钉固定，或直接**拖动卡片标题栏**移动并固定位置；取消固定后恢复跟随。
- 优先使用 Windows UI 自动化直接取词；回退到剪贴板复制时自动备份并恢复原剪贴板内容，并对终端类窗口使用安全复制快捷键（如 Windows Terminal / Pebrel / Alacritty 用 `Ctrl + Shift + C`，`conhost` / PowerShell / `cmd` 用 `Ctrl + Insert`），避免误发 `Ctrl + C` 中断命令。
- 在「设置 → 快捷键 → 侧键排除应用」可填写进程名（如 `chrome`、`msedge`、`explorer`），在这些应用中按鼠标侧键会保留原功能。

### 截图翻译
- 按 `Ctrl + Shift + J` 拖动框选文字区域，`Esc` 或右键取消。仅在松开鼠标时截取框内像素并在内存中执行本机 OCR，不保存截图、不自动改写剪贴板。
- 卡片支持切换翻译方向、展开「识别原文」、分别复制原文与译文，以及通过「…」重新翻译或重新框选。
- 单次识别上限 4,000 字符、16,777,216 像素（单边 ≤ 16,384 像素），面向简体中文和英文。

<img src="docs/screenshot-translation.png" alt="截图翻译卡片展开识别原文，提供切换方向、复制译文、复制原文和重新翻译" width="374">

### 个人术语与按需语境
- 在「设置 → 个人术语」可新增、搜索、双击修改、删除中英词条，支持回车提交以及 CSV / TSV / JSON 批量导入导出。个人术语优先于内置 57 条计算机与 AI 术语。
- 划词、截图和写作预览的中译英都会应用个人术语；翻译浮窗对短词条提供一键「+ 术语」快捷收藏。
- 划词默认仅发送选区文字。支持 UI 自动化取词的单段选区可主动点击「结合上下文」，核对原选区未变化后仅读取同段前后各最多 160 个字符（不保存段落）。语境优先走本地规则，需要进一步消歧时仅调用已在运行的本机 Ollama。

### 写作预览与英文纠错
- 在支持的编辑框（如 QQ 聊天框、Codex 输入框及标准 UIA 文本控件）按 `Ctrl + Shift + K` 开启写作预览。停顿约半秒后检查光标所在当前句：中文给出英文翻译参考，英文使用本机 `qwen2.5:7b` 给出高亮改动与中文原因解释，中英混排时可手动选择处理方式。
- 仅在用户主动按 `Ctrl + Shift + L` 时替换当前句，不会自动替换或发送消息。输入法组词时显示「等待上屏」并暂停检查。

### 托盘菜单与系统集成
- 右键托盘图标可直接触发「截图翻译」、打开「个人术语」、一键「暂停/恢复快捷键」、切换「开机自启」、打开「设置」或退出。
- 「设置 → 常规」同样提供开机自启开关，以及各引擎与组件实时状态总览；「设置 → 外观」支持实时桌面磨砂玻璃预览。

## 源码结构

从 [src/App.cs](src/App.cs) 进入，管理单实例、托盘菜单、引擎选择与全局收起。各功能模块按目录拆分：

| 模块 | 职责与核心文件 |
| --- | --- |
| [src/Desktop](src/Desktop) | `Hotkeys.cs` 全局快捷键、暂停与侧键排除；`Selection.cs` / `SelectionClipboard.cs` 取词与终端安全复制回退；`RegionPicker.cs` 框选；`TrayMenu.cs` 托盘菜单；`Startup.cs` 开机自启。 |
| [src/Translation](src/Translation) | `SelectionTranslation.cs` 划词与按需上下文；`ScreenshotTranslation.cs` 截图 OCR 流程；`Glossary.cs` 个人/内置术语与 CSV/JSON 导入导出；`TermTranslation.cs` 占位保护与引擎调度。 |
| [src/Writing](src/Writing) | `WritingPreview.cs` 写作会话与术语联动；`DraftEditor.cs` / `QqEditor.cs` / `DraftText.cs` 编辑器与 IME 状态校验；`EnglishProofreading.cs` 英文纠错校验与词级差异。 |
| [src/Engines](src/Engines) | `ArgosTranslator.cs` / `argos_worker.py` 内嵌 Python 翻译与 OCR（含 5 分钟空闲回收）；`LocalTranslator.cs` 本机 Ollama 通信；`ComponentSetup.cs` 校验下载、安装与磁盘空间清理。 |
| [src/Popup](src/Popup) | `PopupCard.cs` / `PopupGlass.cs` 浮窗、拖拽固定与磨砂背景；`TranslationCard.cs` / `WritingCard.cs` 卡片渲染与快捷收藏术语。 |
| [src/Settings](src/Settings) | `SettingsHome.cs` 导航与常规页；`HotkeysPage.cs`、`GlassAppearance.cs`、`GlossaryPage.cs`、`SetupPage.cs` 各设置页逻辑与 XAML。 |

[src/View.cs](src/View.cs) 负责加载内嵌 XAML 资源，[src/AtomicFile.cs](src/AtomicFile.cs) 保证配置与词表原子写入，[src/AssemblyInfo.cs](src/AssemblyInfo.cs) 与 [build.ps1](build.ps1) 注入版本元数据。

<details>
<summary>自动化验证命令</summary>

先运行 `.\build.ps1` 生成 `.\Glossa.exe`，再在 Windows PowerShell 5.1 的 STA 会话中运行（所有 `tests\Verify-*.ps1` 默认加载 `.\Glossa.exe`）：

```powershell
# 非交互单元、UI 与离线 OCR 验证
powershell.exe -NoProfile -Sta -File .\tests\Verify-GlossaUi.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-Glossary.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-GlossaryUi.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-ContextSelection.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-TermTranslation.ps1 -Argos
powershell.exe -NoProfile -Sta -File .\tests\Verify-WritingSentence.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-EnglishProofreading.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-ScreenshotOcr.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-PolishFeatures.ps1 -Argos
powershell.exe -NoProfile -Sta -File .\tests\Verify-Setup.ps1 -Exe .\Glossa.exe -Scenario Recovery
powershell.exe -NoProfile -Sta -File .\tests\Verify-Setup.ps1 -Exe .\Glossa.exe -Scenario Model
powershell.exe -NoProfile -Sta -File .\verify-appearance.ps1
powershell.exe -NoProfile -Sta -File .\verify-tray.ps1

# 需要可交互桌面（勿操作鼠键）的端到端测试
powershell.exe -NoProfile -Sta -File .\tests\Verify-ContextSelection.ps1 -Desktop
powershell.exe -NoProfile -Sta -File .\tests\Verify-ScreenshotDesktop.ps1
powershell.exe -NoProfile -Sta -File .\tests\Verify-WritingDesktop.ps1
```

</details>

## 常见问题

| 现象 | 排查方式 |
| --- | --- |
| Argos 未就绪或缺少 OCR | 打开「设置 → 组件管理」，点击「一键安装」「补齐组件」或「检查组件」。 |
| 提示本地 Ollama 失败 | 确认 Ollama 正在运行且包含 `qwen2.5:7b`，或在「设置 → 翻译」切换为 Argos 离线语言包。 |
| 浏览器/游戏里鼠标后退失效 | 在「设置 → 快捷键 → 侧键排除应用」中加入对应进程名，或从托盘临时「暂停快捷键」。 |
| 提示「未获取到选中文字」 | 确认选区是可复制正文；扫描页或图片请用 `Ctrl + Shift + J` 截图翻译。 |
| 磁盘占用较大 | 打开「设置 → 组件管理 → 磁盘空间」，点击「清理旧版与缓存」释放不再使用的旧目录。 |

离线语言包来自 [Argos Translate 官方语言包目录](https://github.com/argosopentech/argospm-index)，本机推理与识别使用 [CTranslate2](https://github.com/OpenNMT/CTranslate2)、[SentencePiece](https://github.com/google/sentencepiece) 与 [Tesseract](https://github.com/tesseract-ocr/tesseract)。
