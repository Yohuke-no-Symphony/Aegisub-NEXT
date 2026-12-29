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

- For timing work, call `get_timing_requirements` once at the start and again if the user changes the requirements. Only this tool returns the full `timingRequirements`.
- Check existing karaoke before estimating lyric timing. Use `get_subtitle` for one line or `list_subtitles` with `includeKaraoke: true` for a page. Use `karaokeGroups` for text, `segmentId`, UTF-16 ranges, highlight mode and absolute project microseconds. Preserve multi-character groups. Treat `enabled: false` as saved but inactive. A cropped line can have groups outside its visible range.
- Use `mediaDurationUs` from `bind_media` or `get_project_details` as the upper bound. An explicit `transcribe_clip` end beyond the limit is trimmed. Check `rangeClamped` and use the actual result times. Keep all other ranges inside the media.
- For a model and client that accept MCP audio, listen to short passages with `extract_media`. Pass `format: "wav"`, `delivery: "inline"` and either `subtitleId` or both `startTimeUs` and `endTimeUs`. Poll `get_job` and use the audio block in the completed response's `content`. The JSON result describes the excerpt. No Whisper model or speaker analysis is required.
- To hear a name, greeting or unclear lyric in context, optionally add `paddingBeforeUs` and `paddingAfterUs` (for example, `1500000` each). Context stops at the media boundaries. Keep the whole inline WAV within 30 seconds. Use `targetStartTimeUs` and `targetEndTimeUs` for the text under review and `startTimeUs` and `endTimeUs` for the audio interval. Keep neighboring words out of the cue.
- For longer excerpts or clients that can read local files, `delivery: "path"` (default) returns paths for `wav`, `mp4` or `both`. If audio is unavailable to the model, use a local transcription when possible and flag unresolved words for review. Only claim to have listened when the audio reached the model.
- Use `capture_frames` for PNGs and their actual frame timestamps. Set `includeSubtitles` when the rendered subtitle appearance matters.
- Use `transcribe_clip` to recheck text on a subtitle or a bounded range. A Whisper model must be installed and selected in **Settings > Speech analysis > Manage models… > Whisper transcription**. For cuts within a sentence, open the full JSON at `transcriptPath` or pass `includeTokens: true` to see `segments[].tokens` inline. Tokens may span several characters or lack reliable times. Use the complete file if the preview has fewer lines than `segmentCount`.
- Check `needsReview` and `reviewReasons` before accepting a transcription. Prioritize listening to passages flagged with `short_context` (input under three seconds), `low_token_probability` or `probability_unavailable`. The mean log probability of exported tokens (`avgTokenLogprob`) cannot establish correctness. Cross-check names and greetings in context even at high scores. For overlapping voices, compare the original mix and nearby solo turns with `get_speaker_audio`. If still unclear, keep the uncertainty visible and use the project’s review color tag when editing is authorized.
- With authorization, enroll a solo reference in the local library using `register_speaker_sample`. Use `list_speaker_profiles` to read the current library, including model-only characters. Pass selected IDs as `rosterRoleIds` to limit matching. An omitted or empty roster uses the full library. Other voices may form anonymous groups. To view one person, filter `get_speaker_result` by `speakerId`.
- Use `run_timing_analysis` for audio boundaries when Koumori is enabled and the project has a usable audio stream. Pass the returned `resultId` to `get_timing_result` with `kind` set to `segments` or `boundaries`. `apply_timing_result` creates new subtitle tracks from reviewed intervals. Use `edit_clip_timing` to retime existing clips. Rerun analysis if the result is stale.
- Media fields ending in `Us`, such as `startTimeUs` and `endTimeUs`, are integer microseconds on the project timeline. Timeline edit fields such as `start` and `end` use exact rational seconds. For 1.5 seconds, pass `1500000` to a microsecond field or `{"numerator": 3, "denominator": 2}` to a rational time field.
- When a tool returns `jobId` and `instanceId`, call `get_job` with both values until it reports `completed`, `failed`, or `cancelled`. Read `result` on completion and `error` on failure. The initial response acknowledges the job. For a long-running edit, read the completed result before checking the edited state or using its revision for the next write.

### Identify speakers and time dialogue before transcribing

1. Read `get_timing_result` with `kind: "segments"` first. Compare `rangeStartSample` and `rangeEndSample` at the reported `sampleRate` with the requested project range. If no current Koumori result covers it and Koumori is available, call `run_timing_analysis`, poll `get_job` and read the segments. Keep the timing result ID separate from the speaker analysis ID.
2. Run `run_speaker_analysis` for the requested range. It requires enabled Koumori, Nemotron 3, CAM++ and SOND + SV. Optionally supply `expectedSpeakerCount` for the estimated total including unknown speakers. Pass a current covering `timingResultId` if available. Omit it to reuse matching timings or compute new ones. A stale or partial ID fails. Omit `transcribe`, `language`, `targetRoleIds` and `extractOverlaps`. Poll `get_job` and check `timingMode` (`koumori_joint`), `timingResultId`, `timingReused`, `candidateCount`, `turnCount` and `overlapWarning`.
3. Page `get_speaker_result` with the speaker analysis `resultId`. Compare `candidateIndices` to the zero-based segment indexes of the timing result. Inspect `timingReason`, coverage gaps, fragments, split identities and `reviewReason`. Filter by original `groupId`, merged `identityId`, speaker assignment `speakerId`, overlap or project time. Group and identity IDs belong to one analysis and survive manual corrections. The all-zero speaker UUID selects unassigned turns. Check `confirmedSpeakerId` before treating a suggestion or anonymous assignment as confirmed. Retain background voices for the user to select.
4. For uncertain, overlapping or conflicting speech, proactively call `get_speaker_evidence` with the analysis `resultId` and exactly one of `turnId`, `groupId` or `identityId`. Check `identitySource`, library `candidates`, `sampleEvidence` and `localCandidates` against `videoEvidence`, supporting clips and competing roles. When querying an identity, inspect every entry in `groups` for conflicting roles or review reasons. Top-level evidence describes the returned `turnId`. Follow each relevant `groupId` to compare clean solo representatives with adjacent and simultaneous speech. Skip video matches with `canAudition: false` when choosing audio. A score without a surviving solo excerpt cannot replace listening. Use `get_speaker_audio` with `resultId`, `turnId` and `source: "original"` for the original mix. Check `overlapEvidence` for intervals and SOND and CAM++ candidate scores. Recognition does not isolate voices. Poll the job for WAV audio. Choose `delivery: "path"` above 30 seconds or when the client needs a local file. Keep the current analysis during evidence collection.
5. When multiple independent observations agree, use `review_speaker_turn` for a single decision. For a verified group, pass either its `groupId` or its merged `identityId` to `review_speaker_group`. Check `updatedCount` and `skippedCount`, then read the turns again. Group review skips individual corrections, saved subtitles, conflicts, short fragments and unchanged turns. A single high similarity, a suggestion or what someone said is insufficient to identify a voice. If evidence conflicts or voices sound alike, leave affected turns pending and report their timestamps. Never modify a saved subtitle without authorization.
6. When text is requested, call `transcribe_clip` separately with the analysis `resultId`, `turnId`, `source` and optional `language`. Use `source: "original"` and flag uncertain words in overlapping speech. Check the returned text against the audio. Keep the approved turn boundaries. Pass the reviewed text to `review_speaker_turn` with the confirmed speaker ID if preparing subtitles for an authorized write.
7. Only when the task authorizes a project edit, call `apply_speaker_result` with the chosen ready `turnIds`. Text may be empty for timing-only tasks. Omitting `turnIds` applies all ready turns. Follow the write rules below and read back `list_project_speakers` and `list_subtitles` to verify attribution, text and timings.

## Apply and verify edits

- Use the current tool schema, the target's IDs, and the latest `revision` as `expectedRevision` for edits to an open project. Generate a fresh UUID `requestId` for each new mutation. Reuse the same ID and identical arguments if retrying the same call after an uncertain response.
- Use `add_subtitles` to insert lines. Both subtitle and clip lists use chronological order. Each new cue takes `start`, `end`, `text`, and optionally a project `colorTagId`, a unique `colorTagName`, or `colorTagName` plus `colorHex` (#RRGGBB) to reuse or create a tag.
- For an authorized resegmentation, use `replace_subtitles` with `trackId`, `scope: "selection"`, the original `subtitleIds` and nonempty `subtitles`. Use `scope: "track"` without `subtitleIds` only for an explicitly requested whole-track rebuild. Replaced rows get new IDs in input order. The entire edit is one undo step. Poll `get_job` for the new revision and IDs.
- On `conversion_confirmation_required`, review the listed subtitle IDs and losses with the user. For a simple correction, prefer editing text or timing in place. Only retry with `acceptConversionLosses: true` and a new `requestId` after the user accepts those losses.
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
