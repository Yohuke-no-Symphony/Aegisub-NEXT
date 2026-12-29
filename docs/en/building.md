# Build and run

[English](building.md) · [简体中文](../zh-cn/building.md) · [All guides](README.md)

## Set up

Run the commands from the repository root with **PowerShell 7.2+**. On macOS, set up Homebrew and Xcode or Command Line Tools. On Windows, set up Scoop and WinGet (Microsoft App Installer). System installers can require administrator authorization. The repository uses .NET SDK **10.0.401** and accepts stable patches in the same feature band. macOS builds for the host architecture. Windows ARM64 hosts target `win-x64`.

Native builds need CMake, Ninja, a compiler, the shared FFmpeg SDK, and SDL3. macOS uses Homebrew and the Apple SDK; Windows uses Scoop and x64 MinGW. Versions are defined in `ffmpeg-toolchain.json` and native dependency manifests; a CLI-only FFmpeg distribution is insufficient. Current media locks are FFmpeg 9.1 and SDL3 3.4.16.

Run the installer on first use or after dependency locks change. It prepares SDKs under `.dependencies/<RID>/<name>/<version>/`, installs missing tools, and caches pinned Whisper sources. On macOS it prepares FFmpeg, SDL3, and the HDR SDKs. On Windows it prepares the Gyan FFmpeg shared SDK, SDL3 MinGW SDK, MSVC x64 CRT, and the LunarG SDK and Visual Studio 2022 x64 C++ Build Tools used to build Vulkan Whisper. Ordinary builds use the prepared project SDKs and system tools.

On Windows, `install-dependency.ps1` defaults to `-Installer nsis` and checks for NSIS 3.11 or later. If needed, it installs `extras/nsis` through Scoop. To use an existing compiler, pass the path to `makensis.exe` with `-NsisPath`.

```powershell
pwsh -NoProfile -File ./install-dependency.ps1
pwsh -NoProfile -File ./build-native.ps1
```

To try Nano Installer, run `pwsh -NoProfile -File ./install-dependency.ps1 -Installer nano`. This skips NSIS setup and checks for Nano Installer without installing it. A missing compiler on PATH produces a warning. An invalid explicit `-NanoInstallerPath` causes an error. Pass `-Installer nano` again when [publishing](publishing.md#windows-installer).

The native build produces Release decoder, audio, and export libraries by default. On macOS it also builds HDR. The output in `artifacts/native/<RID>/Release/` can be reused by `release.ps1 -SkipBuild`. Use `-Configuration Debug` for the debug libraries, and `-RunTests` to run the corresponding native tests.

The first source build downloads and compiles dependencies; `-Jobs` controls parallelism. Archives are verified against SHA256 and cached in `.dependencies/downloads/`. Installation receipts record recipe fingerprints and file checksums. Repeated installs reuse valid SDKs and repair managed SDKs when damaged or outdated. Staging, backups, validation, and rollback protect existing SDKs; retry recovers interrupted replacements. Failed build logs and sources remain under `.dependencies/.work/`. Unmanaged SDK directories and system library installations are preserved. The entire `.dependencies/` tree is ignored by Git.

The macOS FFmpeg recipe enables x264, x265 (8/10 bit), libvpx VP8/VP9, SVT-AV1, dav1d software AV1 decoding, AAC/Opus, MP4/Matroska/WebM, and system media, TLS, compression, and character conversion support, with third-party autodetection disabled. Built-in decoders also cover formats such as ProRes, VP8/VP9, MPEG-2/4, MJPEG, and FFV1. Environment checks require a `libdav1d` decoder in the selected SDK on both platforms. Project dynamic libraries link only project dependencies and system frameworks. Publishing collects the runtime dependency closure and original license/patent notices, including dav1d, libvpx, SVT-AV1, and Opus.

Native builds and publishing check the selected SDK for libx264 8-bit, libx265 10-bit, VP8 8-bit, VP9/AV1 8/10-bit, AAC/Opus encoders, and all three muxers with the required pixel and sample formats. Run `install-dependency.ps1` to update or repair the project SDK. Custom SDKs must meet the same requirements. Validate hardware encoding on the target device.

To check the native build environment, run:

```powershell
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
```

`-CheckEnvironment` checks the SDKs and tools. Use `-ReportPath` to save a JSON report. Use `-FfmpegRoot` or `-SdlRoot` to select a custom SDK. Validation reports incompatible selections and preserves their installations.

## Launch

```powershell
dotnet run --project src/AegiNext.Desktop/AegiNext.Desktop.csproj -c Release --runtime osx-arm64 -p:AegiNextRuntimeIdentifier=osx-arm64
```

After the native build, use this command to build and launch the desktop app. Replace both RIDs with `win-x64` on Windows or `osx-x64` on Intel Macs.

For development, copy Koumori models manually to `models/koumori/` beside the executable, or select **Specify manually** in automatic timing settings and choose an existing model directory. Build and clean leave models alone; publishing automatically validates and bundles a complete runtime model package from `models/koumori/` at the repository root. See [Publishing](publishing.md) for rules and package paths.

## Debug with Rider

Open `AegiNext.sln`. Before the first Debug run or after native/ABI changes, build the matching libraries:

```powershell
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug
```

Then run `AegiNext.Desktop` in Debug. Managed builds in dotnet and Rider reuse the native output for the matching configuration. On macOS, the native Debug build stages `ffmpeg` and `ffprobe` from the selected SDK. The desktop and CLI Debug builds link them into their `tools/` directories, preserving the SDK's dynamic library layout. For ANX1001 or ANX1002, run `build-native.ps1` for the matching configuration and rebuild the managed app.

Run `build-native.ps1` with the same configuration as the desktop project. Both Debug and Release prepare CPU Whisper plus Vulkan on Windows x64 or Metal on Apple silicon. The desktop build puts the tools in `tools/`. Windows builds also restore DirectML and ONNX Runtime through NuGet for Koumori and speaker embeddings. No Rider environment overrides are needed.

If a previous build provided only CPU Whisper, rerun the native build and rebuild the desktop app. In **Settings → Speech analysis**, hover over a disabled device to see why it is unavailable. Select an installed model for each engine.

## Build options

| `build-native.ps1` option | Purpose |
|---|---|
| `-Configuration` | `Release` (default) or `Debug` |
| `-RuntimeIdentifier` | Confirm the target RID explicitly, defaulting to the target for the current host |
| `-FfmpegRoot`, `-SdlRoot` | Explicit shared SDK locations |
| `-CheckEnvironment` | Check the native build environment |
| `-RunTests` | Run the native CTest suites after building |
| `-Jobs` | Set native build parallelism |
| `-ReportPath` | Save an environment report |

FFmpeg SDK resolution: explicit root → project SDK → `FFMPEG_DIR` → package-manager prefix. SDL uses explicit root → project SDK → `SDL3_DIR` → package-manager prefix. Invalid explicit paths fail. Windows native builds stage the selected SDK's ffmpeg, ffprobe, and companion DLLs into `tools/`; managed builds copy them into the application output, so development runs need no additional PATH configuration. Development tools can be overridden with absolute `AEGINEXT_FFMPEG_PATH`/`AEGINEXT_FFPROBE_PATH` or found on PATH; complete packages use their own tools.

Native output is under `artifacts/native/<RID>/<Configuration>/`. Managed builds can use `-p:AegiNextRuntimeIdentifier=<RID>` to select matching native output and `obj/<RID>` intermediates. NuGet versions live in `Directory.Packages.props`. To build managed projects with dotnet, use `AegiNext.Product.slnf` for product projects or `AegiNext.sln` to include tests.

## Build versions

Managed builds derive their version from release tags on the current Git commit. dotnet, Rider, and PowerShell builds share the same rules. `rel/beta/1.2.3.1` produces product version `1.2.3-beta.1`; `rel/stable/1.2.3.1` produces `1.2.3`. The fourth component is an independent release sequence within each channel, recorded in the Git tag. Stable sequences are also retained in assembly metadata.

The system build number is `git rev-list --count HEAD`: the current commit and all its ancestors. Building the same commit on another platform or retrying it keeps the same number; builds do not write version files or increment a counter. The first three components and release sequence range from `0` to `65534`; the system build number must not exceed `65534`. Assembly version is fixed at `x.y.z.0`, while file version uses `x.y.z.<system build number>`.

With dotnet, use `-p:AegiNextRequestedTag=rel/beta/1.2.3.1` to select a tag pointing to HEAD. Optional `-p:AegiNextRequestedVersion=1.2.3.1` must have four numeric components and match the tag. For packaging, use the corresponding `release.ps1 -Tag` and `-Version` options.

Ordinary development builds use `0.1.0-dev` when HEAD has no valid release tag or complete Git history is unavailable. Ordinary release packaging requires a full clone and a valid release tag pointing to HEAD; select a tag explicitly when HEAD has multiple distinct release identities. Environment-only checks and native-only builds do not require a release identity. See [Publishing](publishing.md#versions-and-increments) for tag creation, selection, and release sequence increments.

## Run focused tests

Run `dotnet test Tests/AegiNext.Inference.Tests` for the platform selection rules and `dotnet test Tests/AegiNext.Koumori.Tests --filter FullyQualifiedName~KoumoriBackendTests` for execution checks. For a real speaker test, place `models/nemotron3/nemotron3-diar-step-offline.onnx`, `models/sond/sond.onnx` and `models/sond/sv.onnx` under the test assembly directory. Set `AEGINEXT_SPEAKER_TEST_WAV` to a 30-second, 16 kHz mono PCM WAV and `AEGINEXT_SPEAKER_TEST_EMBEDDING` to the CAM++ model. For joint desktop and MCP recognition tests, set `AEGINEXT_SPEAKER_TEST_KOUMORI` to a complete Koumori directory containing `manifest.json`. For CPU tests, set `AEGINEXT_SPEAKER_TEST_BACKEND` to `Cpu`. For hardware acceleration tests, set `AEGINEXT_SPEAKER_TEST_BACKEND` to `CoreML`, `Npu` or `Gpu`. Run `dotnet test Tests/AegiNext.Desktop.Tests --filter FullyQualifiedName~SpeakerVoiceRuntimeTests` to compare voice identity and verify the selected stages. A skipped hardware test does not establish support.

```powershell
pwsh -NoProfile -File ./build-native.ps1 -RunTests
dotnet test Tests/AegiNext.SubtitleFormats.Tests -c Release
dotnet test Tests/AegiNext.Cli.Tests -c Release
dotnet test Tests/AegiNext.Application.Tests -c Release
dotnet test Tests/AegiNext.Export.Tests -c Release
dotnet test Tests/AegiNext.Desktop.Ui.Tests -c Release --blame-hang-timeout 5m
dotnet test Tests/AegiNext.Core.Tests/AegiNext.Core.Tests.csproj -c Release --filter 'FullyQualifiedName~EffectScript'
```

`-RunTests` runs the native tests for the current platform. Use `dotnet test` with a project under `Tests/` and add `--filter` as needed. Independent subtitle conversion tests belong in `Tests/AegiNext.SubtitleFormats.Tests` and editor integration tests in Application. Export settings, presets, ABI, and worker contracts belong in `Tests/AegiNext.Export.Tests`. Desktop entry points and controls are covered by Desktop/Desktop.Ui tests.

Real media/device tests require matching native output and explicit switches: `AEGINEXT_RUN_DECODER_TESTS=1`, `AEGINEXT_RUN_AUDIO_TESTS=1`, and for the actual system device `AEGINEXT_RUN_SYSTEM_AUDIO_TESTS=1`, plus real tool paths. Otherwise native cases skip. See [Media](media.md).

Real export tests also require three absolute file paths in `AEGINEXT_EXPORT_WORKER_PATH`, `AEGINEXT_FFMPEG_PATH`, and `AEGINEXT_FFPROBE_PATH`. Build the native libraries and the managed export worker for the same configuration. This example runs software export checks on macOS arm64.

```powershell
$codecTestRid = 'osx-arm64'
pwsh -NoProfile -File ./build-native.ps1 -RuntimeIdentifier $codecTestRid
dotnet build src/AegiNext.ExportWorker/AegiNext.ExportWorker.csproj -c Release --runtime $codecTestRid -p:AegiNextRuntimeIdentifier=$codecTestRid
$codecTestSdk = (Resolve-Path ".dependencies/$codecTestRid/ffmpeg/9.1").Path
$toolSuffix = if ($IsWindows) { '.exe' } else { '' }
$env:AEGINEXT_EXPORT_WORKER_PATH = (Resolve-Path "src/AegiNext.ExportWorker/bin/Release/net10.0/$codecTestRid/aegn-exporter.dll").Path
$env:AEGINEXT_FFMPEG_PATH = "$codecTestSdk/bin/ffmpeg$toolSuffix"
$env:AEGINEXT_FFPROBE_PATH = "$codecTestSdk/bin/ffprobe$toolSuffix"
dotnet test Tests/AegiNext.Export.Tests/AegiNext.Export.Tests.csproj -c Release --runtime $codecTestRid -p:AegiNextRuntimeIdentifier=$codecTestRid --filter 'FullyQualifiedName~VideoRateControlExportTests'
```

Use `win-x64` on Windows or `osx-x64` on Intel Macs. Paths must identify the built worker and selected SDK. Software encoding/decoding and package relocation checks do not replace physical NVENC/QSV/AMF, audible playback, or desktop visual acceptance.

Build-script QA:

```powershell
pwsh -NoProfile -File ./scripts/test-build.ps1 -RestoreTools
pwsh -NoProfile -File ./scripts/test-build.ps1
```

The first command restores pinned QA tools to project artifacts. Headless UI and silent audio tests do not establish native appearance or audible latency. Package the result with [Publishing](publishing.md).

## Profile video export

Set `AEGINEXT_EXPORT_PROFILE=1` before starting `aegn-exporter` to write an `AEGINEXT_EXPORT_PROFILE` JSON line to stderr after a successful native export. It reports frame count, native elapsed time, decoder/download time, rendering, overlay coverage, YUV resampling, composition, encoding, and muxing. Overlay counters distinguish updates, retained revisions, active pixels, and bounded foreground color preparation. The accompanying `AEGINEXT_RENDER_PROFILE` line separates evaluation, drawing, and F32 copying, and reports copied bytes and scratch-surface allocations/reuse. The normal worker protocol remains on stdout. Without the switch, stage clocks are disabled.

Capture worker stderr directly when diagnosing performance; the desktop exporter consumes it. Measure complete export wall time separately, including worker startup and final remux. Use the same media, project snapshot, configuration, and build mode when comparing FPS. Internal resampling and composition use at most four threads per stage; GPU encoding can still be limited by CPU composition.

Export ABI 6 continues to report updated, unchanged, or empty subtitle foreground. Native export retains its F32 buffer and reuses prepared coverage for stable revisions. Consecutive updates use the scalar composition path without rebuilding coverage; the first subsequent unchanged frame prepares coverage once. Video backgrounds still pass through the same full-frame YUV resampling. Rebuild the application and worker together after an ABI change; see [Architecture](architecture.md#video-export-boundaries) for contract sizes and versions.

One-frame decode prefetch is automatic after the first frame confirms the VideoToolbox hardware backend. Software and other backends remain serial by default. Set `AEGINEXT_EXPORT_PREFETCH=0` to disable prefetch or `1` to force it for any backend; other explicit values also select serial decoding. The producer owns decoding and snapshots frame color metadata before publication. Rendering and encoding remain on the export thread. `read_ms` measures decoder service time, which may overlap later stages; `prefetch_wait_ms` measures the export thread's actual wait. Compare complete wall time rather than adding overlapping stage durations. The profiler reports the queue capacity and peak queued/in-flight frames.

On macOS, a native build with `BUILD_TESTING=ON` also creates `aeginext_export_metal_tests`. Run it with `--benchmark 8` to measure the experimental SDR Metal compositor, including uploads, synchronization, readback, and the same CPU resampling. This standalone research target does not enable GPU composition in normal exports. It reports numerical differences against the CPU oracle; any difference fails the default bit-exact activation requirement. HDR and decoder/encoder GPU-surface interoperability are outside this prototype.
