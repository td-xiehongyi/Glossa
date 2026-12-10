# 译澈 Glossa

译澈是 Windows 上的中英划词翻译工具。阅读网页或可选中文字的 PDF 时，选中一个词或一段话，按鼠标后退侧键，译文就显示在选区旁。按 `Esc` 收起卡片，继续阅读。

**v1.1.0 提供两种本地翻译方式。** 想用普通 Windows x64 电脑离线翻译，可以安装 Argos 中英语言包，让 CPU 直接生成译文。已经在用 Ollama 的用户可以继续选择本机的 `qwen2.5:7b`。两种方式都在本机处理选中文字。

[下载安装版（MSI）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-1.1.0-Windows.msi) · [下载便携版（ZIP）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.1.0/Glossa-v1.1.0-Windows.zip) · [v1.1.0 发布说明](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.1.0)

例如，在 WPS PDF 里选中 `apple`，卡片会这样显示：

<img src="docs/translation.png" alt="apple 的翻译卡片，显示“苹果”，下方有“译成英文”和“复制”按钮" width="350">

## 安装与首次翻译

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

## QQ 打字时参考英文

在 Windows QQ 的聊天输入框按 `Ctrl + Shift + K` 开启预览。汉字上屏并停顿约半秒后，译澈使用当前本地引擎翻译光标所在的句子，结果显示在输入框上方。再按一次可关闭，离开输入框或切换会话也会关闭。

按 `Ctrl + Shift + L` 可将当前句替换为卡片上显示的英文，随后可继续编辑并自行发送。例如，输入「我下课了。你在哪儿？」并将光标留在末尾，替换后的草稿可以是「我下课了。Where are you?」。改字后请等新译文显示，再按替换键。

两组快捷键均可在「设置 → 翻译快捷键」按用途分别修改。此功能依赖 QQ 客户端向 Windows 公开聊天编辑器和输入法状态；无法识别输入框时，译澈会提示原因。

## 日常使用

- **中英互译。** 含汉字的选区默认译成英文，纯英文默认译成中文。点卡片上的「译成英文」或「译成中文」可以换方向。
- **复制译文。** 点「复制」可将结果粘贴到笔记里。按 `Esc` 或点卡片外可收起。
- **翻译 PDF。** 先选中可复制的正文，长文按段选择，每次最多 4,000 个字符。扫描页需先做文字识别。
- **调整卡片。** 在「设置 → 玻璃外观」中调整颜色、透明度和模糊程度。

## 版本更新

- **[v1.1.0](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.1.0) · 2026-12-02** — 新增 Argos 1.9 双向离线语言包支持，以及「翻译引擎」设置页。可查看两个语言包的安装状态，在 Argos 与 Ollama 之间切换，并保存选择。MSI 和 ZIP 均附带语言包安装脚本。
- **[v1.0.2](https://github.com/td-xiehongyi/Glossa/releases/tag/v1.0.2)** — 改进 WPS PDF 划词取词，提供 Windows 安装版和便携版。

## 遇到问题

| 现象 | 可以先试什么 |
| --- | --- |
| Argos 显示「未安装」 | 在 PowerShell 中确认 `python --version` 可运行，再运行 `setup-argos.ps1`，检查是否完成两个方向的下载。安装完成后关闭并重新打开设置。 |
| 提示本地 Ollama 翻译失败 | 运行 `ollama list`，确认已有 `qwen2.5:7b`。只安装了语言包时，请在设置中选择 Argos 并保存。 |
| 提示「未获取到选中文字」 | 确认选区是可复制的正文。在 WPS PDF 中可以先双击选中一个单词，再按翻译键。 |
| 快捷键没有反应 | 确认译澈正在通知区域运行。如果组合键已被占用，可在设置中换一组并保存。 |

离线语言包来自 [Argos Translate 官方语言包目录](https://github.com/argosopentech/argospm-index)，本机推理使用 [CTranslate2](https://github.com/OpenNMT/CTranslate2) 和 [SentencePiece](https://github.com/google/sentencepiece)。
