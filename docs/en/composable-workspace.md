# Workspace integration

[English](composable-workspace.md) · [简体中文](../zh-cn/composable-workspace.md) · [All guides](README.md)

## Put changes in the owning layer

Paths below are under `src/AegiNext.Desktop/`.

| Directory | Owner |
|---|---|
| `Workspace/` | One WorkbenchSession, editor/controllers, selection, drafts, and awaitable workflows |
| `Layouts/` | Dock tree, floating hosts, layout snapshots, and presets |
| `Panels/` | Feature Views and ViewModels |
| `Controls/Common/`, `Controls/Editing/`, `Editing/` | Reusable controls and field/gesture editing behavior |
| `Settings/` | Preferences, subtitle color tags, layouts and settings backups |
| `EffectLibrary/` | Resource Library window, style and script editors, character voices, encoding presets, reordering and resource exchange |
| `Views/`, `Windowing/` | Hosts, platform chrome, menus, and input coordination |
| `I18n/` | Language service, JSON packs, and live bindings |

Read the consuming panel and closest shared control before adding an API. Shared controls expose values, drafts, commands, and completion/cancel events; they do not acquire a session or depend on Dock. ViewModels contain business state rather than controls/pixels.

## Integrate a panel or control

1. Add the View/ViewModel in the feature owner and compose dependencies in Workspace.
2. Supply one fixed View per stable `WorkbenchPanelIds` entry to the layout controller; docking/hiding never recreates it.
3. Route real input through shared commands and preserve local text/IME behavior.
4. Commit valid drafts before changing editing targets; invalid raw input retains the target and Esc restores one field.
5. Give each completed gesture one transaction; cancel on capture loss or target changes. Close drains asynchronous work and disposes owned resources.

Layouts control space without owning editor, Undo, playback, or export. Current layout and named presets are independent. Persistence validates app-owned snapshots, writes atomically, and constrains restored windows to available monitors. Choosing Float again in a floating panel returns it to its previous container and position, then falls back to one remembered neighboring panel and finally the nearest saved main-window edge. These return anchors are held on the panel for the current workspace session; floating windows loaded without an anchor return to the right edge. Floating close hides panels; main close flushes layouts and drains the session.

Use `Controls/Common/PropertySection` for collapsible property categories. Its type theme in `WorkbenchTheme.axaml` supplies a compact 28-DIP header, transparent background, muted typography, and a separator matching shortcut settings. Consumers provide Header, Content, and IsExpanded; the control does not store folding preferences or commit edits.

Numeric fields use `NumericDraftInput` without spinner buttons and `NumericDragLabel` with Input bound to the field. `VectorDraftInput` supplies X/Y drag titles internally. DragStarted/DragCompleted/DragCanceled bubble from the title and carry the input identity and original/final raw text. During IsTitleDragging, consumers suppress lost-focus and immediate numeric commits. Freeze the complete business target, source, and time at start; commit once on completion and cancel before replacing a draft or globally submitting unfinished gestures. Personal preset editors retain their existing Save/Apply boundary. Invalid raw text cannot start a drag, and cancellation restores the exact original text.

Font fields share `FontFamilyPicker`: the current family stays first, multiple variants use a submenu, and a single variant commits directly. Menu matching ignores optional PostScript metadata while committed selections retain the complete font identity. Popup input belongs to its panel through both visual and logical ancestry.

Hosts inject `IFontNamePreviewProvider` from the shared font service. `Controls/Media/FontNamePreviewPresenter` requests visible names and owns its bitmap; detach cancels its waiter and rejects stale results. Rendering opens the exact font face or named variable instance and returns a theme-independent Alpha8 mask. `DesktopApplicationContext` owns the bounded preview cache under `PreferencesStore.DirectoryPath/caches/fonts/v1`, keyed by font content and instance, name, size, and DPI; controls never access disk or create their own cache.

## Window appearance and input

Reuse shared typography, spacing, panel corners, and chrome. Layout owns outer frames; panels avoid duplicate borders. Register floating/settings hosts for the same menu/shortcut policy.

macOS defaults to system menus; window-menu mode shows menus on the main workbench. Windows chrome integrates native caption actions and resizing. Theme/shortcut refreshes preserve command identity; language regrouping waits for safe menu lifecycle points.

## Resource library storage and sharing

`EffectLibrary/` manages styles, scripts, characters and encoding presets in one nonmodal window. Open it from the welcome screen without a project, or choose **Edit → Resource Library** in the workbench. The application context owns one shared `EffectLibraryRepository`. Workbench workflows apply explicitly selected resources to a project or the Encoding panel.

The repository keeps the existing `effect-library/` directory and reads v2–v7 manifests. It writes v7 for reusable blocks and selects the lowest compatible version for other resources. Since v4, encoding presets are stored as `exports/<ID>-<digest>.aegiexports`. Styles, scripts and presets use immutable files. Character WAVs use SHA-256 addresses. Each sample reference holds its own source filename, enrollment method and optional time range, even when characters share a recording. Original font files live in the sibling `fonts/` directory. Under a file lock, the repository checks the revision and atomically replaces the manifest, publishing ordered items, font mappings, sample references and a new revision together.

Dragging an entry or moving it up or down reorders the collection by stable IDs. A stale revision or failed commit preserves the committed order and editing draft. Refreshing the workbench pickers leaves the current encoding parameters intact.

Legacy single-file libraries stay in place. Users can import `export-presets.aegiexports` manually. Startup archives an unsupported v1 directory library as `effect-library.legacy-<id>/` beside the original location and starts with an empty library. Corrupt current manifests report an error. Initial migration of a separate legacy voice library validates the samples, retains its original directory, and records completion in the manifest. Failed migrations retry on next launch. The workbench, library and MCP share the committed voice snapshot.

Individual exchange files are `.aegistyles` ZIP for styles, `.aegieffect` JSON for a personal script’s ID, name and source, `.aegiblock` JSON for a reusable block, `.aegivoice` ZIP for one character and its samples, and `.aegiexports` JSON for encoding presets. UTF-8 `.aegifx` stores source and the DSL identifier. Built-in scripts export only in this format. A `.aegilibrary` ZIP preserves style timing associations and excludes preferences and repository revisions. Exports collect complete required font families by default and deduplicate files by content. Confirmed imports install fonts into `fonts/` in the user configuration directory for AegiNext only.

The export dialog's **Exclude fonts** toggle defaults to off. Enabling it records `includesFonts: false` in style and library packages, preserves the original font names and variants, and skips font catalog loading, collection, and validation. These packages must contain no font entries; import preserves existing application fonts. Packages with `includesFonts: true`, or without this field, still require complete families and reject missing or corrupt font files. Each import row owns only the fonts from its source package, including when a batch mixes exports with and without fonts.

**Import & Export → Export…** opens the shared selection dialog over a snapshot of all four saved resource types. Editor selection and draft state remain independent. Search matches names and script IDs. Category checkboxes affect only visible results. **Select all** and **Select none** affect all resources available in the current format, including hidden entries. Packages and individual files preserve personal library order. Script source export lists personal and built-in scripts. Cancelling a picker preserves the dialog state. The dialog allows retries after errors and waits for cleanup when closed.

**Get from selected clip** requires a selected subtitle clip and one saved library style. It freezes the target style ID, updates the style’s appearance from the clip, and preserves the style’s name and timing processor association. System and installed application fonts retain their names, variants, and other parameters without enumerating or recapturing system fonts; project font references preserve their original family. Exports with fonts enabled collect complete font families and reject missing source files before publishing. The overwrite operation propagates its own failure to the library window and retains the target selection on success; existing material drafts first use the save/discard/cancel flow.

Import accepts individual files and packages together. Analysis freezes validated inputs and the repository revision. New entries default to import. Duplicates and conflicts default to skip. Explicit replacement preserves the local ID and list position. The importer protects built-in identities and entries where a name and ID match different targets. At most one version from each conflict group can be selected. A revision change requires fresh analysis and confirmation. A single commit merges styles, scripts, characters, samples and encoding presets, appending new entries in source order.

| Format | Output and compatibility |
|---|---|
| `.aegilibrary` | Write v7 with reusable blocks, v6 with models or partial character selections, v5 with recording sources, v4 with encoding presets, v3 with characters or v2 for styles and scripts. Read v2–v7. |
| `.aegiblock` | v1 stores nested blocks and input bindings. |
| `.aegivoice` | Write v2 with voice sample sources or v1 without them. Read v1–v2. |
| `.aegiexports` | Individual files mode writes one v3 file per preset. Read v1–v3, including files with multiple presets. |
| `.aegisettings` | Write v6 and read v1–v6. Resource exchange stays separate. |

Effect script preview composes the unsaved source, sample text/duration, and a personal style using the application font library. The View owns transport, viewport, and presenter lifetimes; the ViewModel retains draft/input state. A dedicated worker creates, renders, and disposes one native scene, with 200 ms debounce, one pending frame, generation checks, and presentation acknowledgements. Hide pauses at the last presented position, while close clears the presenter and awaits worker disposal. Rendering uses the shared subtitle pipeline without touching project state or Undo. Parser/render errors remain local to preview; existing workbench effect cards retain their own preview sizing and behavior.

## User settings backup and migration

Export `.aegisettings` from **Settings import/export**. Version 6 contains committed preferences, subtitle color tags, the current layout, personal layout presets and MCP settings. It excludes library content, recent projects, caches and project assets. [Export your resources](workbench.md#export-resources) separately.

Import validates and previews settings before scheduling restoration at the next launch. Restoring v1–v5 bundles ignores embedded styles, scripts and encoding presets. The destination project folder stays local by default. Audio calibration applies only to a matching device chain. Missing optional color tags and MCP settings preserve the local values. A pending restore can be cancelled before restart.

`Settings/Transfer/` replaces settings files in a journaled startup transaction. Failure or interruption rolls back original bytes and retains the pending package for retry. A committed journal finishes cleanup. Older interrupted transactions recover using their original journal format. Applying an older settings bundle leaves the managed resource library intact.

## Localization

Language packs remain external UTF-8 JSON in `I18n/Languages/`, copied to application `i18n/`. Each has `LanguageName`, `LanguageID`, and string-valued `Strings`; language IDs and keys must be unique.

- C#: `Localization.Get("Key")` and `Localization.SetLanguage(...)`.
- XAML: `{Loc Key=...}` binds live through the markup extension.
- Lookup: current language → `en-US` → key.
- Discover available packs automatically; preserve system-language matching and preferences.
- Keep subtitle content, preset names, and DSL syntax as business data.

Do not add Tag/tree scanning. Pack changes need restart; publishing validates and hashes them. Portable guidance is in [controls](../../.agents/skills/aeginext-controls/SKILL.md) and [localization](../../.agents/skills/aeginext-localization/SKILL.md) skills.

## Verify integration

Run affected Desktop controller tests and Desktop.Ui Headless tests. Use actual Views, pointer/key input, and deterministic service boundaries; close every created host. Native menus, drag/docking, fullscreen, multiple monitors, DPI, and IME appearance need platform interaction checks.
