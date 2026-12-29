using System.Text.Json;
using AegiNext.Core.Timing;
using AegiNext.Desktop.Speech;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpMediaTools
{
    private static McpToolDefinition[] CreateSpeakerDefinitions() =>
    [
        new("run_speaker_analysis", "Run the same speaker recognition as the desktop using Koumori, Nemotron 3, CAM++ and SOND + SV. Times are project microseconds. Optionally supply expectedSpeakerCount, rosterRoleIds and a covering timingResultId. Poll get_job for resultId, check get_speaker_result and get_speaker_evidence, then use transcribe_clip separately if text is requested.",
            McpJson.Schema("""
                {
                  "type": "object",
                  "properties": {
                    "startTimeUs": {"type":"integer","minimum":0},
                    "endTimeUs": {"type":"integer","minimum":1},
                    "transcribe": {"type":"boolean","default":false,"deprecated":true,"description":"Only false is supported. Use transcribe_clip for text."},
                    "expectedSpeakerCount": {"type":"integer","minimum":1,"maximum":2147483647,"description":"Estimated total including known and anonymous speakers. Omit to infer the count."},
                    "rosterRoleIds": {"type":"array","uniqueItems":true,"items":{"type":"string","format":"uuid"},"description":"Voice library IDs from list_speaker_profiles. Missing or empty uses the full library. Other voices may still form anonymous groups."},
                    "extractOverlaps": {"type":"boolean","deprecated":true,"const":false,"description":"Legacy false only. SOND reviews overlap automatically without separating voices."},
                    "timingResultId": {"type":"string","format":"uuid","description":"A current Koumori result covering the requested interval for this project, media, stream and model."}
                  }
                }
                """), true, LongRunning: true),
        new("get_speaker_result", "Page turns with zero-based Koumori candidateIndices, timingReason and identitySource. Filter by original groupId, merged identityId, speakerId, overlapping partner or project time range. Check needsReview and candidate evidence before assigning a suggested speaker.",
            McpJson.Schema("""{"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"groupId":{"type":"string","format":"uuid"},"identityId":{"type":"string","format":"uuid"},"speakerId":{"type":"string","format":"uuid","description":"Filter by speaker ID. Use 00000000-0000-0000-0000-000000000000 to filter for unassigned turns."},"overlapWithSpeakerId":{"type":"string","format":"uuid"},"overlapOnly":{"type":"boolean"},"startTimeUs":{"type":"integer","minimum":0},"endTimeUs":{"type":"integer","minimum":1},"offset":{"type":"integer","minimum":0},"limit":{"type":"integer","minimum":1,"maximum":500}}}"""), true),
        new("get_speaker_evidence", "Inspect library matches, videoEvidence, overlapEvidence with SOND and CAM++ scores, competing roles and turns to audition. Supply resultId and exactly one of groupId, identityId or turnId. An identity includes groups with their own candidates and representative turn IDs. Check canAudition on video matches. sampleEvidence.source=model indexes the model verification vectors, not current library rows. Check modelVersionId and hasOriginalAudio. This reads the existing analysis.",
            McpJson.Schema("""
                {
                  "type":"object",
                  "properties":{
                    "resultId":{"type":"string","format":"uuid"},
                    "groupId":{"type":"string","format":"uuid"},
                    "identityId":{"type":"string","format":"uuid"},
                    "turnId":{"type":"string","format":"uuid"}
                  },
                  "required":["resultId"]
                }
                """), true),
        new("get_speaker_audio", "Audition one turn. Use original for the mix. Speaker recognition does not produce isolated target audio. Inline WAV is limited to 30 seconds. Select path for a local WAV artifact.",
            McpJson.Schema("""{"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"turnId":{"type":"string","format":"uuid"},"source":{"enum":["original","target"]},"delivery":{"enum":["inline","path"]}},"required":["resultId","turnId","source"]}"""), true, LongRunning: true),
        new("register_speaker_sample", "Enroll a clear solo sample in the local cross-project voice library. Provide a new name or an existing speakerId, and one source: a local audio file, a bounded project range, or a solo resultId/turnId. The sample must be longer than 3 seconds. Up to the first 30 seconds are used.",
            McpJson.Schema("""{"type":"object","properties":{"name":{"type":"string","minLength":1,"maxLength":128},"speakerId":{"type":"string","format":"uuid"},"audioPath":{"type":"string","minLength":1},"resultId":{"type":"string","format":"uuid"},"turnId":{"type":"string","format":"uuid"},"startTimeUs":{"type":"integer","minimum":0},"endTimeUs":{"type":"integer","minimum":1}}}"""), false, LongRunning: true),
        new("review_speaker_turn", "Confirm or correct the speaker and optionally the text of one analysis turn before applying it.",
            McpJson.Schema("""{"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"turnId":{"type":"string","format":"uuid"},"speakerId":{"type":"string","format":"uuid"},"text":{"type":"string","maxLength":131072}},"required":["resultId","turnId","speakerId"]}"""), false),
        new("review_speaker_group", "After checking the evidence, confirm one speaker for either an original groupId or a merged identityId. Reports updatedCount and skippedCount. Skips individual corrections, saved subtitles, conflicts, short fragments and unchanged turns.",
            McpJson.Schema("""{"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"groupId":{"type":"string","format":"uuid"},"identityId":{"type":"string","format":"uuid"},"speakerId":{"type":"string","format":"uuid"}},"required":["resultId","speakerId"]}"""), false),
        new("apply_speaker_result", "Create attributed subtitles in one undo step. Text can be empty. Omit turnIds to apply all ready turns, skipping pending reviews and existing subtitles.",
            McpJson.Schema("""{"type":"object","properties":{"resultId":{"type":"string","format":"uuid"},"turnIds":{"type":"array","minItems":1,"uniqueItems":true,"items":{"type":"string","format":"uuid"}}},"required":["resultId"]}"""), false)
    ];

    private static async Task<McpToolResult> RunSpeakerAnalysisAsync(WorkbenchSession session, JsonElement args, CancellationToken token)
    {
        if (ReadFlag(args, "transcribe", false))
        {
            throw InvalidArguments("run_speaker_analysis now only identifies speakers and timings. Use transcribe_clip with resultId, turnId, source and optional language.");
        }
        if (args.TryGetProperty("targetRoleIds", out _))
        {
            throw InvalidArguments("targetRoleIds is no longer supported. Use rosterRoleIds for voice matching. Other speakers are retained and no isolated audio is produced.");
        }
        if (ReadFlag(args, "extractOverlaps", false))
        {
            throw InvalidArguments("Omit extractOverlaps. SOND reviews overlaps automatically without VoxLock extraction.");
        }
        int? expected = args.TryGetProperty("expectedSpeakerCount", out _)
            ? ReadInt(args, "expectedSpeakerCount", 0, 1, int.MaxValue) : null;
        HashSet<Guid>? roster = null;
        if (args.TryGetProperty("rosterRoleIds", out var array))
        {
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw InvalidArguments("rosterRoleIds must be an array of voice library IDs.");
            }
            roster = [];
            foreach (var item in array.EnumerateArray())
            {
                if (!roster.Add(ReadId(item, "rosterRoleIds")))
                {
                    throw InvalidArguments("rosterRoleIds must contain unique voice library IDs.");
                }
            }
        }
        var source = session.CaptureMcpMediaSource();
        var range = OptionalSpeakerRange(args, source.Duration);
        var timingResultId = args.TryGetProperty("timingResultId", out var timingResult) ? ReadId(timingResult, "timingResultId") : (Guid?)null;
        await session.RunSpeakerAnalysisAsync(range, token, timingResultId, roster, expected);
        var preview = session.GetSpeakerPreview();
        return McpToolResult.From(new
        {
            preview.ResultId, preview.Speakers, preview.TimingMode, preview.TimingFallbackReason, preview.IncompatibleModels,
            preview.TimingResultId, preview.TimingReused, preview.CandidateCount,
            preview.ExpectedSpeakerCount, preview.RosterRoleIds, preview.OverlapWarning,
            preview.Executions, preview.ComputeFallbackReason,
            TurnCount = preview.Turns.Count, StartTimeUs = ToMicroseconds(preview.Start), EndTimeUs = ToMicroseconds(preview.End)
        });
    }

    private static McpToolResult GetSpeakerResult(WorkbenchSession session, JsonElement args)
    {
        var preview = session.GetSpeakerPreview(args.TryGetProperty("resultId", out var resultId) ? ReadId(resultId, "resultId") : null);
        var group = args.TryGetProperty("groupId", out var groupId) ? ReadId(groupId, "groupId") : (Guid?)null;
        var identity = args.TryGetProperty("identityId", out var identityId) ? ReadId(identityId, "identityId") : (Guid?)null;
        var speaker = args.TryGetProperty("speakerId", out var roleId) ? ReadId(roleId, "speakerId", allowEmpty: true) : (Guid?)null;
        var partner = args.TryGetProperty("overlapWithSpeakerId", out var other) ? ReadId(other, "overlapWithSpeakerId") : (Guid?)null;
        var overlapOnly = ReadFlag(args, "overlapOnly", false);
        var range = OptionalSpeakerRange(args, session.CaptureMcpMediaSource().Duration);
        var offset = ReadInt(args, "offset", 0, 0, int.MaxValue);
        var limit = ReadInt(args, "limit", 100, 1, 500);
        var inRange = range is null ? preview.Turns : preview.Turns.Where(turn => turn.Start < range.End && range.Start < turn.End).ToArray();
        var partners = FindOverlapPartners(inRange);
        var turns = inRange.Where(turn => (!group.HasValue || turn.GroupId == group) &&
            (!identity.HasValue || turn.IdentityId == identity) &&
            (!speaker.HasValue || turn.SpeakerId == speaker) &&
            (!overlapOnly || turn.IsOverlap || partners.ContainsKey(turn.Id)) &&
            (!partner.HasValue || (partners.TryGetValue(turn.Id, out var ids) && ids.Contains(partner.Value)))).ToArray();
        if (offset > turns.Length)
        {
            throw InvalidArguments("offset exceeds the filtered result count.");
        }
        var saved = session.DocumentSnapshot.Subtitles.Select(line => line.Id).ToHashSet();
        var items = turns.Skip(offset).Take(limit).Select(turn => new
        {
            TurnId = turn.Id, turn.GroupId, turn.IdentityId, turn.SpeakerId, turn.Text,
            turn.CandidateIndices, turn.TimingReason, turn.IdentitySource,
            ConfirmedSpeakerId = turn.NeedsReview ? (Guid?)null : turn.SpeakerId,
            turn.SuggestedSpeakerId, turn.Candidates, turn.IsIndividuallyReviewed,
            CanApply = turn.CanApply && !saved.Contains(turn.Id),
            StartTimeUs = ToMicroseconds(turn.Start), EndTimeUs = ToMicroseconds(turn.End),
            IsOverlap = turn.IsOverlap || partners.ContainsKey(turn.Id), OverlapsWith = partners.GetValueOrDefault(turn.Id) ?? [],
            turn.NeedsReview, turn.ReviewReason, turn.HasTargetAudio, turn.VoiceMatchScore
        }).ToArray();
        return McpToolResult.From(new
        {
            preview.ResultId, preview.Speakers, preview.TimingMode, preview.TimingFallbackReason, preview.IncompatibleModels,
            preview.TimingResultId, preview.TimingReused, preview.CandidateCount,
            preview.ExpectedSpeakerCount, preview.RosterRoleIds, preview.OverlapWarning,
            preview.Executions, preview.ComputeFallbackReason,
            TurnCount = preview.Turns.Count, Offset = offset, Total = turns.Length, NextOffset = offset + items.Length < turns.Length ? offset + items.Length : (int?)null,
            Items = items
        });
    }

    private static McpToolResult GetSpeakerEvidence(WorkbenchSession session, JsonElement args)
    {
        var preview = session.GetSpeakerPreview(RequiredSpeakerId(args, "resultId"));
        var byTurn = args.TryGetProperty("turnId", out var turnId);
        var byGroup = args.TryGetProperty("groupId", out var group);
        var byIdentity = args.TryGetProperty("identityId", out var identity);
        if (new[] { byTurn, byGroup, byIdentity }.Count(selected => selected) != 1)
        {
            throw InvalidArguments("Choose exactly one of turnId, groupId or identityId.");
        }
        var turn = byTurn ? WorkbenchSession.FindSpeakerTurn(preview, ReadId(turnId, "turnId")) : null;
        var groupId = byGroup ? ReadId(group, "groupId") : turn?.GroupId;
        var identityId = byIdentity ? ReadId(identity, "identityId") : (Guid?)null;
        var members = byIdentity ? preview.Turns.Where(item => item.IdentityId == identityId).ToArray()
            : groupId.HasValue ? preview.Turns.Where(item => item.GroupId == groupId).ToArray() : [turn!];
        if (members.Length == 0)
        {
            throw new McpOperationException(byIdentity ? "speaker_identity_missing" : "speaker_group_missing",
                "The requested group or identity is absent from this analysis.");
        }

        var partners = FindOverlapPartners(preview.Turns);
        var solos = Representatives(members).ToArray();
        var groups = preview.Turns.Where(item => item.GroupId.HasValue).ToLookup(item => item.GroupId);
        var anchor = turn ?? solos.FirstOrDefault() ?? members[0];
        var previous = preview.Turns.Where(item => item.End <= anchor.Start).MaxBy(item => item.End);
        var next = preview.Turns.Where(item => item.Start >= anchor.End).MinBy(item => item.Start);
        var simultaneous = preview.Turns.Where(item => item.Id != anchor.Id && item.Start < anchor.End && item.End > anchor.Start);
        return McpToolResult.From(new
        {
            preview.ResultId, preview.TimingResultId, groupId, anchor.IdentityId, TurnId = anchor.Id, MemberCount = members.Length,
            anchor.CandidateIndices, anchor.TimingReason, anchor.IdentitySource, anchor.RecognizedSpeakerId,
            OverlapEvidence = anchor.OverlapEvidence.Select(window => new
            {
                StartTimeUs = ToMicroseconds(preview.Start + new MediaTime(window.Start, SpeakerWaveFile.SAMPLE_RATE)),
                EndTimeUs = ToMicroseconds(preview.Start + new MediaTime(window.End, SpeakerWaveFile.SAMPLE_RATE)),
                window.Activity, window.Known, window.UniqueTarget, window.Contextual,
                Candidates = window.Candidates.Select(candidate => new
                {
                    SpeakerId = candidate.Role,
                    GroupId = candidate.Group is { } index ? preview.FindGroup(index) : null,
                    candidate.Sond, candidate.Cam
                })
            }),
            Groups = byIdentity ? members.GroupBy(item => item.GroupId).Select(DescribeGroup) : null,
            VideoEvidence = anchor.VideoEvidence.Select(match => DescribeMatch(match, includeAudio: true)),
            anchor.SpeakerId, anchor.SuggestedSpeakerId, anchor.NeedsReview, anchor.ReviewReason, anchor.HasTargetAudio,
            anchor.Candidates, anchor.LocalCandidates, anchor.SampleEvidence, anchor.EvidenceCount,
            EvidenceDurationUs = ToMicroseconds(new(anchor.EvidenceSamples, SpeakerWaveFile.SAMPLE_RATE)),
            Representatives = solos.Select(Describe),
            Neighbors = new[] { previous, next }.OfType<SpeakerTurnPreview>().Select(Describe),
            Simultaneous = simultaneous.Select(Describe)
        });

        bool IsSolo(SpeakerTurnPreview item) => !item.IsOverlap && !partners.ContainsKey(item.Id);

        IEnumerable<SpeakerTurnPreview> Representatives(IEnumerable<SpeakerTurnPreview> items) =>
            items.Where(IsSolo).OrderByDescending(item => item.End - item.Start).ThenBy(item => item.Start).Take(3);

        object DescribeGroup(IGrouping<Guid?, SpeakerTurnPreview> items)
        {
            var representative = Representatives(items).FirstOrDefault() ?? items.First();
            return new
            {
                GroupId = items.Key, TurnId = representative.Id, MemberCount = items.Count(),
                NeedsReviewCount = items.Count(item => item.NeedsReview),
                ReviewReasons = items.Select(item => item.ReviewReason).OfType<string>().Distinct(),
                SuggestedSpeakerIds = items.Select(item => item.SuggestedSpeakerId).Where(id => id.HasValue).Distinct(),
                representative.IdentitySource, representative.RecognizedSpeakerId, representative.Candidates,
                VideoEvidence = representative.VideoEvidence.Select(match => DescribeMatch(match, includeAudio: false))
            };
        }

        object DescribeMatch(SpeakerVideoEvidence match, bool includeAudio)
        {
            var source = preview.FindGroup(match.GroupIndex);
            var canAudition = groups[source].Any(IsSolo);
            return new
            {
                GroupId = source, match.RoleId, match.Score, match.SupportingClips, match.CombinedLibraryScore, canAudition,
                UnavailableReason = canAudition ? null : groups.Contains(source) ? "no_solo_turns" : "no_surviving_turns",
                Representatives = includeAudio ? Representatives(groups[source]).Select(Describe) : null
            };
        }

        object Describe(SpeakerTurnPreview item) => new
        {
            TurnId = item.Id, item.GroupId, item.IdentityId, item.SpeakerId, item.IdentitySource,
            item.NeedsReview, item.ReviewReason, item.HasTargetAudio, item.LocalCandidates,
            IsOverlap = item.IsOverlap || partners.ContainsKey(item.Id),
            StartTimeUs = ToMicroseconds(item.Start), EndTimeUs = ToMicroseconds(item.End)
        };
    }

    internal static Dictionary<Guid, HashSet<Guid>> FindOverlapPartners(IReadOnlyList<SpeakerTurnPreview> turns)
    {
        var result = new Dictionary<Guid, HashSet<Guid>>();
        var active = new List<SpeakerTurnPreview>();
        foreach (var turn in turns.Where(item => item.SpeakerId != Guid.Empty).OrderBy(item => item.Start))
        {
            active.RemoveAll(other => other.End <= turn.Start);
            foreach (var other in active.Where(other => other.SpeakerId != turn.SpeakerId))
            {
                Add(turn.Id, other.SpeakerId);
                Add(other.Id, turn.SpeakerId);
            }
            active.Add(turn);
        }
        return result;

        void Add(Guid id, Guid speaker)
        {
            if (!result.TryGetValue(id, out var ids))
            {
                ids = [];
                result.Add(id, ids);
            }
            ids.Add(speaker);
        }
    }

    private static McpSpeakerAudioRequest ReadSpeakerAudioRequest(WorkbenchSession session, JsonElement args)
    {
        if (args.TryGetProperty("subtitleId", out _) || args.TryGetProperty("startTimeUs", out _) || args.TryGetProperty("endTimeUs", out _))
        {
            throw InvalidArguments("A speaker turn cannot be combined with a subtitle or a time range.");
        }
        var resultId = RequiredSpeakerId(args, "resultId");
        var turnId = RequiredSpeakerId(args, "turnId");
        var source = ReadString(args, "source");
        if (source is not ("original" or "target"))
        {
            throw InvalidArguments("Choose original or target audio.");
        }
        var turn = WorkbenchSession.FindSpeakerTurn(session.GetSpeakerPreview(resultId), turnId);
        if (source == "target" && !turn.HasTargetAudio)
        {
            throw new McpOperationException("speaker_audio_unavailable", "This turn has no verified isolated audio.");
        }
        return new(resultId, turn, source);
    }

    private static async Task<McpToolResult> GetSpeakerAudioAsync(WorkbenchSession session, JsonElement args, CancellationToken token)
    {
        var request = ReadSpeakerAudioRequest(session, args);
        var turn = request.Turn;
        var inline = ReadInlineDelivery(args, "inline", turn.End - turn.Start);
        var media = session.CaptureMcpMediaSource();
        using var batch = new McpMediaArtifactBatch(inline ? session.ScratchDirectory : media.ArtifactRoot);
        var path = batch.Stage("turn.wav");
        await request.WriteAsync(session, path, token);
        var audio = inline ? await ReadInlineWavAsync(path, token) : null;
        request.VerifyCurrent(session);
        var result = McpToolResult.From(new { request.ResultId, TurnId = turn.Id, turn.SpeakerId, request.Source,
            StartTimeUs = ToMicroseconds(turn.Start), EndTimeUs = ToMicroseconds(turn.End),
            Path = inline ? null : batch.GetPublishedPath("turn.wav") });
        if (!inline)
        {
            batch.Publish(token);
        }
        return result with { Audio = audio };
    }

    private static McpToolResult ReviewSpeakerTurn(WorkbenchSession session, JsonElement args)
    {
        var resultId = RequiredSpeakerId(args, "resultId");
        var turnId = RequiredSpeakerId(args, "turnId");
        var speakerId = RequiredSpeakerId(args, "speakerId");
        session.AssignSpeakerTurn(resultId, turnId, speakerId, args.TryGetProperty("text", out _) ? ReadString(args, "text") : null);
        return McpToolResult.From(new { resultId, turnId, speakerId });
    }

    private static McpToolResult ReviewSpeakerGroup(WorkbenchSession session, JsonElement args)
    {
        var resultId = RequiredSpeakerId(args, "resultId");
        var groupId = args.TryGetProperty("groupId", out var group) ? ReadId(group, "groupId") : (Guid?)null;
        var identityId = args.TryGetProperty("identityId", out var identity) ? ReadId(identity, "identityId") : (Guid?)null;
        var speakerId = RequiredSpeakerId(args, "speakerId");
        var (updatedCount, skippedCount) = session.AssignSpeakerGroup(resultId, groupId, speakerId, identityId);
        return McpToolResult.From(new { resultId, groupId, identityId, speakerId, updatedCount, skippedCount });
    }

    private static async Task<McpToolResult> RegisterSpeakerSampleAsync(WorkbenchSession session, JsonElement args, CancellationToken token)
    {
        var profileId = args.TryGetProperty("speakerId", out var speaker) ? ReadId(speaker, "speakerId") : (Guid?)null;
        var name = ReadString(args, "name", string.Empty).Trim();
        if (profileId.HasValue == (name.Length > 0))
        {
            throw InvalidArguments("Supply either a new name or an existing speakerId.");
        }
        var hasRange = args.TryGetProperty("startTimeUs", out _) || args.TryGetProperty("endTimeUs", out _);
        var hasTurn = args.TryGetProperty("turnId", out _) || args.TryGetProperty("resultId", out _);
        var hasFile = args.TryGetProperty("audioPath", out _);
        if (new[] { hasRange, hasTurn, hasFile }.Count(value => value) != 1)
        {
            throw InvalidArguments("Supply one sample source: a project time range, a result and turn, or a local audio file.");
        }
        if (hasRange)
        {
            var range = ReadExplicitRange(args, session.CaptureMcpMediaSource().Duration);
            return McpToolResult.From(await session.RegisterSpeakerRangeSampleAsync(name, profileId, range, token));
        }
        Guid? turnId = null;
        if (hasTurn)
        {
            session.GetSpeakerPreview(RequiredSpeakerId(args, "resultId"));
            turnId = RequiredSpeakerId(args, "turnId");
        }
        var audioPath = hasFile ? ReadString(args, "audioPath") : null;
        if (audioPath is not null && !Path.IsPathFullyQualified(audioPath))
        {
            throw InvalidArguments("Supply an absolute local audioPath.");
        }
        return McpToolResult.From(await session.RegisterSpeakerSampleAsync(name, profileId, turnId, audioPath, token));
    }

    private static async Task<McpToolResult> ApplySpeakerResultAsync(WorkbenchSession session, JsonElement args, CancellationToken token)
    {
        var id = RequiredSpeakerId(args, "resultId");
        Guid[]? turns = null;
        if (args.TryGetProperty("turnIds", out var array))
        {
            if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() == 0)
            {
                throw InvalidArguments("turnIds must be a nonempty array.");
            }
            turns = array.EnumerateArray().Select(item => ReadId(item, "turnIds")).ToArray();
        }
        var before = session.DocumentSnapshot.Subtitles.Length;
        await session.ApplySpeakerAnalysisAsync(id, turns, token);
        return McpToolResult.From(new { ResultId = id, AppliedCount = session.DocumentSnapshot.Subtitles.Length - before });
    }

    private static Guid RequiredSpeakerId(JsonElement args, string name) => args.TryGetProperty(name, out var value)
        ? ReadId(value, name) : throw InvalidArguments(name + " is required.");

    private static MediaTimeRange? OptionalSpeakerRange(JsonElement args, MediaTime duration) =>
        args.TryGetProperty("startTimeUs", out _) || args.TryGetProperty("endTimeUs", out _) ? ReadExplicitRange(args, duration) : null;
}
