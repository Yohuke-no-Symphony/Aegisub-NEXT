---
name: aeginext-mcp
description: Use AegiNext MCP to inspect open subtitle projects, read and edit subtitles and timing, inspect media, transcribe speech, and work with tracks, styles, and effects. Use when the user wants to work in AegiNext through a connected local client.
---

# AegiNext MCP

## Locate the project

1. Call `list_projects` and identify the target by name and path. Use its `projectId` for project tools and keep its current `revision` for edits. Ask which project to use if several match the request.
2. If the desired project is closed, use `project_open` when the user asks to open it. Pass the local path and a project or instance target as required by the tool schema, then re-list projects. If the AegiNext tools are unavailable, have the user open AegiNext, register this client in **Settings > MCP > Local clients**, and reload MCP in the client.
3. Read the relevant state before editing. Use `get_project_details` for media and canvas information, `list_tracks` and `list_subtitles` to find the target, and `get_subtitle` or `get_clip` to inspect it. Use `list_subtitles` with `trackId`, `offset`, and `limit` to narrow the results. Pass a subtitle row's `id` as `subtitleId` to subtitle tools. Use its `clipId` for timeline operations and `trackId` for track operations. Use `list_effects` to inspect a clip's effect stack and `list_style_presets` to look up personal style presets.

## Inspect media, transcribe, and time subtitles

- For timing work, read `get_timing_requirements` first and apply the user's `timingRequirements` to the proposed timing.
- Use `extract_media` with a subtitle ID or project time range and `format` set to `wav`, `mp4`, or `both`. It returns local artifact paths. Use `capture_frames` for PNGs and their actual frame timestamps. Set `includeSubtitles` when the rendered subtitle appearance matters.
- Use `transcribe_clip` to recheck text on a subtitle or a bounded range. A Whisper model must be installed and selected in **Settings > Speech analysis > Manage models… > Whisper transcription**. Review the returned project timestamps and text. If more segments are available than the inline preview includes, use the file at `transcriptPath`.
- For timed and attributed dialogue, call `run_speaker_analysis` on the requested range. The tool uses the same Koumori-guided transcription as the desktop **Multiple speakers** tab when Koumori and Whisper are configured. Use the known Whisper language code if available. To reuse a completed Koumori analysis from this project and media, pass its `resultId` as `timingResultId`. For speaker activity alone, set `transcribe: false`.
- Poll the speaker analysis job and read `timingMode`. `koumori` indicates Koumori-assisted timing, `whisper_only` uses Whisper's timings, and `activity_only` reports speaker activity. When present, `timingFallbackReason` explains the fallback. Page `get_speaker_result` with the returned speaker analysis `resultId` and optionally narrow by role, overlapping partner, or project time. Treat anonymous roles and turns marked `needsReview` as provisional. Pass `speakerId: "00000000-0000-0000-0000-000000000000"` to list unassigned turns. Listen before assigning a role.
- When the user supplies a solo reference for a named person, `register_speaker_sample` can enroll it in the local library. `list_speaker_profiles` returns VoxLock targets with at least one saved voice sample of three seconds or longer. For an explicit target search, pass those IDs as `targetRoleIds` to `run_speaker_analysis`. This extracts only those voices, including when automatic diarization missed them. An empty result means the model found insufficient evidence.
- When listening is relevant, request `get_speaker_audio` with `source: "original"` for the mix or `source: "target"` for a turn with `hasTargetAudio`. Poll the job to receive audio content. Use `delivery: "path"` for turns longer than 30 seconds or a client that needs a local file. After checking the evidence, use `review_speaker_turn` to correct the speaker or text and `apply_speaker_result` for the accepted turns. Read back the saved role IDs with `list_project_speakers` and `list_subtitles`.
- Use `run_timing_analysis` for audio boundaries when Koumori is enabled and the project has a usable audio stream. Pass the returned `resultId` to `get_timing_result` with `kind` set to `segments` or `boundaries`. `apply_timing_result` creates new subtitle tracks from reviewed intervals. Use `edit_clip_timing` to retime existing clips. Rerun analysis if the result is stale.
- Media fields ending in `Us`, such as `startTimeUs` and `endTimeUs`, are integer microseconds on the project timeline. Timeline edit fields such as `start` and `end` use exact rational seconds. For 1.5 seconds, pass `1500000` to a microsecond field or `{"numerator": 3, "denominator": 2}` to a rational time field.
- When a tool returns `jobId` and `instanceId`, call `get_job` with both values until it reports `completed`, `failed`, or `cancelled`. Read `result` on completion and `error` on failure. The initial response acknowledges the job. For a long-running edit, read the completed result before checking the edited state or using its revision for the next write.

## Apply and verify edits

- Use the current tool schema, the target's IDs, and the latest `revision` as `expectedRevision` for edits to an open project. Generate a fresh UUID `requestId` for each new mutation. Reuse the same ID and identical arguments if retrying the same call after an uncertain response.
- On `revision_conflict`, re-read the target and its revision, check that the intended edit still applies, and send the revised call with a new `requestId`. On `pending_draft`, have the user finish the active edit in the workbench before retrying.
- Read back the affected items and report what changed. Use the returned revision for subsequent edits. Call `project_save` when the user asks to save the project.

### Fix a typo in one subtitle

The user wants to change `We recieved the package.` to `We received the package.` in the `Episode 1` project.

1. Call `list_projects` with `{}`. Suppose `Episode 1` has project ID `c684da8b-cbfd-4d2c-a964-9f34448c8176` and revision `12`.
2. Call `list_subtitles` with that `projectId` and find the line. Suppose its `id` is `179e2c4b-444b-494d-a717-80920ad145e3`. Call `get_subtitle` with the `projectId` and `subtitleId` to confirm the text and track.
3. Call `edit_subtitle_text` with the arguments below. The eight-character UTF-16 range starts after `We ` and replaces the misspelled word.

   ```json
   {
     "projectId": "c684da8b-cbfd-4d2c-a964-9f34448c8176",
     "subtitleId": "179e2c4b-444b-494d-a717-80920ad145e3",
     "expectedRevision": 12,
     "requestId": "3e3bedd8-c5f2-453f-b10d-20b56069be30",
     "utf16Start": 3,
     "utf16Length": 8,
     "text": "received"
   }
   ```

4. Call `get_subtitle` again with the same `projectId` and `subtitleId`. Check the corrected text, track, and timing, then report the correction.
