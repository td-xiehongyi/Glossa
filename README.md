# 译澈 Glossa

译澈是一个 Windows 划词翻译工具。读英文网页或 PDF 时，选中一个词或一句话，按一下鼠标后退侧键，译文就出现在选区旁边。按 `Esc` 收起卡片，可以接着往下读。

例如，在 WPS PDF 里选中 `apple`，卡片会这样显示：

<img src="docs/translation.png" alt="apple 的翻译卡片，显示“苹果”，下方有“译成英文”和“复制”按钮" width="350">

[下载安装版（MSI）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.0.2/Glossa-1.0.2-Windows.msi) · [下载便携版（ZIP）](https://github.com/td-xiehongyi/Glossa/releases/download/v1.0.2/Glossa-v1.0.2-Windows.zip) · [所有版本](https://github.com/td-xiehongyi/Glossa/releases)

## 第一次安装

**1. 准备翻译模型。** 译澈通过本机的 Ollama 做翻译。先安装并打开 [Ollama for Windows](https://ollama.com/download/windows)，再打开 PowerShell，运行下面的命令。模型需要单独下载，已有这个模型可以跳过这一步。

```powershell
ollama pull qwen2.5:7b
```

**2. 安装译澈。** 双击上面的 MSI，按提示安装，然后在开始菜单里搜索「译澈 Glossa」并打开。如果选了便携版，把 ZIP 解压到想保留的文件夹，双击里面的 `译澈.exe`。两种方式任选一种。

**3. 试译一句。** 启动后，译澈会出现在任务栏右下角的托盘里，图标也可能收在上箭头里。在浏览器里选中一句英文，按鼠标后退侧键即可查看中文。没有侧键的鼠标可以双击托盘图标，打开「翻译快捷键」，选一个组合键，比如 `Ctrl + Shift + F8`，点「保存」。

## 日常使用

- **中英互译。** 选区含汉字时默认译成英文，纯英文默认译成中文。要换方向，点卡片上的「译成英文」或「译成中文」。
- **复制译文。** 点「复制」就能把结果粘贴到笔记里。按 `Esc` 或点卡片外即可收起。
- **翻译 PDF。** 先用鼠标选中正文里的文字，再按翻译键。扫描页需要先做文字识别。长文按段选择，每次最多 4,000 个字符。
- **调整卡片。** 双击托盘图标，在「玻璃外观」里调整颜色、透明度和模糊程度。

模型下载完成后可以离线翻译。译澈把选中的文字发给本机 `127.0.0.1:11434` 上的 Ollama，无需填写 API 密钥。

## 遇到问题

| 现象 | 可以先试什么 |
| --- | --- |
| 提示「未获取到选中文字」 | 确认选中的是可复制的正文。在 WPS PDF 中，可以先双击一个单词，保持选中后再按翻译键。 |
| 提示本地翻译失败 | 打开 Ollama，在 PowerShell 运行 `ollama list`，检查列表里是否有 `qwen2.5:7b`。缺少时运行上面的下载命令。 |
| 按键没有反应 | 确认托盘里有 Glossa 图标。若组合键已被其他程序占用，在「翻译快捷键」里换一组并保存。 |
