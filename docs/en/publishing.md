# Publish packages

[English](publishing.md) · [简体中文](../zh-cn/publishing.md) · [All guides](README.md)

## Create a release

Start from a full Git clone, complete the release changes, and create a commit before tagging it.

Before the first release or after the dependency locks change, follow [Building](building.md) and run `pwsh -NoProfile -File ./install-dependency.ps1`. To reuse native output, run `pwsh -NoProfile -File ./build-native.ps1` and then package with `release.ps1 -SkipBuild`.

Run on the target operating system:

```powershell
git tag rel/beta/1.2.3.1
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1
```

This builds Release and creates a DMG for the host architecture on macOS or an x64 installer on Windows. Windows uses NSIS by default. Output goes to a fresh `artifacts/releases/<RID>/<timestamp>-<ID>/` directory and is printed on success. Windows ARM64 hosts target x64.

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1 -Version 1.2.3.1 -SkipBuild
```

On Windows, `release.ps1` builds the installer automatically. Use `-Installer nsis` to select NSIS explicitly or `-Installer nano` to try Nano Installer. No separate `publish.ps1` command is needed.

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.1 -Installer nano
```

For ordinary publishing, `-Tag` must point to HEAD. When omitted, a valid release tag is selected from HEAD; distinct release identities require explicit selection. Ordinary publishing fails without a valid tag, usable Git, or complete history. Optional `-Version` must have four numeric components and match the selected tag; it validates the version instead of overriding the tag.

`-SkipBuild` reuses matching native output and still publishes the desktop app, export worker, CLI and MCP server. Use `-FfmpegRoot` or `-SdlRoot` for custom SDK paths. Output must be a new directory. Publishing does not install dependencies. The scripts build and package locally. The publisher creates commits, creates and pushes tags, and uploads GitHub Releases.

## Test packages without a tag

To test packaging before creating a release tag, pass a valid tag name to `-Tag` and add `-Force`.

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.99 -Force
```

This mode requires an explicit `-Tag` and packages the current HEAD without creating or moving Git tags. It still rejects an existing tag that points to another commit. Tag format, the `0–65534` range of each numeric component, optional four-component `-Version` matching, and complete Git history remain required.

Test packages retain manifest schema 3 and record `IsTestPackage: true`; ordinary publishing records `false`. Manifest `GitSha` and the system build number still come from the actual HEAD. Output still uses a fresh directory under `artifacts/releases/<RID>/<timestamp>-<ID>/`.

## Versions and increments

Git tags record release identity. The app and CLI display the product version; platform metadata uses a separate numeric build number:

| Git tag | App / CLI display | Channel release sequence |
|---|---|---|
| `rel/beta/1.2.3.1` | `1.2.3-beta.1` | beta sequence 1 |
| `rel/stable/1.2.3.1` | `1.2.3` | stable sequence 1 |

The fourth component does not use a `1000` threshold. The first three components and release sequence range from `0` to `65534`; historical sequence `0` remains valid. Increment the fourth component for the next release of the same base version and channel. Inspect existing sequences with:

```powershell
git tag --list 'rel/beta/1.2.3.*' --sort=-v:refname
```

For example, create a new commit on the same mainline before tagging the next beta as `rel/beta/1.2.3.2`. Use `rel/stable/1.2.3.1` for the stable release and `.2` for its next release. Every new release uses a new commit. Cross-platform builds and failed-build retries of the same commit keep the original tag.

The system build number is `git rev-list --count HEAD`, including HEAD and all its ancestors, with a maximum of `65534`. Complete commit history records this number; no counter file is needed. Builds do not create commits or write numbers back. New descendant commits on the same mainline increase the number; the same commit keeps the same number on every platform.

| Metadata | Value |
|---|---|
| `InformationalVersion`, product display version | `1.2.3-beta.1` or `1.2.3` |
| `AssemblyVersion` | `1.2.3.0` |
| Windows `FileVersion`, numeric installer version | `1.2.3.<system build number>` |
| macOS `CFBundleShortVersionString` | `1.2.3` |
| macOS `CFBundleVersion` | System build number |

Stable sequences remain in assembly metadata and the package manifest even though they are not displayed. The desktop app, worker, and CLI share one version snapshot across restore, build, and publish.

Update comparison orders the first three components, then the channel (stable is newer than every beta of the same base version), then the sequence within that channel. Stable checks only `rel/stable/`. Beta compares both channels. The website determines the channel from the tag regardless of the GitHub Latest and pre-release flags. Keep marking beta uploads as pre-releases for older clients.

Existing beta tags use sequence `0`. Use `.1` for the first beta of the same base version after migration so the old numeric updater can discover it. Old clients cannot recognize the `beta.1 → stable.1` channel promotion; after installing a release with the new updater, subsequent comparisons follow the channel rules above.

## Refresh the desktop update manifest

Publishing, editing, unpublishing or deleting a GitHub Release runs the [notification workflow](../../.github/workflows/notify-homepage.yml). It asks the [website workflow](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT-Homepage/actions/workflows/site.yml) to sync releases, rebuild the download pages and verify the [desktop update manifest](https://yohuke-no-symphony.github.io/Aegisub-NEXT-Homepage/updates/desktop.json) using the highest `rel/x.y.z` website tag. Pushing a desktop tag alone or building a test package does not refresh the website.

Set up the two repositories in this order.

1. Publish the website workflow on the website repository's `main` branch and push a website release tag containing manifest support. Check the Pages deployment and verify `schemaVersion`, `stable` and `beta` in the manifest. An empty channel is `null`.
2. Create a GitHub fine-grained personal access token with `Yohuke-no-Symphony` as resource owner. Select only `Aegisub-NEXT-Homepage` and grant **Actions → Read and write**. Wait for organization approval if required.
3. In the desktop repository, open **Settings → Secrets and variables → Actions** and add the token as a repository secret named `HOMEPAGE_ACTIONS_TOKEN`. Rotate it before expiry. The website uses its built-in `GITHUB_TOKEN` to sync releases.
4. Include the notification workflow in desktop release tags. Once it is on the desktop repository's default branch, run **Refresh desktop releases on the website** manually in Actions. A successful dispatch confirms receipt. Check the website deployment separately. To recover from a missed notification or failed run, run **Check and publish site** on `main` in the website repository.

Each desktop check starts at the fixed `github.io` address, permits one redirect to the website's manifest path, and uses HTTPS throughout. When moving the site, configure Pages, DNS and the certificate so the new domain serves the manifest directly. Automatic failures stay silent. Users can retry a manual check or open the GitHub releases page. Older clients switch to the manifest after an upgrade.

## Create a portable package

```powershell
# macOS:
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -RuntimeIdentifier osx-arm64 -Configuration Release -OutputDirectory ./artifacts/releases/mac-local
# Windows:
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -RuntimeIdentifier win-x64 -Configuration Release -FfmpegRoot C:/SDK/ffmpeg-shared -SdlRoot C:/SDK/SDL3 -OutputDirectory ./artifacts/releases/windows-local
```

Add `-CreateDmg` on macOS or `-CreateInstaller` on Windows. Run on the target OS. Windows portable builds work independently.

### Windows installer

On Windows, `release.ps1` and `publish.ps1 -CreateInstaller` use **NSIS 3.11 or later** by default. Use `-NsisPath` to specify a custom `makensis.exe`. Both packaging tools produce `AegiNext-{ProductVersion}-win-x64-setup.exe`.

#### Try Nano Installer

Use `release.ps1 -Installer nano` for a release. When calling `publish.ps1` directly, include both `-CreateInstaller` and `-Installer nano`.

```powershell
pwsh -NoProfile -File ./publish.ps1 -Tag rel/beta/1.2.3.1 -CreateInstaller -Installer nano
```

Install the Nano Installer 1.x CLI and matching Windows x64 templates from the same offline suite. They must support layout 2, protocol 2, computed expressions and uninstall actions. The scripts look for `nano-installer` on PATH unless you specify `-NanoInstallerPath`. This path requires `-Installer nano`, which cannot be combined with `-NsisPath`.

Before building the app, the scripts check the version, protocol, `layoutVersions` and `templateReady` through `nano-installer --version --json`. They then run `nano-installer validate scripts/publish/AegiNext.nsiw --syntax-only` to catch incompatible compilers even when version numbers match. If a check fails, packaging stops without switching to NSIS.

The scripts build the installer from [AegiNext.nsiw](../../scripts/publish/AegiNext.nsiw) and the validated application tree, then run `nano-installer verify`. For project signing, set `NANO_SIGN_KEY` to a P-256 private key PEM outside the release tree and retain the generated `.exe.sig.json`. Windows code signing requires both `NANO_SIGN_THUMBPRINT` and `NANO_TIMESTAMP_URL`. Before release, test migration from NSIS, subsequent upgrades and removal on an offline Windows x64 machine.

## Package contents

The complete payload includes self-contained .NET, the desktop app, `AegiNext.Export`, `aegn-exporter`, `aegnc` and its complete Spectre dependencies, FFmpeg/FFprobe, native modules, recursive runtime dependencies, original license/patent notices, and the entire `i18n/` language-resource directory copied from the publish output. The export assembly, worker, and native export library must share a configuration and matching ABI contract fingerprint. Replacing only one can fail contract validation.

Spectre's pinned upstream license and package notice are stored in `scripts/publish/licenses/`; update them together when upgrading the packages in `Directory.Packages.props`.

The package also includes the self-contained `aegn-mcp` process with the ASP.NET Core runtime and the CPU build of `tools/whisper-cli`. Apple Silicon packages include `tools/whisper-cli-metal`. Windows x64 packages include `tools/whisper-cli-vulkan.exe`. Build the Windows accelerator with the Visual Studio 2022 x64 C++ toolset and the LunarG x64 Vulkan SDK 1.4.350.0. Set `VULKAN_SDK` if the SDK is installed in a custom directory. The accelerator uses the Vulkan runtime supplied by the user's graphics driver. Package manifest schema 3 records the programs, versions, and file hashes. The desktop app starts MCP at launch. Users install the Whisper model from Speech analysis settings as needed.

Apple silicon releases also build `tools/whisper-cli-coreml` with Core ML fallback disabled. The Windows x64 build can include two additional Whisper programs. Set `AEGINEXT_WHISPER_OPENVINO_ROOT` to the OpenVINO SDK root or the unpacked Windows x64 OpenVINO wheel root for Intel. Set `AEGINEXT_WHISPER_FLEXMLRT_ROOT` to the SDK root containing `share/cmake/FlexmlRT` for AMD. Use absolute paths, a Windows SDK exposing `IDXCoreAdapter1`, and SDKs approved for redistribution. Check the dependency closure, licenses and execution on each target device before distributing. An unset SDK omits its program and disables that option.

Windows x64 packages use the ONNX Runtime, DirectML and provider catalog from `Microsoft.Windows.AI.MachineLearning`. The managed ONNX binding must match the native API. Keep the separate sherpa runtime under `tools/sherpa-onnx/`. Koumori and speaker embeddings use DirectML for GPU inference. NPU inference requires a compatible installed or bundled execution provider. Model downloads contain data only.

`publish.ps1` and `release.ps1` automatically inspect `models/koumori/` at the repository root. A missing directory or one containing only a README is skipped. When `manifest.json` is present, publishing validates the schema 1/2/3 runtime files and SHA-256 digests, then copies only the manifest, its referenced ONNX files, frontend/decoder configuration, and the original encoder license for schema 2/3. Checkpoints, READMEs, and training material are excluded. Publishing fails if ONNX or frontend files are present without a manifest, or if the manifest is invalid, a referenced file is missing, or a digest does not match.

Models are placed in `AegiNext/models/koumori/` on Windows and `AegiNext.app/Contents/MacOS/models/koumori/` on macOS, before signing the app and creating the installer or DMG. When models are included, `package-manifest.json` adds `Koumori` metadata, model files enter the complete file-hash inventory, and the encoder license is collected with other third-party notices. Publishing scripts do not accept an additional model source parameter.

The standard scripts automatically bundle only a valid Koumori package. Install Nemotron 3, CAM++ and SOND + SV separately for speaker recognition. Personal voice libraries are excluded. Importing Nemotron 3 and SOND + SV requires write access to the application directory. See [speaker recognition setup](subtitle-editing.md).

Build and clean still leave models alone. For development, copy models manually to `models/koumori/` under the desktop output directory, or select **Specify manually** in automatic timing settings to use an existing model directory. Published packages without bundled models also support a manual directory. Adding models to a macOS `.app` after publishing requires signing and verifying the application again.

Koumori supports `win-x64` and `osx-arm64`. Schemas 1/2/3 contain 4/7/8 runtime files respectively. Schema 3 adds `snap-model.onnx`: generation and snapping share one encoder while using separate output graphs. Manual deployments also require the complete runtime model package; loading still checks model contracts and SHA-256 digests. The updated runtime accepts all three schemas; older runtimes cannot load schema 3, so rolling back the application also requires a compatible model package. Automatic timing settings select **Built-in** by default. Without a bundled model, supply it before analysis or select a custom directory. On macOS, ONNX Runtime is pinned to 1.31.0. Its Apple silicon native library requires macOS 14.0 or later, which also raises the application bundle minimum when this library is shipped. Native Windows and macOS acceptance still requires testing on each target OS.

Koumori `2026.12.12.1` is the acoustic candidate for this training run. The selected Whisper-small candidate, `2026.12.12.1-context`, uses the schema 2 model package and is available for manual evaluation. On the same validation split, the contextual branch raised interval F1 at 50 ms from 25.95% to 33.01%. The corpus contains 95 recordings in 93 independent source groups, with 75 recordings for training, 9 for validation, and 11 for testing. The training split contains 12,030 reviewed subtitle intervals covering about 14.83 hours of audio. The ONNX export passed numerical parity and file hash checks. To evaluate a candidate in AegiNext, select its complete model directory under **Specify manually**. See the [Koumori training workflow](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT-Koumori-Model/blob/33757ceb4c41ae143b4fada8a42f2b992e302183/README.md#3-analyze-and-train).

- `media-runtime.json` selects package-local tools.
- `package-manifest.json` records product version, original tag, channel, release sequence, system build number, the `IsTestPackage` flag, RID, Git identity/dirty state, runtime/tool versions, dependency/license origins, actual OS requirements, and file hashes.
- macOS ARM64/x64 recursively collect dynamic libraries from their corresponding SDKs, rewrite Mach-O dependency paths, and sign the bundle. The highest native-library requirement becomes the minimum OS version. Default signing is ad-hoc; notarization is separate.
- Windows collects x64 PE dependencies from the selected SDK and compiler locations. MSVC CRT discovery prefers the project SDK prepared by `install-dependency.ps1` and retains its original notices and source hashes. When publishing, use `-RuntimeDependencyDirectory` and `-LicenseDirectory` to select a local Visual Studio x64 CRT or other custom sources.

The selected FFmpeg SDK must provide H.264, HEVC, VP8, VP9, SVT-AV1, AAC/Opus, and MP4/Matroska/WebM. VP9/AV1 must accept both 8-bit and 10-bit output. macOS uses libvpx 1.17.0, SVT-AV1 4.2.0, and Opus 1.6.1 from the project source SDK, collecting these libraries and their runtime dependencies recursively. Windows uses the pinned Gyan 9.1 shared distribution. The dependency manifest locks sources, hashes, recipes, and license origins; see [Building](building.md) for preparation. System build tools may come from Homebrew/Scoop, while shipped encoding capabilities must come from the selected SDK.

## Installers and icons

Both Windows installers support current-user and all-users installations. The current-user default is `%LOCALAPPDATA%\Programs\AegiNext`. Nano Installer also shows a summary of the version, folder, scope, shortcuts and available disk space before installation. Close the app, worker and CLI before reinstalling or uninstalling. Reinstallation removes obsolete files owned by the installer. Uninstall preserves extra files in the installation folder.

Both NSIS and Nano Installer display the full GNU GPLv3 text from the repository's [LICENSE](../../LICENSE) after the welcome page. Select the acceptance checkbox to continue. Silent installation with `/S` and Nano Installer's `--upgrade` skip this page.

Both options are off on a fresh install. Select them independently on the NSIS components page or the Nano Installer options page.

| Option | Enable | Disable |
|---|---|---|
| Add the installation folder to the user or system PATH so you can run `aegnc` in a new terminal | `/AddToPath` | `/NoAddToPath` |
| List AegiNext under **Open with** for `.aeginext` projects and keep the current default app | `/Task=AssociateProject` | `/NoTask=AssociateProject` |

To open projects in AegiNext by double-clicking, choose it as the default app for this file type in Windows. Upgrades with the same installer and scope keep the previous selection for each omitted switch. Disabling an option or uninstalling removes the corresponding entries added by the installer and preserves existing PATH entries and other apps' associations.

Both uninstallers keep personal data by default. Only Nano Installer offers a cleanup option. To permanently delete **everything in the initiating user's `%APPDATA%\AegiNext` folder**, check the cleanup option and confirm the displayed path. Back up personal libraries, imported fonts, presets and any other files you want to keep first. Cleanup also removes settings and downloaded models. It runs only after a successful uninstall. Silent uninstall, recovery, an already elevated uninstaller and installations shared across both scopes leave the profile intact. The cleanup action never follows a custom profile or workspace path outside this folder.

Silent install accepts `/S /CurrentUser` or `/S /AllUsers`; add `/DesktopShortcut` if desired and place an unquoted `/D=...` last. Synchronous automated uninstall uses the matching scope and `_?=...` last.

Regenerate platform icons on macOS:

```powershell
pwsh -NoProfile -File ./scripts/assets/export-app-icons.ps1 -SourcePng ./src/AegiNext.Desktop/Assets/AppIcon.Source.png
```

## Verify and relocate

```powershell
pwsh -NoProfile -File ./scripts/publish/verify-package.ps1 -PackageDirectory ./artifacts/releases/mac-local
```

Verification checks complete file hashes and language-pack structure/encoding. New packages use manifest schema 3, requiring desktop, worker, CLI and MCP entry points with a self-contained .NET 10 runtime, and check that release identity matches the product display version. Historical schema 1/2 packages with three- or four-component numeric versions retain offline verification support. Publishing directly runs the packaged CLI help, version, and an SRT-to-ASS conversion on the host. Move the entire package; macOS copies/archives must retain extended attributes for signing. Use Finder or `ditto`, then verify the moved bundle's signature.

On each target OS, check startup, media opening, audible playback, subtitle editing, actual export/cancel, and relocated operation without developer tools on PATH. Use the packaged worker and tools for export checks, covering at least these distinct capabilities:

| Check | Required result |
|---|---|
| VP8, VP9, AV1 software export | Actual encoder, complete frame count, decodable output; check VP9/AV1 at both 8-bit and 10-bit |
| CQ/CRF, VBR, CBR | Requested mode and parameters match the receipt; CQ also confirms target bitrate. Short-clip average bitrate is not rate-control evidence |
| MKV, WebM, MP4 and audio | Supported combinations, source-audio copy, AAC/Opus, no audio; incompatible WebM audio is rejected before video encoding |
| PQ, HLG, static HDR10 | Final-container 10-bit output, color labels, mastering/content-light, and subtitle brightness matching reference conditions |
| Relocated independent execution | Tools still start and encode/decode without developer tools on PATH; original license/patent notices remain complete |
| Windows hardware export | VP9 QSV and AV1 NVENC/QSV/AMF on compatible physical GPUs, distinguishing initialization confirmation from runtime-query evidence |

Passing SDK software clips and dependency-closure relocation still leaves complete-application export, cancellation, and error feedback to check. Software output in a Windows VM does not establish physical GPU support. macOS has no added VP8/VP9/AV1 hardware encoding backend. Installer scopes, updates, native menus, DPI, HDR display, and export-panel appearance require their corresponding runtime/visual checks. QSV currently reports `ConfiguredAndInitialized`, not `RuntimeQueried`.
