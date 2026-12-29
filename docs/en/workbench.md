# Workbench

[English](workbench.md) · [简体中文](../zh-cn/workbench.md) · [All guides](README.md)

## Panels and layouts

The **Standard** layout puts Video preview above Drawing on the left. The center column opens on **Subtitles**. Use the tab at the bottom to switch to **Subtitle details**. On the right, **Styles** shares a tab bar with Effects, Effect presets, Masks, Encoding, and Project assets. **Timeline** spans the bottom of the window and shares its space with **Log**.

On first launch, the subtitle list hides the timing columns. Use **Show start and end times** and **Show duration** on the list toolbar to reveal them independently. AegiNext remembers these choices even when you restore the default layout.

Drag a panel heading to dock, split, group tabs, or float. Use **View** to reopen hidden panels and **Layout** to switch between built-in and personal presets. Choose **Layout → Restore default layout** to return to Standard. The current layout saves automatically. Named presets change only when you save them explicitly.

## Tracks and navigation

- Click a track heading or empty track area to select the destination for new subtitles and timing. Track context menus create, rename, reorder, and delete empty tracks.
- Drag a clip to move it; drag an edge to trim, or Ctrl + edge to stretch its content time. Same-track overlaps reject the edit.
- **Snap** aligns with other clip boundaries; **Step** aligns with ruler divisions. Alt temporarily bypasses both. Without Step, dragging uses millisecond precision.
- Wheel scrolls tracks, Shift + wheel pans, and Cmd/Ctrl + wheel zooms around the pointer. Touchpads support pinch and horizontal scrolling. The minimap changes the viewport without seeking playback.
- With Timeline focused, **Cmd/Ctrl + C/V** copies clips and pastes at the pointer. Multi-track copies retain their spacing relative to the track selected when copied; missing destination tracks or collisions reject the whole paste.
- Expanding a track shows each clip's manual animation blocks and attached effect instances. Manual blocks expand to show keyframes and curves; instance blocks select their parameters and support horizontal movement and trimming. Drag any effect block vertically to reorder its individual row within that clip. Initial movement locks the drag direction; keyframes and folding buttons keep their own actions. Rows form a unified effect stack evaluated from bottom to top; moving manual rows across script instances can change the result. The order saves with the project and supports Undo. Track collapse and individual block expansion save with the project, including autosave, without entering content Undo. The left toolbar expands or collapses all tracks while retaining individual block states.
- The **S** button in a subtitle track heading shows only that track in the timeline. Toggle it off, or select another track in the subtitle list, to show all tracks again.

Subtitle list selection centers the primary clip without changing zoom. Enter commits the current text and advances; at the last row, it can create the next cue from that row's end to the playhead. Shift + Enter inserts a newline. Invalid inputs and IME confirmation retain editing focus.

## Playback and timing

Space plays/pauses outside text inputs. F8 creates a new timing segment; F9 finishes that valid segment. Seeking, selection changes, or other editing can invalidate it.

Classic Aegisub audition keys target the primary selected subtitle: **Q** plays a short range before its start, **W** a short range after its end, **E** a short range from its start, and **R** the whole subtitle. A separate *Play subtitle ending* command plays the last short range before its end (same duration, stops at the end); it has no default key, assign one in **Settings → Shortcuts**. Timeline or a subtitle row must have focus; text inputs keep normal typing. Short ranges default to 500 ms, configurable in **Settings → Playback & preview**. Ranges stay within media boundaries, and E also stops at the subtitle's end.

Right-click a subtitle in the list or timeline and open **Actions** to access all five audition commands. To audition one clip in a timeline selection, right-click that selected clip. The menu plays that subtitle and preserves the selection.

Classic mouse timing is off by default. Select a subtitle, then enable **Classic Aegisub timing** using the mouse icon at the timeline's bottom left. In the timeline body, **left click** sets the primary selected subtitle's start and **right click** sets its end at the clicked time. These clicks keep the primary selection; track headings and the top ruler retain their normal behavior. Turn the toggle off to restore normal selection, dragging, and clip context menus. See the [Quickstart control table](quick-start.md#classic-aegisub-controls).

Right-clicking an effect keyframe or curve still opens its effect menu while classic mouse timing is enabled.

Preview qualities are Low 320p, Smooth 540p (default), Standard 720p, and High 1080p. Scrubbing temporarily caps quality at 540p without exceeding the chosen level; release restores it. Small videos are not enlarged, and export is independent.

In **Settings → Playback & preview**, choose Auto, CPU or GPU decoding and check the active decoder and audio device. AegiNext saves extra audio delay per output device. A positive value means the sound arrives later. Timing pauses if the device clock is lost and resumes when it recovers.

## Styles, animation, and masks

Set font, size, line height, fill, stroke, shadow color/offset/blur, and alignment in Styles, including its floating window. Text sizes to its content. Position uses normalized Anchor/Pivot and pixel Offset; preset clicks preserve position, Shift also changes Pivot, and Alt also clears Offset. **Restore Automatic Position** clears manual positioning and position/path animation while preserving other effects.

Click the eyedropper at the right of a color field to open **Choose color**. Pick a hue and saturation on the wheel and adjust brightness with the slider on the right. R, G, B, A and HEX update together. You can also enter channel values from 0 to 255 or type a hex color. Where transparency is supported, use the bottom slider or enter `#RRGGBBAA`. The last two digits set opacity. A six-digit `#RRGGBB` color is fully opaque.

Pick one of the 40 **Quick colors** or reuse a color from **Recently used** or **Saved colors**. **Confirm** applies the color and adds it to **Recently used**. This row holds up to 10 distinct colors. **Cancel** or Esc keeps the original value. **Saved colors** has two rows of 10 slots. Click **+** to save the current color immediately. Click a saved color to use it or right-click to replace it or clear the slot. Saved and recent colors are shared across projects on this device. Changes to saved slots persist even if you cancel the dialog.

**Mask placement** in Masks and Effects shares anchor presets, a placement diagram, and Anchor/Pivot/Offset inputs. Anchor is relative to the project canvas; Pivot is relative to the mask's local reference frame captured at creation. Zero selects the left/top edge and one the right/bottom edge; pivots can also lie outside the frame. Node editing and morph animation do not recalculate it. Preset clicks preserve placement, Shift also sets Pivot, and Alt clears pixel Offset. Direct Pivot edits compensate Offset to preserve the current editing frame; frames with different rotation or scale can change. Static placement is separate from **Mask translation** animation, and placement edits retain existing tracks. Both panels share unfinished input; Esc restores only the current field.

Assign a style preset from a track context menu. On a nonempty track, choose whether to update existing clips or only its default for new clips. The project stores a style-parameter snapshot, so later preset edits do not rewrite the project; fonts still come from the shared application library or the system. Manage reusable materials in **Edit → Resource Library → Style Library**; exported style packages include the required fonts by default.

**Resource Library → Style Library** shows the same editable sample in two previews. The top preview shows subtitle placement in the frame. The lower preview centers and enlarges the text. In either preview, zoom with Cmd/Ctrl + wheel or drag to pan. Each view is independent. Style, script, export, and layout libraries support selecting multiple personal presets and confirming their deletion.

Select a clip to edit Effects, or a keyframe to seek and edit its value/interpolation. Drag Preview text, motion-path nodes, or mask handles for visual editing. Motion-path curves and handles also remain visible and draggable in the preview letterbox. In motion-path and vector-mask editing, Shift + left-click a curve to insert a node, or Ctrl + left-click an anchor to delete it; motion paths retain at least two endpoints. Insertion preserves the curve shape, while motion-path playback continues to use its existing progress mapping across segments. Node morph animation locks mask topology until those tracks are cleared. See [Subtitle editing](subtitle-editing.md) and [Effect scripts](effect-dsl.md).

The clip context menu clears all animation tracks from selected clips. Right-click an effect block, keyframe, or curve to clear that block's animation, including its keyframes and ordered transforms. A keyframe's menu also deletes that individual keyframe. Clearing preserves static styles, base placement, masks, motion paths, and karaoke, and forms one undo operation.

Valid numeric/color drafts preview immediately and commit on Enter or blur; invalid text remains editable. Esc restores the current field. A completed gesture or committed edit forms one undo operation.

Numeric inputs use editable text without spinner buttons. Hold a numeric field's heading and drag horizontally to adjust its draft; vector fields use their X/Y headings. Release commits once. Esc, capture loss, or changing the editing target cancels the gesture and restores its original text. Invalid text does not start a drag. Collapsible property groups use the shared compact `PropertySection` control with subdued headings and a separator matching shortcut settings.

The Effects panel uses collapsible property tables for clip, transform, typography, fill, stroke, shadow, composite, path, and animation categories, using existing workbench styles and draft controls. The separate Effect presets panel previews templates with their source defaults and adds independent instances. Select an attached instance in Timeline to edit its parameters in Effects; select the parent clip for manual properties. Rows expose the current value, animation toggle, add-keyframe action, and reset action. **Reset position** sits at the right of the text-range actions. Detailed keyframe editing remains in the panel; timing and curves use the main timeline.

Select text in Subtitle Details, then create an animation range in Effects. The scope selector switches between the whole subtitle and text ranges; the state selector switches normal, active, and inactive appearance. Ranges can be deleted or reordered. Active/inactive states edit painting properties and share normal font-size, spacing, and transform geometry. Disabling animation clears only the complete target. Range identities follow text editing, splitting, and duplication.

For a Normal text range, Position edits its local pixel offset; Scale and Rotation also act on its laid-out geometry while preserving occupancy. Whole-subtitle Position moves the layer. **Add effect** creates an independent source snapshot, parameter set, and time range. Select its Timeline block to edit it, disable it, restore parameter defaults, or remove it. Drag instance blocks vertically to change their relative evaluation order; select the parent clip to return to manual animation. Letter bounce/pulse and custom version-3 scripts generate temporary groups from the current text; they do not create editable manual tracks or text ranges. See [Effect scripts](effect-dsl.md#grouped-text).

Category folding is a personal preference and creates no project undo entry. Folding or refreshing theme/language does not submit drafts. Invalid input keeps its raw text and opens its category when validation fails. Scope/state/property changes handle the current draft first; deferred commits retain the complete target that originally owned the draft.

### 3D rotation and perspective

Subtitles, images, and shapes can rotate as flat planes. In **Effects → Transform**, the Rotation Vector3 shows **X**, **Y**, and **Z** in degrees. The axes share one track and keyframe times, just like Position Vector2; each component's value and interpolation curve can be edited separately. **Perspective distance** is measured in project pixels and defaults to 312.5. A smaller positive distance increases perspective; it does not change the project's output resolution. Angles keep complete turns: an animation from 0° to 720° makes two turns.

After selecting a keyframe, choose All or X/Y/Z in the curve component selector, then set the interpolation type and power exponent. Vector2 offers All or X/Y, and colors offer R/G/B/A; changing one component's curve preserves the others. Compact numeric inputs clip long decimal displays while retaining the full original value for editing and saving.

1. Select a Clip. To edit a text group, select its animation range in Effects first.
2. In **Drawing tools**, choose **3D transform**. Drag the red **X** handle vertically, the green **Y** handle horizontally, or the blue **Z** handle around the pivot. Hold Shift to snap rotations to 15°.
3. Drag the gold **D** handle horizontally to adjust perspective distance. Moving right increases the distance; moving left strengthens perspective.
4. Release to commit one Undo operation. Esc, capture loss, or changing the target discards the temporary edit. Enable the corresponding property's animation or select a keyframe in Effects to edit its value with the same handles.

The tool uses the selected range's Normal geometry even when Active or Inactive appearance is selected. The Select/Move tool continues to edit the whole layer. Imported ordered ASS rotation transforms can be edited by operation in Effects; clear that rotation track before direct handle editing. Perspective distance and other ranges have their own tracks.

Anchor chooses the canvas position; Pivot chooses the local rotation center. Changing Pivot preserves the projected picture at the current editing frame through native compensation, retaining existing tracks. Other frames may change because they use different rotations or scales. ASS `\org` is converted into this native anchor/pivot model at import/export; it is not a separate absolute-origin setting. Use `.aeginext` to preserve adjustable perspective, compensation, and nested range transforms. ASS exchange reports the combinations it cannot represent.

## Manage and share resources

Open the **Resource Library** from the welcome screen or choose **Edit → Resource Library** in the workbench. The title bar contains tabs for **Style Library**, **Effect Scripts**, **Character Voice Library**, **Encoding Presets**, and **Import & Export**. Tabs are centered. When space is tight, they move to the left and show only icons. Hover for names. Style, script and encoding preset actions appear on the right of the title bar. Voice actions appear in the selected character’s details. You can keep this window open alongside a project or use it without one.

Choose **Add** at the bottom of the list, enter a name and confirm. The library saves the initial entry, scrolls to it and selects it. Choose **Save** for subsequent edits to styles, personal scripts and encoding presets. When switching entries or tabs or closing a draft, choose whether to save, discard or cancel. Cancelling keeps your selection and edits. The **More actions** menu and the context menu offer actions such as duplicate and delete where available.

Search the current tab by name or drag the divider to resize the list. Clear the search to reorder entries. Drag a handle to the insertion line, or choose **Move up** or **Move down** in the context menu. Lists with multiple selection move the selected entries together in their original order. Press Esc to cancel a drag. Saving the order refreshes the corresponding workbench picker and leaves your project and Undo history intact. Built-in scripts have a fixed order. Voice samples stay in recording order.

Select a subtitle clip and one saved library style to enable **Get from selected clip**. This updates the selected style’s appearance from the clip and keeps the style’s name and timing processor association. If the style has unsaved changes, choose whether to save, discard, or cancel first. System font names and variants are retained. Exports with fonts enabled check and package the complete font family. Project font assets retain their original files.

Use **Effect Scripts → My scripts** to edit, validate and save your scripts. The **Built-in** tab lets you read the source and preview the effect. Drag the divider to the right of the editor to resize the preview. Preview the current draft with different text, durations, styles and parameters, then play, loop or scrub through it. See [Preview a draft](effect-dsl.md#preview-a-draft).

In **Character Voice Library**, select a character. The counts beside **Voice samples** and **Models** show how many recordings and model versions the character has. Open **Voice samples** and choose **Add sample** at the top right of the character’s details to add clear solo speech from a file, playback range or solo utterance. The library stores its own copy of the recording for reuse across projects. Each row shows the original filename, waveform and duration. Ranges and solo utterances also show the start and end of the saved excerpt. Older recordings without this information show **Unknown source**.

Press Play on the left to listen. The waveform highlights the part already played and marks the current position. Click the waveform to play from that position. Press Stop to end playback. Open **···** on the right to see the full source and date added or choose **Delete voice sample**. Deleting the last sample keeps the character and its trained models.

Open **Models** to check the current voiceprint extractor and its installation status. Click the extractor name to manage models. Choose **Download required files** or import the CAM++ weights from your computer. Training requires only the selected extractor. Choose **Train model…**, audition the recordings, select at least one valid sample and start training. You can close the library and reopen it to check progress. If extraction fails, review the listed samples and adjust the selection.

Click a version number to see model details. **Consistency** measures how closely the training samples match each other. A dash (—) appears for a single sample. If an older version is incompatible, train a new version from your original recordings with CAM++ and apply it. The extractor applies to all characters. If an applied version is incompatible with the current extractor, it appears as **Paused** and recognition skips that character.

Training and importing keep existing versions. Choose **Apply** to use a version in the next analysis. Each character can have one applied version. Apply an earlier version to roll back, or choose **Unapply** to use the current samples. After adding or deleting samples, train and apply a new version to include those changes. Deleting the applied version clears the selection. Deleting a character removes both samples and models.

Choose **Actions → Rename character** to edit the name. Click the color dot beside the name or choose **Actions → Change character color…** to edit the color. Character colors are opaque. Existing projects keep their own speaker colors.

Use **Encoding Presets** to save video encoding, quality, bitrate and audio settings or capture the current panel parameters. To apply a preset, select it in the **Encoding** panel. See [Manage encoding presets](export.md#manage-encoding-presets).

### Export resources

Choose **Export…** on **Import & Export**. The dialog lists your personal resources as saved when it opened, with nothing selected. To share draft edits, save them before opening the dialog. Choose a category on the left to browse styles, effect scripts, effect blocks, characters or encoding presets. The right pane shows only that category. Switching categories keeps your selections.

In **Voices**, expand a character to select individual samples and model versions. Characters without samples or models are marked **Profile only**. Selecting one exports the character profile as a single item. Use the start and end times to distinguish samples with the same filename. When the ranges are identical or missing, use the sample numbers. Exporting directly from a sample or model’s actions menu brings that item into view and selects it.

Use the search field at the top to find names or script IDs across categories. If the current category has no matches, the dialog switches to one with results. A match on a character’s name keeps that character expanded or collapsed as before. A match on a sample or model version temporarily expands the character and the relevant group.

During a search, the counts beside each category show selected matches / total matches. The checkboxes for a category, character, **Voice samples** or **Models** affect only matches in that group. The toolbar buttons **Select all categories** and **Clear all categories** still affect all resources available in the current format, including items hidden by the search. The × in the search field clears only the query.

Choose **Selected items** on the left to temporarily clear the search and review everything you checked. Clear an item’s checkbox to remove it from this export. Choose **Selected items** again or select a category on the left to restore your original search.

Model-only exports contain the character profile and voiceprints used for recognition. They omit recordings, recording sources, extractor weights, caches and the local version selection. Share voiceprints only with people you trust. Recipients need the matching voiceprint extractor. After importing, select the version in **Character Voice Library → Models** and choose **Apply**.

The default **Library package (.aegilibrary)** stores the selected resources in library order. Packages with reusable blocks use v7. Otherwise, packages with models or partial character selections use v6, and the equivalent individual voice files use v3. Full sample-only exports with recording sources use v5 and v2 respectively. Other packages use v4 if they include encoding presets, v3 if they include characters, or v2 for styles and scripts alone.

When sharing samples, the export includes the original filename and any recorded time range. Local folders stay private. Recipients need a client that supports the package version.

**Individual files** writes one file per resource. Each style uses `.aegistyles`, each script `.aegieffect`, each reusable block `.aegiblock`, each character with the selected samples and versions `.aegivoice`, and each preset `.aegiexports`. A character with no recordings or models exports as a profile alone. Choose **Export selected**. Select a file for a package or a single item, or a folder for several individual files.

Style exports include the complete font family by default, including its weights and italics. Enable **Exclude fonts** to export only style parameters while retaining font names and variants; this also works when source fonts are unavailable. The option applies to individual style files and library packages, when you select a style. The destination computer must provide the required fonts; importing a package without fonts leaves its installed fonts unchanged.

When fonts are included, import installs them for AegiNext only, and they remain available after restarting. Importing the same family again replaces its application version for every style using it. Deleting a style does not uninstall fonts. The new style format does not support legacy files.

To share source code, choose **Script source (.aegifx)** before checking any items or when only scripts are checked. You can then select personal and built-in scripts. Switching back to a package or individual files keeps only personal scripts checked. Cancelling the destination picker retains your search, selection and format. You can retry in the dialog after an error.

### Import resources

On **Import & Export**, choose **Choose files or packages** to combine individual files and packages. ASS files contribute only styles. Scroll through the preview to review each row. The count, **Cancel** and **Confirm import** stay at the bottom of the window.

New entries default to **Import**. Identical and conflicting entries default to **Skip**. Choosing **Replace** keeps the local ID and list position. Choose at most one version from each conflict group.

Characters match by ID, so names can repeat. Import complementary packages together to merge new samples and versions. By default, the merge keeps local names, colors, applied versions and resources omitted from the package. You can also update the name and color. The merge skips duplicate samples and versions. If a version ID refers to different content, choose **Import as new version** to keep both. Replacing a character from a legacy package updates the profile and all samples while retaining local models.

After confirmation, the library appends new entries in source order. If the library changed during preview, review the updated results and confirm again. If validation or saving fails for any entry, the entire batch leaves the library unchanged.

## Save and recover

Settings → Projects sets the workspace root, initially `Documents/AegiNext/Workspace`. Creating `Example` makes `Example/Example.aeginext` and `Example/backup/`; an existing target directory rejects creation.

Autosave and backups are independently enabled by default: autosave every 2 minutes, backup every 5 minutes, retaining 20 copies. They save committed state without committing drafts or changing Undo. A title dot indicates unsaved changes.

To recover, close the project, copy `backup/Example-yyyyMMdd-HHmmssfff.aeginext` into the project root, and open that copy. Keep media and managed resources alongside the project; backups do not duplicate them.

Videos inside the project directory use relative references; external videos stay absolute and are never copied. Save As reclassifies references and relocates managed resources. Move the whole directory to retain relative references. Storage compatibility is described in [Architecture](architecture.md).

## Preferences and logs

**Settings → General** brings together appearance, language, menu position, background task limits and updates. **Timeline** controls the drag offset, timecode hints, when they appear and whether waveforms and spectrograms use separate tracks. Turning off timecodes preserves their timing preference. **Shortcuts** records a key combination. Esc cancels and clearing the binding disables it.

Open **Settings → User data** to see the total size of the current user data folder. The colored bar and the list below it show each category’s size and share of the total. Choose **Open folder** to browse the files in your file manager or **Refresh** to recalculate the sizes.

Under **Rebuildable cache**, check the size and entry count for font name previews and speaker embeddings. Clear one cache or both. Review the estimate, confirm and check how much space was freed. Analysis and training rebuild embeddings as needed. **Resource library** includes recordings and character models. **Speech models** includes extractor weights. Clearing caches preserves these resources, personal fonts, backups and each project’s audio analysis cache.

In Settings, open **Import/export** and choose **Back up personal settings**. New `.aegisettings` v6 files store preferences, layouts, subtitle color tags and MCP settings. Restoring v1–v5 bundles recovers available settings and ignores embedded styles, scripts and encoding presets. Confirm the restore to apply it on next launch, or cancel it before restarting. [Export your resources](#export-resources) separately for a complete backup.

**Settings → Colors** opens with the current theme selected. Use the **Light** and **Dark** tabs to set the accent, interface, audio graph, and timeline colors independently. Switching tabs updates the audio graph preview and leaves the application theme unchanged.

Under **Interface colors**, use **Collapsible group background** to set the background of groups in panels such as Styles and Effects. The header and expanded content share one background. Collapsing the group leaves only the header visible.

Enter a hex value or use the eyedropper. Changes apply immediately to windows using that theme. Click **Restore default colors**, check the theme in the dialog, then choose **Restore defaults** to reset only the selected tab. Choose **Cancel** or close the dialog to keep your custom colors and unfinished edits.

When you upgrade, the active theme keeps previously shared custom colors and the other theme uses its defaults for those colors. Both themes keep their existing interface colors.

Log supports filtering, copying, and clearing up to 2,000 session records. Errors mark View without stealing focus; records are not retained after restart.

For debugging or bug reports, set the environment variable `AEGINEXT_DEBUG_LOG` to a file path (or `1` for `%APPDATA%\AegiNext\logs\debug.log`) before starting the app. Every Log record with its full stack trace, unhandled exceptions, and Avalonia warnings (such as binding errors) are then appended to that file, so tools and agents can read it. Unset, nothing is written.

## Multiple projects and local MCP

When opening a different project from an editor window, choose **Open in This Window**, **Open in a New Window**, or **Cancel**. Opening the same project file brings its existing window to the foreground.

1. In **Settings → MCP**, check the service status and copy the address. The default is `http://127.0.0.1:17865/mcp`. Edit **Timing requirements** in Markdown below the client list. Changes save automatically. Drag the bottom handle to resize the editor. Clients call `get_timing_requirements` before timing subtitles and again after the requirements change.
2. Choose **Scan for clients** in **Local clients**. Expand the collapsed group to see undetected clients. Choose **Register** for ChatGPT / Codex, Claude Code, DeepSeek Harness, Google Antigravity or WorkBuddy, then reload MCP in that client. Registered clients can read and edit open projects. Choose **Update** after a port change. To revoke access, open the row’s additional actions menu.
3. Select **Install Skill** on your client's row to install `aeginext-mcp` in that client's user skills directory. Codex defaults to `~/.codex/skills` and follows `CODEX_HOME` when set. The row shows **Skill installed** when the bundled version is present. If you see **Update Skill**, select it and review the path before choosing **Replace**. Start a new session in the client and ask your assistant to use `aeginext-mcp`.
4. Ask your assistant to list open projects first, then specify the project and subtitle. It can extract audio or video, inspect timestamped frames, read ONNX timing boundaries, or edit timing, subtitles, tracks, styles, and effects. Changes appear in the selected window and can be undone in the workbench.
5. For speech-to-text tasks, open **Settings → Speech analysis → Manage models… → Whisper transcription**. On **Available**, choose a model to **Download**, or **Import** a compatible whisper.cpp GGML model file. Enable **Show all models** to see additional variants. On **Installed**, select **Use model** to activate a model or choose its uninstall action.

### Local inference devices

In **Settings → Speech analysis**, choose a device for each engine. The **Koumori** setting covers automatic timing, snapping and timing during speaker recognition. The **Speaker analysis** setting applies to voice training. Desktop and MCP speaker recognition both run Nemotron 3, CAM++ and SOND + SV on the CPU. Transcription uses the **Whisper** setting.

| Platform | Default order among available options |
|---|---|
| Apple silicon | Core ML acceleration → GPU → CPU |
| Windows x64 | Intel or AMD NPU → GPU → CPU |

**Default** shows the current first choice. Each engine checks the hardware, runtime and model it can use. Unavailable choices are disabled. Default mode can retry an unavailable backend on the next device. A manual choice reports a failure and stays selected. Existing CPU and GPU choices survive upgrades. Changes apply to subsequent requests and stay on this computer.

On Mac, Core ML assigns work to the CPU, GPU and Neural Engine. Windows NPU mode requires evidence of execution on the NPU during the encoder or voice embedding stage. Other stages can use the CPU. Timing candidates or voice embeddings already in the cache can be reused without running that stage again.

In **Settings → Speech analysis → Manage models…**, check **Installed** first. If **Nemotron 3 Diarization** is missing, open **Speaker segmentation → Available** and download it or import `nemotron3-diar-step-offline.onnx`. To add **SOND + SV**, choose **Import** under **Overlapping speech → Available** and select the matching `sond.onnx` and `sv.onnx` files together. The installer needs write access to `models/nemotron3` and `models/sond` in the application directory. Models marked **Auto-load** require no manual activation.

**Speaker recognition** requires Koumori for timing, Nemotron 3 for speaker tracks, CAM++ for voice matching and SOND + SV for overlap review. When you select **Start analysis**, the app checks the model files. If any Nemotron 3 or SOND file is missing, the app stops and lists the files to install.

For overlaps that need review, `sv.onnx` extracts reference embeddings from clear solo clips in the recording. Then `sond.onnx` compares the references with the mix to score each candidate's activity. If suitable clips are unavailable, the app can use original samples from the voice library. A model-only import supports voice matching but supplies no fallback audio.

MCP uses the same speaker recognition workflow as the desktop. If a model is missing or Koumori is disabled, follow the setup prompt and retry. If SOND fails during review, check `overlapWarning` and listen to the original mix to verify the assignment.

Joint analysis keeps overlapping candidates. The slot number in the details identifies a Koumori output slot. Different people can use the same slot at different times. CAM++ can split a candidate at a voice change even when a speaker is missing from the library. The app groups stable solo turns by voice, then checks each group's combined voice against the library. Other turns in the same recording can help identify short replies. **Same recording** shows the number of reference clips and the voice similarity score. Temporary groups and references last for one analysis and leave the voice library unchanged.

Review fully nested interruptions, conflicting identities and supplementary candidates with **Play original**. Joint analysis on the **Speaker recognition** tab does not produce isolated audio.

For Whisper, open **Manage models**, select an installed model and choose **Get accelerator** when offered. Review the source and size before confirming. You can cancel the transfer. Installation checks the download before replacing any files. The encoder is reusable offline. Custom models without a matching encoder can use CPU or a supported GPU. Neither device detection nor MCP downloads models.

The MCP response and `transcript.json` report `computeBackend`, `computeFallbackReason` after fallback, and `encoderExecution` when a separate accelerator ran. The model and device can affect punctuation and timing.

When calling tools directly, use `list_projects` to identify the open project session. Edits use its `expectedRevision` and a unique `requestId`. Long-running tools return a `jobId` and `instanceId` for `get_job`. `extract_media` returns local WAV or MP4 paths by default, `capture_frames` returns PNG frames with their actual times, and `transcribe_clip` returns text, project times, and the model used for the job. Switching models takes effect on the next transcription. Use `run_timing_analysis` to start Koumori ONNX analysis or `get_timing_result` to read existing results.

### Let the assistant listen to a subtitle

If your client can pass MCP audio to a model that accepts audio input, ask the assistant to listen to a short passage to check a name, lyric, or uncertain transcription. Listening works without Whisper or speaker analysis.

1. Call `extract_media` with `projectId`, `format: "wav"`, and `delivery: "inline"`. Select a line with `subtitleId` or provide a project time range with `startTimeUs` and `endTimeUs`.
2. For context, set `paddingBeforeUs` and `paddingAfterUs` to `1500000` each to hear an extra 1.5 seconds on each side. The target must fall within the media. Context stops at the media boundaries.
3. Poll `get_job`. The completed response includes a 16 kHz mono, 16-bit PCM WAV audio block in `content`. In `result`, `startTimeUs` and `endTimeUs` describe the excerpt. Use `targetStartTimeUs` and `targetEndTimeUs` to keep neighboring words out of the cue.

Inline WAV audio can last up to 30 seconds including context. For longer passages, listen in shorter sections or use `delivery: "path"` to get a local file. MP4 and `both` require path delivery. If your client cannot pass audio to the model, you can use local Whisper transcription.

### Check existing karaoke timing and transcription

- Read a line with `get_subtitle`, or pass `includeKaraoke: true` to `list_subtitles` for a page of lines. Existing `karaokeGroups` give the original text, `segmentId`, UTF-16 range, highlight mode and project times in microseconds. Use enabled groups first. Groups with `enabled: false` remain saved. A group can span several characters. After a crop, its timing may extend outside the visible line.
- Once the media is ready, `bind_media` and `get_project_details` provide `mediaDurationUs` as a usable upper bound. When transcribing an explicit range, the tool trims an oversized `endTimeUs` to this limit. Both the response and file report the actual range and `rangeClamped`. Start before the limit and request a nonempty interval.
- For possible cuts within a sentence, open the complete file at `transcriptPath` or pass `includeTokens: true` to `transcribe_clip` to see `segments[].tokens` in the preview. Each token gives its text and, when available, probability and project times in microseconds. A token can cover several characters. Check the audio and Koumori boundaries when times are missing.
- Listen again when `needsReview` is true. The `reviewReasons` distinguish inputs under three seconds (`short_context`), low probabilities (`low_token_probability`) and missing probabilities (`probability_unavailable`). The mean natural log probability of exported text tokens is `avgTokenLogprob`. A mean below −1 or a zero probability triggers review. Names and short greetings can still be wrong at higher scores.

### Insert and resegment subtitles

`list_subtitles` and `list_clips` sort by start time before pagination, breaking ties by track display order. Use `add_subtitles` to insert lines. To resegment text, call `replace_subtitles` with a `trackId` and a nonempty `subtitles` array. Each cue supplies `start` and `end` in rational seconds and its `text`.

- To turn two lines into three, for example, set `scope: "selection"` and list the old `subtitleIds`. Other lines keep their IDs and karaoke timing. To rebuild all subtitles on the track, use `scope: "track"` and omit `subtitleIds`. Images and shapes on the track remain intact.
- Both tools accept a `colorTagId` or a unique project `colorTagName` per cue. To create or reuse a tag, specify both its name and `colorHex`, for example `"colorTagName": "Unclear", "colorHex": "#FF5252"`.
- Replacing lines creates new IDs. If the job reports `conversion_confirmation_required`, review the listed losses of karaoke timing, styles, speakers, effects or tags. After confirmation, retry with a fresh `requestId` and `acceptConversionLosses: true`. Read the completed result with `get_job`. One undo restores the entire edit. Returned `subtitleIds` follow input order. Call `project_save` separately to save to disk.

### Multi-speaker analysis through MCP

Enable Koumori and install Nemotron 3, CAM++ and SOND + SV. Recognition works without Whisper. Use `list_speaker_profiles` to read the current voice library, including model-only characters and characters without recordings.

1. Check `get_timing_result` for Koumori segments covering your range. Compare `rangeStartSample` and `rangeEndSample` at the reported `sampleRate`. You can also run `run_timing_analysis` first. Pass the timing ID as `timingResultId` to `run_speaker_analysis`. An expired ID, a different source or a range that falls short returns `timing_result_unavailable`. Without an ID, analysis can reuse matching results or generate fresh timings. Optionally pass `expectedSpeakerCount` for the estimated total, including unknown speakers. Use `rosterRoleIds` to limit voice matching to specific library UUIDs. Omit the field or pass an empty array to use the entire library. Other voices can still form anonymous groups.
2. Poll `get_job` and page `get_speaker_result` using the speaker analysis `resultId`. Check `timingResultId`, `timingReused`, the raw `candidateCount` and the final `turnCount`. Check that `timingMode` is `koumori_joint`. The `candidateIndices` refer to the original zero-based segment indexes and `timingReason` explains timing changes. Filter by original `groupId`, merged `identityId`, assigned `speakerId`, overlap or time. The all-zero speaker UUID selects unassigned turns.
3. For uncertain or overlapping speech, call `get_speaker_evidence` with `resultId` and one of `turnId`, `groupId` or `identityId`. For a merged identity, use `groups` to check each original group separately. Top-level scores describe the returned `turnId`. A video match with `canAudition: false` has no available solo turn. Check `identitySource`, compare library candidates against `videoEvidence` and audition similar solo turns and neighbors using `get_speaker_audio`. Use `source: "original"` for the mix. Check `overlapEvidence` for overlap intervals and the SOND and CAM++ scores of each candidate. Choose `delivery: "path"` for turns longer than 30 seconds or clients that need a local WAV file.
4. Confirm a turn with `review_speaker_turn`. After checking all relevant groups, call `review_speaker_group` with either `groupId` or `identityId`. Check `updatedCount` and `skippedCount`. Individual corrections, existing subtitles, conflicts, short fragments and unchanged turns are skipped. Leave uncertain identities pending. You decide whether to use background voices.
5. For dialogue text, call `transcribe_clip` with `resultId`, `turnId`, `source` and optionally a language such as `language: "ja"`. Transcription leaves the analysis and its timings intact. Pass checked text to `review_speaker_turn` when needed.
6. To write subtitles, pass selected ready `turnIds` to `apply_speaker_result`. Empty text creates timed blank subtitles on speaker tracks. Omitting `turnIds` applies all ready turns, skipping pending reviews and existing subtitles. One Undo reverses the batch. Verify with `list_project_speakers` and `list_subtitles`. [Timing a multi-speaker conversation](subtitle-editing.md#timing-a-multi-speaker-conversation)

Remove `targetRoleIds` and `extractOverlaps: true` from older clients. Both return `invalid_arguments`. Clients can omit `extractOverlaps` or send `false`. SOND reviews overlaps automatically. Recognition does not generate isolated audio. To see one person's turns, filter the results by `speakerId`.

For a known voice, use `register_speaker_sample` to enroll a solo range or a local recording in the cross-project library. After reopening a project, filter `list_subtitles` by `speakerId` or use `set_subtitle_speaker` to correct an existing cue. Model-only characters participate in general analysis. In `sampleEvidence`, a `source` of `model` means that `sampleIndex` refers to a verification vector in that version. Check `modelVersionId` and `hasOriginalAudio` for the version and recording availability. The `incompatibleModels` list identifies skipped versions and their required extractors.
