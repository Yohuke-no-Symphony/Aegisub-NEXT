# 发布打包

[English](../en/publishing.md) · [简体中文](publishing.md) · [全部指南](README.md)

## 生成发布包

从完整 Git 克隆开始，先完成发布改动并创建提交，再为该提交创建标签。

首次发布或更新依赖锁定版本后，先按[构建说明](building.md)运行 `pwsh -NoProfile -File ./install-dependency.ps1`。如果希望复用原生产物，运行 `pwsh -NoProfile -File ./build-native.ps1`，再用 `release.ps1 -SkipBuild` 打包。

在目标操作系统运行：

```powershell
git tag rel/beta/1.2.3.1
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1
```

脚本构建 Release，macOS 生成宿主架构的 DMG，Windows 默认使用 NSIS 生成 x64 安装包。输出使用全新的 `artifacts/releases/<RID>/<timestamp>-<ID>/` 目录，成功后打印完整路径。Windows ARM64 宿主仍以 x64 为目标。

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1 -Version 1.2.3.1 -SkipBuild
```

在 Windows 上，`release.ps1` 会自动生成安装包。可用 `-Installer nsis` 显式选择默认的 NSIS，或用 `-Installer nano` 试用 Nano Installer。无需另行调用 `publish.ps1`。

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1 -Installer nano
```

普通发布的 `-Tag` 必须指向 HEAD；省略时自动读取 HEAD 上的合法发布标签。存在不同发布身份时必须显式选择，缺少合法标签、Git 不可用或浅克隆均不能普通发布。可选 `-Version` 必须为四段数字，并与所选标签的版本一致；它只校验版本，不覆盖标签。

`-SkipBuild` 复用匹配原生产物，仍发布桌面应用、导出 worker、CLI 和 MCP 服务。自定义 SDK 路径时可指定 `-FfmpegRoot` 或 `-SdlRoot`。输出目录必须尚不存在，发布不会安装依赖。脚本只在本地构建和打包，提交、创建/推送标签及上传 GitHub Release 由发布者完成。

## 未创建标签的测试包

要在创建发布标签前验证打包流程，请用 `-Tag` 指定合法标签名称并加上 `-Force`。

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.99 -Force
```

此模式要求明确指定 `-Tag`，按当前 HEAD 打包，不创建或移动 Git 标签。如果该标签已经存在且指向其他提交，仍会拒绝。标签格式、各数字段 `0–65534` 的范围、可选 `-Version` 的四段匹配校验，以及完整 Git 历史要求均继续生效。

测试包继续使用清单 schema 3，并写入 `IsTestPackage: true`；普通发布写入 `false`。清单中的 `GitSha` 和系统构建号仍来自真实 HEAD，输出仍使用 `artifacts/releases/<RID>/<timestamp>-<ID>/` 下的全新目录。

## 版本与递增

Git 标签保存发布身份；应用和 CLI 显示产品版本，平台元数据使用独立的数字构建号：

| Git 标签 | 应用／CLI 显示 | 渠道内发布序号 |
|---|---|---|
| `rel/beta/1.2.3.1` | `1.2.3-beta.1` | beta 的第 1 号发布 |
| `rel/stable/1.2.3.1` | `1.2.3` | stable 的第 1 号发布 |

第四段不使用 `1000` 分界。前三段和发布序号均为 `0–65534`，历史序号 `0` 继续有效。同一基础版本、同一渠道的下一次发布递增第四段；可以用以下命令查看已有序号：

```powershell
git tag --list 'rel/beta/1.2.3.*' --sort=-v:refname
```

例如发布下一个 beta 时，在同一主线上创建新提交，再创建 `rel/beta/1.2.3.2`。正式版使用 `rel/stable/1.2.3.1`，后续重新发布递增为 `.2`。每次新发布都使用新提交；同一提交的跨平台构建或失败重试继续使用原标签。

系统构建号由 `git rev-list --count HEAD` 计算，包含 HEAD 及其全部祖先，最大为 `65534`。完整提交历史就是构建号记录，不需要维护计数文件；构建不会创建提交或回写编号。沿同一主线新增提交后构建号递增，同一提交在所有平台保持一致。

| 元数据 | 值 |
|---|---|
| `InformationalVersion`、产品显示版本 | `1.2.3-beta.1` 或 `1.2.3` |
| `AssemblyVersion` | `1.2.3.0` |
| Windows `FileVersion`、安装器数字版本 | `1.2.3.<系统构建号>` |
| macOS `CFBundleShortVersionString` | `1.2.3` |
| macOS `CFBundleVersion` | 系统构建号 |

正式版序号虽不显示，仍写入程序集元数据和包清单。桌面、worker 和 CLI 的还原、构建与发布共用同一份版本快照。

更新比较先比较前三段，再比较渠道（stable 高于同基础版本的全部 beta），最后比较同渠道序号。正式版通道只检查 `rel/stable/`，Beta 通道同时比较两个渠道。官网根据发布标签识别渠道，GitHub 的 Latest 和预发布标记不影响清单。为兼容旧客户端，上传 beta 时仍应勾选预发布。

现有 beta 标签的序号为 `0`，迁移后的首次同版本 beta 使用 `.1`，旧数字更新器才能发现该更新。旧客户端仍无法识别 `beta.1 → stable.1` 的渠道晋升；安装带有新更新器的版本后，后续比较按上述渠道规则执行。

## 自动刷新桌面更新清单

发布、编辑、撤回或删除 GitHub Release 时，[通知工作流](../../.github/workflows/notify-homepage.yml)会请求[官网工作流](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT-Homepage/actions/workflows/site.yml)重新同步发布记录。官网按版本号选取最新的 `rel/x.y.z` 官网标签，重建下载页并校验[桌面更新清单](https://yohuke-no-symphony.github.io/Aegisub-NEXT-Homepage/updates/desktop.json)。只推送桌面标签或生成测试包不会刷新官网。

首次启用时按以下顺序配置。

1. 将官网工作流发布到官网仓库的 `main`，推送包含清单功能的官网正式标签。确认 Pages 部署成功，并核对清单的 `schemaVersion`、`stable` 和 `beta`。没有发布记录的渠道为 `null`。
2. 在 GitHub 创建细粒度个人访问令牌，资源所有者选 `Yohuke-no-Symphony`，仅授权 `Aegisub-NEXT-Homepage` 仓库的 **Actions → Read and write**。如组织要求审批，待批准后再使用。
3. 在桌面仓库的 **Settings → Secrets and variables → Actions** 添加仓库密钥 `HOMEPAGE_ACTIONS_TOKEN`，值为该令牌。到期前轮换密钥。官网同步发布记录使用自动提供的 `GITHUB_TOKEN`。
4. 确保桌面发布标签包含通知工作流。工作流进入桌面仓库默认分支后，可在 Actions 手动运行 **Refresh desktop releases on the website**。通知成功只表示官网收到请求，还需查看官网部署结果。漏发或失败时，也可在官网仓库从 `main` 手动运行 **Check and publish site** 补发。

桌面端每次从固定的 `github.io` 地址读取清单，允许一次指向官网清单路径的域名跳转，始终使用 HTTPS。更换官网域名时请配置 Pages、DNS 和 HTTPS 证书，并确认新域名能直接返回清单。自动检查失败时保持静默，手动检查可重试或打开 GitHub 发布页。旧客户端升级后才会切换到静态清单。

## 生成便携包

```powershell
# macOS:
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -RuntimeIdentifier osx-arm64 -Configuration Release -OutputDirectory ./artifacts/releases/mac-local
# Windows:
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -RuntimeIdentifier win-x64 -Configuration Release -FfmpegRoot C:/SDK/ffmpeg-shared -SdlRoot C:/SDK/SDL3 -OutputDirectory ./artifacts/releases/windows-local
```

macOS 添加 `-CreateDmg`，Windows 添加 `-CreateInstaller`。打包须在对应系统执行。Windows 便携包可单独生成。

### Windows 安装包

在 Windows 上，`release.ps1` 和 `publish.ps1 -CreateInstaller` 默认使用 **NSIS 3.11 或更高版本**。可用 `-NsisPath` 指定 `makensis.exe` 的路径。两种打包工具生成的文件名均为 `AegiNext-{ProductVersion}-win-x64-setup.exe`。

#### 试用 Nano Installer

发布时使用 `release.ps1 -Installer nano`。直接调用 `publish.ps1` 时，需同时传入 `-CreateInstaller` 和 `-Installer nano`。

```powershell
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -CreateInstaller -Installer nano
```

请在打包机上安装同一套 Nano Installer 1.x 离线包内的 CLI 和 Windows x64 模板，确保两者支持布局版本 2、协议 2、计算表达式和卸载动作。脚本默认从 PATH 查找 `nano-installer`。要指定编译器路径，须同时传入 `-Installer nano` 和 `-NanoInstallerPath`，此时不能使用 `-NsisPath`。

构建应用前，脚本先用 `nano-installer --version --json` 检查版本、协议、`layoutVersions` 和 `templateReady`，再执行 `nano-installer validate scripts/publish/AegiNext.nsiw --syntax-only`，提前发现版本号相同但不支持新语法的编译器。检查失败时打包中止，不会自动切换到 NSIS。

脚本使用 [AegiNext.nsiw](../../scripts/publish/AegiNext.nsiw) 和已校验的完整应用目录生成安装包，随后执行 `nano-installer verify`。如需项目签名，在打包机上将 `NANO_SIGN_KEY` 指向发布目录外的 P-256 私钥 PEM，保留生成的 `.exe.sig.json`。Windows 代码签名需同时配置 `NANO_SIGN_THUMBPRINT` 和 `NANO_TIMESTAMP_URL`。正式发布前在断网的 Windows x64 环境验收旧版 NSIS 迁移、新版升级和卸载。

## 应用包内容

完整内容包括自包含 .NET、桌面应用、`AegiNext.Export`、`aegn-exporter`、`aegnc` 及完整 Spectre 依赖、FFmpeg/FFprobe、原生模块、递归运行时依赖、原始许可证与专利声明，以及从发布输出整体复制的 `i18n/` 语言资源目录。导出库、worker 和 native export 必须来自同一配置，包含匹配的 ABI 契约指纹；只替换其中一个文件可能导致合同校验失败。

Spectre 的固定版本上游许可证和包声明保存在 `scripts/publish/licenses/`；升级 `Directory.Packages.props` 中的包版本时一同更新。

发布包还包含自包含的 `aegn-mcp`（含 ASP.NET Core 运行时）和 CPU 版 `tools/whisper-cli`。Apple 芯片 Mac 包内附 `tools/whisper-cli-metal`，Windows x64 包内附 `tools/whisper-cli-vulkan.exe`。构建 Windows 加速程序需要 Visual Studio 2022 x64 C++ 工具链和 LunarG x64 Vulkan SDK 1.4.350.0。自定义 SDK 安装位置时，设置 `VULKAN_SDK`。加速程序运行时使用用户显卡驱动提供的 Vulkan 运行时。发布清单 schema 3 记录程序、版本和文件哈希。桌面应用启动时拉起 MCP 后台进程，Whisper 模型由用户在语音分析设置中按需安装。

Apple 芯片版还会构建 `tools/whisper-cli-coreml`，并关闭编码器内部的静默回退。Windows x64 可额外打包两个 Whisper 程序。Intel 版将 `AEGINEXT_WHISPER_OPENVINO_ROOT` 设为 OpenVINO SDK 根目录或解压后的 Windows x64 OpenVINO wheel 根目录。AMD 版将 `AEGINEXT_WHISPER_FLEXMLRT_ROOT` 设为包含 `share/cmake/FlexmlRT` 的 SDK 根目录。使用绝对路径、包含 `IDXCoreAdapter1` 的 Windows SDK，以及允许再分发的厂商 SDK。发布前逐项检查依赖、许可证和目标设备上的执行结果。未配置 SDK 时跳过对应程序，应用会禁用该选项。

Windows x64 包使用 `Microsoft.Windows.AI.MachineLearning` 提供的 ONNX Runtime、DirectML 和执行提供程序目录。托管绑定版本需与原生 API 匹配。sherpa 的独立运行库保留在 `tools/sherpa-onnx/` 下。Koumori 和声纹提取通过 DirectML 使用 GPU。NPU 推理需要本机已安装或随应用分发的兼容执行提供程序。模型下载只包含数据。

`publish.ps1` 和 `release.ps1` 自动检查仓库根目录的 `models/koumori/`。目录不存在或仅含 README 时跳过；存在 `manifest.json` 时，按 schema 1/2/3 校验运行文件及 SHA-256，并只复制清单、其引用的 ONNX 文件、前端/解码配置，以及 schema 2/3 的编码器原始许可证。checkpoint、README 和训练资料不进入发布包。目录已有 ONNX 或前端配置却缺少清单，或清单无效、引用文件缺失、摘要不符时，发布失败。

Windows 将模型放入 `AegiNext/models/koumori/`，macOS 放入 `AegiNext.app/Contents/MacOS/models/koumori/`。模型复制完成后再签名并生成安装包或 DMG。包含模型时，`package-manifest.json` 添加 `Koumori` 元数据，模型文件纳入完整文件哈希清单，编码器许可证随其他第三方许可收集。发布脚本不接受额外的模型来源参数。

标准发布脚本只会自动收录符合要求的 Koumori 模型。人声识别还需单独安装 Nemotron 3、CAM++ 和 SOND + SV。标准发布包不含个人声库。导入 Nemotron 3 和 SOND + SV 需要程序目录写入权限。参见[人声识别设置](subtitle-editing.md#多人对白打轴)。

构建和 clean 仍不处理模型。开发运行需手动将模型放到桌面程序输出目录下的 `models/koumori/`，也可以在自动打轴设置中选择“手动指定”，直接使用已有模型目录。未包含模型的发布包同样支持手动目录；若在发布完成后自行把模型加入 macOS `.app`，需重新签名并验证应用。

Koumori 支持 `win-x64` 与 `osx-arm64`。schema 1/2/3 分别包含 4/7/8 个运行文件；schema 3 增加 `snap-model.onnx`，自动生成与吸附共用编码器并使用独立输出图。手动部署也需保留完整运行模型包；运行时加载仍会检查模型契约与 SHA-256 摘要。新版运行库兼容三种格式，旧运行库不能加载 schema 3；回滚旧程序时也需恢复兼容的模型包。自动打轴设置默认选择“内置”；未放入内置模型时，请先补齐模型或改用手动目录再分析。macOS 版固定使用 ONNX Runtime 1.31.0，其 Apple Silicon 原生库要求 macOS 14.0 及以上；随应用部署该库时，整个应用包的最低版本也随之提高。Windows 与 macOS 的原生运行验收仍须分别执行。

Koumori `2026.12.12.1` 是本轮训练的声学候选。选出的 Whisper-small 上下文候选 `2026.12.12.1-context` 使用 schema 2 模型包，可供手动试用。在同一验证集上，上下文分支的区间 F1@50 ms 从 25.95% 升至 33.01%。此次语料包含 95 条音频，归为 93 个独立来源组，训练、验证和测试分别使用 75、9 和 11 条音频。训练集含 12,030 个已校字幕区间，已校音频覆盖约 14.83 小时。ONNX 导出通过了数值一致性和文件摘要校验。试用时，在 AegiNext 的自动打轴设置中选择“手动指定”，指向完整候选模型目录。参见 [Koumori 训练流程](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT-Koumori-Model/blob/33757ceb4c41ae143b4fada8a42f2b992e302183/README.zh-CN.md#3-分析与一键训练)。

- `media-runtime.json` 指定包内工具。
- `package-manifest.json` 记录产品版本、原始标签、渠道、发布序号、系统构建号、`IsTestPackage` 标记、RID、Git 身份/脏状态、运行时/工具版本、依赖/许可来源、实际系统要求和文件哈希。
- macOS ARM64/x64 从各自的 SDK 递归收集动态库，重写 Mach-O 依赖路径并签名，最高原生库要求决定最低系统版本；默认临时签名，公证另行处理。
- Windows 从选定的 SDK 和编译器位置收集 x64 PE 依赖。MSVC CRT 优先使用 `install-dependency.ps1` 准备的项目 SDK，并保留其原始许可和来源哈希。发布时可用 `-RuntimeDependencyDirectory` 和 `-LicenseDirectory` 为本机 Visual Studio x64 CRT 或其他自定义来源指定路径。

发布所选 FFmpeg SDK 必须提供 H.264、HEVC、VP8、VP9、SVT-AV1、AAC/Opus 及 MP4/Matroska/WebM；VP9/AV1 还需同时接受 8/10-bit。macOS 使用项目源码 SDK 的 libvpx 1.17.0、SVT-AV1 4.2.0、Opus 1.6.1，递归收集这些库与其运行时依赖；Windows 使用锁定的 Gyan 9.1 共享包。源码、哈希、配方与许可来源由依赖清单锁定，详细准备方式见[构建](building.md)。系统编译工具可来自 Homebrew/Scoop，发布的编码能力仍须来自选定 SDK。

## 安装器与图标

两种 Windows 安装器均支持当前用户和所有用户，当前用户默认安装到 `%LOCALAPPDATA%\Programs\AegiNext`。Nano Installer 还会在确认安装前显示摘要，供用户核对产品版本、安装目录、安装范围、快捷方式和可用磁盘空间。更新或卸载前请关闭应用、worker 和 CLI。重装会清理过期的自有文件，卸载会保留安装目录内的额外文件。

NSIS 和 Nano Installer 的交互向导均在欢迎页后显示仓库 [LICENSE](../../LICENSE) 中的 GNU GPLv3 全文，勾选同意后才能继续。静默安装 `/S` 和 Nano Installer 的 `--upgrade` 会跳过许可页。

首次安装时，以下两项默认关闭，可在 NSIS 的组件页或 Nano Installer 的安装选项页分别勾选。

| 选项 | 开启参数 | 关闭参数 |
|---|---|---|
| 将安装目录加入对应用户或系统的 PATH，新开终端后可运行 `aegnc` | `/AddToPath` | `/NoAddToPath` |
| 将 AegiNext 加入 `.aeginext` 工程的“打开方式”，保留原有默认应用 | `/Task=AssociateProject` | `/NoTask=AssociateProject` |

要双击工程直接启动 AegiNext，请在 Windows 中将其选为该格式的默认应用。使用同一种安装器在同一范围升级时，未指定的选项沿用上次选择。关闭选项或卸载时会移除安装器添加的相应条目，保留原有 PATH 项和其他应用的关联。

两种卸载程序均默认保留个人数据。仅 Nano Installer 提供清理选项。勾选并确认后，程序会在卸载成功后**永久删除发起卸载账户的 `%APPDATA%\AegiNext` 目录及其全部内容**，包括设置、个人库、导入的字体、预设和已下载的模型。请先核对界面显示的路径，备份需要保留的文件。静默卸载、恢复流程、以管理员身份直接启动卸载程序，或两个安装范围仍共用数据时，均保留个人数据。清理操作不会追踪该目录以外的自定义配置或工作区路径。

静默安装接受 `/S /CurrentUser` 或 `/S /AllUsers`，需要快捷方式时加 `/DesktopShortcut`，不带引号的 `/D=...` 放最后。自动同步卸载使用对应范围，且 `_?=...` 放最后。

macOS 重新生成平台图标：

```powershell
pwsh -NoProfile -File ./scripts/assets/export-app-icons.ps1 -SourcePng ./src/AegiNext.Desktop/Assets/AppIcon.Source.png
```

## 校验与搬移

```powershell
pwsh -NoProfile -File ./scripts/publish/verify-package.ps1 -PackageDirectory ./artifacts/releases/mac-local
```

校验覆盖完整文件哈希及语言包结构/编码。新包使用清单 schema 3，要求桌面、worker、CLI 与 MCP 四个入口及自包含 .NET 10 运行时，并校验发布身份与产品显示版本的一致性；历史 schema 1/2 的三段、四段数字版本包保留离线验包兼容。发布在本机直接运行包内 CLI 的帮助、版本和一次 SRT→ASS 转换。搬移整个应用包；macOS 拷贝/归档须保留签名所需的扩展属性，使用 Finder 或 `ditto`，再校验搬移后的签名。

分别在目标系统检查启动、媒体打开、可听播放、字幕编辑、实际导出/取消，以及无开发工具 PATH 的搬移运行。导出检查应使用包内 worker 与工具，至少覆盖以下不同能力：

| 检查 | 应确认的结果 |
|---|---|
| VP8、VP9、AV1 软件导出 | 实际编码器、完整帧数、可解码成片；VP9/AV1 分别检查 8/10-bit |
| CQ/CRF、VBR、CBR | 所选模式与参数回执一致；CQ 同时确认目标码率，不能以短片平均码率代替码控证据 |
| MKV、WebM、MP4 与音频 | 支持的格式组合、原音轨复制、AAC/Opus、无音频；WebM 不兼容音轨在视频编码前被拒绝 |
| PQ、HLG 与静态 HDR10 | 10-bit、色彩标签与 mastering/content-light 在最终容器中保留，字幕亮度符合参考条件 |
| 搬移后的独立运行 | 清除开发工具 PATH 后仍能启动工具并完成编码/解码，原始许可证与专利声明齐全 |
| Windows 硬件导出 | 在支持的实体显卡上检查 VP9 QSV 与 AV1 NVENC/QSV/AMF，区分初始化确认和运行时查询证据 |

SDK 软件短片与运行时闭包搬移通过后，仍需检查完整应用的导出、取消与错误反馈。Windows 虚拟机的软件输出不能证明实体 GPU 可用；macOS 没有新增 VP8/VP9/AV1 硬件编码后端。安装范围、更新、原生菜单、DPI、HDR 显示与导出面板外观需要对应实机/视觉检查，QSV 回执当前属于 `ConfiguredAndInitialized`，不标记为 `RuntimeQueried`。
