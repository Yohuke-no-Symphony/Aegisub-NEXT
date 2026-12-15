<p align="center">
  <img src="src/AegiNext.Desktop/Assets/AppIcon.png" width="112" alt="AegiNext icon" />
</p>

<h1 align="center">AegiNext</h1>

<p align="center">Modern, native cross-platform subtitle creation</p>

<p align="center">
  <a href="README.md">English</a> · <a href="README.zh-CN.md">简体中文</a>
</p>

<p align="center">
  <a href="https://aeginext.yosymph.com/">Official website</a> ·
  <a href="docs/en/quick-start.md">Quickstart</a> ·
  <a href="docs/en/README.md">English Docs</a> ·
  <a href="docs/zh-cn/README.md">中文文档</a>
</p>

AegiNext makes subtitle creation easier to learn, supports Aegisub file standards, and runs natively on macOS and Windows. Its goal is to succeed the original Aegisub after its author stopped maintaining it, carrying the subtitle creation workflow forward.

![AegiNext subtitle workbench](docs/assets/screenshot.jpg)

## Features

- **Subtitle creation**: multiple tracks, waveform and spectrogram timing, and ASS/SRT/LRC (including Enhanced LRC) import and export.
- **Local MCP integration** lets an AI assistant work directly in an open project to transcribe and translate dialogue, align the two subtitle tracks, add effects, and check the layout in preview frames. [MCP capabilities](#subtitle-editing-with-mcp).
- **ONNX smart snapping**: a local audio model predicts subtitle boundaries for clip dragging, trimming, and classic mouse timing.
- **Styles and effects**: rich text, karaoke, keyframes, motion paths, masks, and reusable scripts.
- **Modern workspace**: dockable panels, light and dark themes, English, Simplified Chinese and Japanese interfaces, and custom shortcuts.
- **Saving and export**: autosave, backup recovery, burned-in video/HDR export, and switchable subtitles embedded in MKV/MP4 without re-encoding audio or video.

## Quickstart

1. Open the app, create a project, and load media with **File → Open Video**.
2. Select a track, press **F8 / F9** to mark subtitle start and end, then enter the text.
3. Adjust its style, save with **Cmd/Ctrl + S**, and export subtitles through **Format** or video through **Encoding**.

For broad video compatibility, select **Settings → Media → Auto** decoding. macOS negotiates VideoToolbox support for the actual codec/profile, including HEVC 4:2:2/4:4:4, AV1, VP9, and ProRes 422/4444 on capable devices, while preserving source precision, chroma, and Alpha. Unsupported hardware inputs fall back to CPU. ProRes Alpha composites onto black; **GPU (strict)** requires confirmed hardware acceleration without fallback. See [media compatibility](docs/en/media.md).

Audio-only projects: use **File → Open Audio** to time subtitles against a song or other audio file. It replaces the project's media, keeps waveform/spectrogram/Koumori timing, previews subtitles on a black canvas, and disables video export. See [media](docs/en/media.md#audio-only-projects).

## Subtitle editing with MCP

The AegiNext desktop app runs a local Model Context Protocol (MCP) server. In **Settings → MCP**, detect and register ChatGPT / Codex, Claude Code, or DeepSeek Harness, then reload MCP in the client. A connected assistant can list open projects and read or edit subtitles in the selected project. Edits appear in that project's workbench, where they can be undone or saved to the `.aeginext` project file.

| Capability | Supported operations |
|---|---|
| Offline transcription | Whisper uses the local model selected in MCP settings to transcribe audio for a subtitle or a time range. It returns each segment's text and start and end times on the project timeline. |
| Timing | With Koumori enabled, the assistant can use predicted speech boundaries and the user's timing requirements to refine each subtitle's start and end. |
| Bilingual subtitles and effects | The assistant can translate each line and place the original and translation on separate tracks with matching times. Each language can have its own font size and position. Effects such as fades, slides, and letter bounces can be applied to selected subtitles. |
| Review and preview | The server provides audio or video excerpts for a subtitle or time range and captures subtitled frames for checking layout and animation. The assistant can mark lines that need another listen with color tags and list their timecodes for review. |

For client setup, the `aeginext-mcp` skill, and transcription model management, see the [workbench guide](docs/en/workbench.md#multiple-projects-and-local-mcp).

### Bilingual subtitle example
![MCP Example](docs/assets/mcp-example.gif)

[Download: MCP Example Full Video](https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/download/other%2Fmcp-example/Example.mp4)
The sample video is an unedited export from AegiNext. The subtitles are generally accurate. Harness: CodeX. Model: GPT-6.2-Sol xhigh.

```text
Use $AegiNext MCP to subtitle.

1. Add Chinese and Japanese subtitles.
2. Add effects where appropriate, especially for jokes and memes.
3. List anything you can’t make out in the final summary.
4. Put Chinese and Japanese on separate tracks, with Chinese above Japanese.
```

Copy the prompt into **Settings → MCP → Timing requirements**. [Timing requirements prompt (Chinese Markdown)](docs/en/examples/mcp-timing-requirements.md).

## ONNX smart snapping

Koumori analyzes audio locally through ONNX Runtime, predicting subtitle boundaries using timing conventions learned from corrected subtitles. Smart snapping aligns clips with model candidates as you move them or trim either edge. It also works with classic Aegisub mouse timing.

1. In **Settings → Speech analysis**, select **Enable the local timing model** and use an available built-in model or manually specify a complete model directory.
2. Open media with an audio track and let background analysis prepare snap candidates. Follow progress or cancel in the task center while continuing to edit.
3. Enable **Smart snapping**, the magic-wand button in the timeline toolbar, then drag a subtitle clip or either edge.

Starts snap to model starts, and ends snap to model ends. The maximum snap distance defaults to **250 ms** and is adjustable in automatic timing settings; snapping is also limited to **8 pixels** on the timeline. Hold **Alt** to temporarily disable snapping. See [subtitle editing](docs/en/subtitle-editing.md#timeline-clip-timing) for more timeline controls.

![ONNX smart snapping demo: dragging subtitle edges over the spectrogram to align with model-predicted boundaries](docs/assets/onnx-snapping.gif)

## Aegisub compatibility

The following classic Aegisub audition shortcuts and mouse timing controls are supported. Check **Settings → Shortcuts** for your current key bindings.

| Default key / mouse | Action |
|---|---|
| Q | Audition a short range before the subtitle starts |
| W | Audition a short range after the subtitle ends |
| E | Audition a short range from the subtitle's start |
| R | Audition the whole subtitle |
| Left click in the timeline body | Set the primary selected subtitle's start at the clicked time |
| Right click in the timeline body | Set the primary selected subtitle's end at the clicked time |

Q/W/E/R work with Timeline or a subtitle row focused, outside text editing. Short ranges default to **500 ms**, configurable in **Settings → Preview**.

For mouse timing, select a subtitle and enable **Classic Aegisub timing** using the mouse icon at the timeline's bottom left; it is off by default. While enabled, left and right clicks in the body edit the primary selected subtitle without changing selection. Turn it off to restore normal selection, dragging, and clip context menus. See the [shortcut guide](docs/en/quick-start.md#classic-aegisub-controls).

## Subtitle and project formats

| Format | Preserved content | Access |
|---|---|---|
| ASS (`.ass`) | Base/local styles, left/right/vertical margins, karaoke, static positioning, and supported masks | Format → Aegisub → Import / Export |
| SRT (`.srt`) | Subtitle text and start/end times | Format → SRT → Import / Export |
| LRC / Enhanced LRC (`.lrc`) | Line timing; Enhanced LRC adds per-word karaoke timing | Format → LRC → Import / Export / Export Enhanced LRC |
| AegiNext project (`.aeginext`) | Project data, tracks, styles, effects, and media references | File → Open Project / Save / Save As |

Imports create independent tracks; overlapping cues keep their times on additional tracks. Exports include all subtitle tracks. Save an `.aeginext` project to continue editing.

Supported ASS `\move`, `\fad`, and `\fade` animation converts to editable native tracks. Unsupported tags or animation require confirmation before import conversion. SRT export reports loss of rich styling, karaoke, masks, and animation. See [subtitle import and export](docs/en/subtitle-editing.md#import-and-export) for the full supported scope.

`aegnc` ships with the application to convert ASS/SRT/LRC/project subtitles and export project video, with interactive wizards and script options. See the [command-line guide](docs/en/cli.md).

## Run from source

Run these commands from the repository root with PowerShell 7.2+. See [Building](docs/en/building.md) for the system prerequisites.

### Install dependencies

Prepare the locked SDKs in `.dependencies/` and install missing build and packaging tools.

```powershell
pwsh -NoProfile -File ./install-dependency.ps1
```

### Build native modules

```powershell
pwsh -NoProfile -File ./build-native.ps1
```

### Release

```powershell
pwsh -NoProfile -File ./release.ps1 -SkipBuild
```

On a tagged release commit, `-SkipBuild` reuses the Release native libraries from the previous step. Run on the target OS to create a macOS DMG or a Windows installer under `artifacts/releases/`. Windows uses NSIS by default (`-Installer nsis`). To try Nano Installer, add `-Installer nano` to the release command.

See [Building](docs/en/building.md) for setup, launching, and debugging, or [Publishing](docs/en/publishing.md) for packaging.

## License

GPLv3.
