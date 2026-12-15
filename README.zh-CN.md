<p align="center">
  <img src="src/AegiNext.Desktop/Assets/AppIcon.png" width="112" alt="AegiNext icon" />
</p>

<h1 align="center">AegiNext</h1>

<p align="center">现代化、原生跨平台的字幕制作软件</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="https://aeginext.yosymph.com/">官方网站</a> ·
  <a href="docs/zh-cn/quick-start.md">快速开始</a> ·
  <a href="docs/zh-cn/README.md">中文文档</a> ·
  <a href="docs/en/README.md">English Docs</a>
</p>

AegiNext 致力于提供更易上手的字幕制作体验，兼容 Aegisub 文件标准，原生支持 macOS 与 Windows。开发目标是在 Aegisub 原作者停止维护后，接替旧版 Aegisub，延续字幕制作工作流。

![AegiNext 字幕工作台](docs/assets/screenshot.jpg)

## 功能

- **字幕制作**：多轨编辑、波形与语谱图打轴、ASS/SRT 导入导出。
- **本机 MCP 服务**让 AI 助手在已打开的工程中转写对白、逐句翻译并对齐双语字幕轨，还能添加特效、抽帧检查排版。[MCP 功能说明](#用-mcp-制作字幕)
- **ONNX 智能吸附打轴**：本地音频模型预测字幕起止点，辅助片段拖动、边界调整与经典鼠标打轴。
- **样式与特效**：富文本、卡拉 OK、关键帧、运动路径、蒙版和可复用脚本。
- **现代工作台**：可停靠面板、明暗主题、英文／简体中文／日文界面与自定义快捷键。
- **保存与导出**：自动保存、备份恢复、字幕烧录与 HDR 压制，以及无需重编码音视频的 MKV/MP4 可开关内挂字幕。

## 快速开始

1. 打开应用并创建工程，通过 **文件 → 打开视频**载入媒体。
2. 选择轨道，按 **F8 / F9** 标记字幕起止时间，再输入文字。
3. 调整样式，按 **Cmd/Ctrl + S** 保存，通过**格式**导出字幕或在**压制**面板导出视频。

需要广泛兼容视频时，在**设置 → 媒体**中选择**自动**解码。macOS 按实际编码和 profile 协商 VideoToolbox，支持设备可加速 HEVC 4:2:2/4:4:4、AV1、VP9、ProRes 422/4444，并保留源精度、色度与 Alpha；硬件不支持的输入回退 CPU。ProRes Alpha 合成到黑底；**GPU（严格）**要求确认真实硬件加速，不自动回退。详见[媒体兼容性](docs/zh-cn/media.md)。

纯音频工程：使用 **文件 → 打开音频**为歌曲或其他音频打轴。它会替换工程的媒体，保留波形、频谱与 Koumori 打轴，在黑色画布上预览字幕，并禁用视频导出。参见[媒体集成](docs/zh-cn/media.md#纯音频工程)。

## 用 MCP 制作字幕

AegiNext 桌面应用自带本机 MCP（Model Context Protocol）服务。在 **设置 → MCP** 中检测并注册 ChatGPT / Codex、Claude Code 或 DeepSeek Harness，再到客户端重载 MCP。已连接的助手可以列出打开的工程，读写所选工程中的字幕。修改会显示在对应的工作台窗口，可以撤销，也可以保存到 `.aeginext` 工程。

| 功能 | 支持的操作 |
|---|---|
| 离线语音转写 | Whisper 使用 MCP 设置中选定的本机模型，按字幕或指定时间范围转写音频，返回文本及其在工程中的起止时间。 |
| 辅助打轴 | 启用 Koumori 后，助手可读取模型预测的人声起止点，结合用户设定的打轴要求校准每条字幕的时间。 |
| 双语字幕与特效 | 助手可逐句翻译，将原文和译文按相同的起止时间写入独立轨道。两种语言的字号和位置可分别设置，指定字幕可添加淡入、滑入或逐字弹跳等特效。 |
| 听校与预览 | 音视频片段可按字幕或时段截取，带字幕的预览帧可用于检查排版和动画。助手可用颜色标签标记待复听的字幕，并列出对应时间码。 |

接入客户端、安装 `aeginext-mcp` Skill 和管理转写模型的步骤见[工作台指南](docs/zh-cn/workbench.md#多工程与本机-mcp)。

### 双语字幕示例

![MCP Example](docs/assets/mcp-example.gif)

[下载：完整视频文件](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/download/other%2Fmcp-example/Example.mp4)
示例视频由 AegiNext 直接导出，未经任何修改，字幕整体基本准确。Harness：CodeX，模型：GPT-6.2-Sol xhigh。

**原始提示词**

```text
使用 $Aeginext MCP 制作字幕。

1. 添加中日双语字幕。
2. 适当添加特效。（搞怪和梗的部分可以突出）
3. 如果遇到听不清的请写在最后的总结内。
4. 中日分两个Track，中文在上日文在下。
```

附件中的原文可复制到 **设置 → MCP → 打轴要求**。[打轴要求提示词（Markdown）](docs/en/examples/mcp-timing-requirements.md)

## ONNX 智能吸附打轴

Koumori 通过 ONNX Runtime 在本地分析音频，根据从已校字幕中学到的制作习惯预测字幕起止点。拖动字幕片段或调整左右边界时，智能吸附帮助你将时间对齐模型候选；也可配合经典 Aegisub 鼠标打轴使用。

1. 在**设置 → 语音分析**中勾选**启用本地自动打轴模型**，选择可用的内置模型或手动指定完整模型目录。
2. 打开包含音轨的媒体，等待后台分析准备吸附候选；可在任务中心查看进度或取消，期间仍可编辑工程。
3. 开启时间线工具栏魔杖图标对应的**智能吸附**，拖动字幕片段或其边缘即可使用。

起点只吸附模型起点，终点只吸附模型终点。最大吸附距离默认 **250 ms**，可在自动打轴设置中调整，同时受时间线上 **8 像素**的距离限制；按住 **Alt** 临时关闭吸附。更多时间线操作见[字幕编辑](docs/zh-cn/subtitle-editing.md#时间线-clip-定时)。

![ONNX 智能吸附演示：在语谱图上拖动字幕左右边界，对齐模型预测的起止点](docs/assets/onnx-snapping.gif)

## Aegisub 兼容操作

支持旧版 Aegisub 的以下试听快捷键和鼠标打轴操作；实际按键以**设置 → 快捷键**为准。

| 默认按键 / 鼠标 | 操作 |
|---|---|
| Q | 试听字幕开始前的短片段 |
| W | 试听字幕结束后的短片段 |
| E | 试听字幕开头的短片段 |
| R | 试听整句字幕 |
| 时间线主体左键 | 在点击位置设置主选字幕的开始时间 |
| 时间线主体右键 | 在点击位置设置主选字幕的结束时间 |

Q/W/E/R 在时间线或字幕行获得焦点、且未编辑文本时生效。短片段默认 **500 ms**，可在**设置 → 预览**调整。

鼠标打轴需先选择字幕，并开启时间线左下角鼠标图标对应的**经典 Aegisub 打轴**（默认关闭）。开启后，主体左、右键修改当前主选字幕，不切换选择；关闭后恢复普通选择、拖动和右键菜单。详见[快捷键说明](docs/zh-cn/quick-start.md#旧版-aegisub-兼容操作)。

## 字幕与工程格式

| 格式 | 保留内容 | 操作入口 |
|---|---|---|
| ASS（`.ass`） | 基础及局部样式、左／右／垂直边距、卡拉 OK、静态位置和受支持的蒙版 | 格式 → Aegisub → 导入 / 导出 |
| SRT（`.srt`） | 字幕文字与起止时间 | 格式 → SRT → 导入 / 导出 |
| AegiNext 工程（`.aeginext`） | 工程数据、轨道、样式、特效和媒体引用 | 文件 → 打开工程 / 保存 / 另存为 |

字幕导入创建独立轨道，重叠字幕保留原时间并分配到额外轨道；导出包含所有字幕轨道。继续编辑请保存 `.aeginext` 工程。

受支持的 ASS `\move`、`\fad` 和 `\fade` 动画会转换为可编辑的原生轨道；不支持的标签或动画会在导入时提示转换确认。SRT 导出会提示富样式、卡拉 OK、蒙版和动画的损失。完整支持范围见[字幕导入与导出](docs/zh-cn/subtitle-editing.md#导入与导出)。

`aegnc` 随应用分发，可转换 ASS/SRT/工程字幕并导出工程视频；支持逐步向导和脚本参数。用法见[命令行指南](docs/zh-cn/cli.md)。

## 从源码运行

使用 PowerShell 7.2+ 在仓库根目录执行以下命令。各平台的系统前置条件见[构建指南](docs/zh-cn/building.md)。

### 安装依赖

在项目 `.dependencies/` 准备锁定 SDK，并补齐构建和打包工具。

```powershell
pwsh -NoProfile -File ./install-dependency.ps1
```

### 构建原生模块

```powershell
pwsh -NoProfile -File ./build-native.ps1
```

### Release 打包

```powershell
pwsh -NoProfile -File ./release.ps1 -SkipBuild
```

在已有发布标签的提交上，`-SkipBuild` 复用上一条命令生成的 Release 原生库。请在目标系统打包，macOS 生成 DMG，Windows 默认使用 NSIS 生成安装包（`-Installer nsis`）。要试用 Nano Installer，请在上面的发布命令中加上 `-Installer nano`。产物位于 `artifacts/releases/` 下的新目录。

环境配置、启动与调试见[构建指南](docs/zh-cn/building.md)，打包见[发布指南](docs/zh-cn/publishing.md)。

## 许可证

GPLv3。
