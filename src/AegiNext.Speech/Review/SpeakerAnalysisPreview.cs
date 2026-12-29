using System.Security.Cryptography;
using System.Text;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Inference;

namespace AegiNext.Speech;

public sealed record SpeakerAnalysisPreview(Guid ResultId, MediaTime Start, MediaTime End,
    IReadOnlyList<ProjectSpeaker> Speakers, IReadOnlyList<SpeakerTurnPreview> Turns)
{
    public IReadOnlyList<StageExecution> Executions { get; init; } = [];
    public string? ComputeFallbackReason { get; init; }
    public string? OverlapWarning { get; init; }
    public IReadOnlyList<AegiNext.Koumori.KoumoriSegment> JointCandidates { get; init; } = [];
    public string TimingMode { get; init; } = "activity_only";
    public IReadOnlyList<SpeakerIncompatibleModel> IncompatibleModels { get; init; } = [];
    public string? TimingFallbackReason { get; init; }
    public Guid? TimingResultId { get; init; }
    public bool TimingReused { get; init; }
    public int CandidateCount { get; init; }
    public int? ExpectedSpeakerCount { get; init; }
    public IReadOnlyList<Guid> RosterRoleIds { get; init; } = [];

    public static SpeakerAnalysisPreview Create(SpeakerAnalysisResult result, MediaTimeRange range,
        IReadOnlyDictionary<Guid, ProjectSpeaker> profiles, Func<int, string>? anonymousName = null)
    {
        var groups = result.Speakers.ToDictionary(item => item.SpeakerId, StringComparer.Ordinal);
        var references = result.Speakers.SelectMany(item => item.VideoEvidence)
            .Select(item => SpeakerInferencePipeline.SpeakerId(item.GroupIndex));
        var groupIds = groups.Keys.Union(references, StringComparer.Ordinal)
            .ToDictionary(key => key, key => AnalysisId("group", key), StringComparer.Ordinal);
        if (result.TimingMode == "koumori_joint")
        {
            // Joint analysis keeps scores per turn. The group action should
            // still address all turns assigned to the same anonymous seed.
            foreach (var speaker in result.Speakers.Where(item => item.RoleId is null && item.IdentityIndex.HasValue))
            {
                var key = speaker.CenterIndex ?? speaker.IdentityIndex!.Value;
                groupIds[speaker.SpeakerId] = AnalysisId("group", SpeakerInferencePipeline.SpeakerId(key));
            }
            foreach (var speaker in result.Speakers.Where(item => item.RoleId.HasValue && item.CenterIndex.HasValue))
            {
                groupIds[speaker.SpeakerId] = AnalysisId("center",
                    SpeakerInferencePipeline.SpeakerId(speaker.CenterIndex!.Value));
            }
        }
        var identities = new Dictionary<string, (Guid Id, ProjectSpeaker Role)>(StringComparer.Ordinal);
        foreach (var identity in result.Speakers.Where(item => item.IdentitySource != "unassigned")
                     .GroupBy(IdentityKey, StringComparer.Ordinal))
        {
            var speaker = identity.FirstOrDefault(item => item.RoleId.HasValue) ?? identity.First();
            var role = speaker.RoleId is { } id && profiles.TryGetValue(id, out var known) ? known : new ProjectSpeaker
            {
                Id = speaker.RoleId ?? AnalysisId("anonymous", identity.Key),
                Name = speaker.RoleId.HasValue ? speaker.DisplayName : anonymousName?.Invoke(identities.Count + 1) ?? $"S{identities.Count + 1}",
                Color = SpeakerVoiceTraining.SpeakerColor((uint)identities.Count)
            };
            identities.Add(identity.Key, (AnalysisId("identity", identity.Key), role));
        }

        var turns = result.Turns.Select(turn =>
        {
            groups.TryGetValue(turn.SpeakerId, out var evidence);
            var found = evidence is not null && evidence.IdentitySource != "unassigned";
            var identity = found ? identities[IdentityKey(evidence!)] : default;
            var suggested = turn.SuggestedSpeakerId ?? evidence?.SuggestedSpeakerId;
            var reason = turn.ReviewReason ?? (evidence?.RoleId is null ? "speaker_identity_uncertain" : null);
            if (evidence?.RoleId is { } recognized && suggested.HasValue && suggested != recognized &&
                reason is null or "speaker_identity_uncertain")
            {
                reason = "speaker_identity_conflict";
            }
            if (turn.EndSample - turn.StartSample < SpeakerTimingAlignment.SHORT_SAMPLES)
            {
                reason ??= "speaker_fragment";
            }
            return new SpeakerTurnPreview(Guid.NewGuid(), identity.Role?.Id ?? Guid.Empty,
                turn.Start, turn.End, string.Empty, turn.IsOverlap,
                reason, turn.IsolatedAudioPath is not null, turn.Index, evidence?.MatchScore)
            {
                GroupId = found ? groupIds[turn.SpeakerId] : null,
                IdentityId = found ? identity.Id : null,
                IdentitySource = evidence?.IdentitySource ?? "unassigned",
                RecognizedSpeakerId = evidence?.RoleId,
                CandidateIndices = turn.CandidateIndices,
                OverlapEvidence = turn.OverlapEvidence,
                TimingReason = turn.TimingReason,
                SuggestedSpeakerId = suggested,
                LocalCandidates = turn.LocalCandidates,
                Candidates = evidence?.Candidates ?? [],
                VideoEvidence = evidence?.VideoEvidence ?? [],
                SampleEvidence = evidence?.SampleEvidence ?? [],
                EvidenceSamples = evidence?.EvidenceSamples ?? 0,
                EvidenceCount = evidence?.EvidenceCount ?? 0
            };
        }).ToArray();
        return new(result.ResultId, range.Start, range.End,
            identities.Values.Select(identity => identity.Role).DistinctBy(role => role.Id).ToArray(), turns)
        {
            IncompatibleModels = result.IncompatibleModels,
            OverlapWarning = result.OverlapWarning,
            JointCandidates = result.JointTiming?.Segments ?? [],
            Executions = result.Executions,
            ComputeFallbackReason = result.ComputeFallbackReason,
            TimingMode = result.TimingMode,
            TimingFallbackReason = result.TimingFallbackReason,
            TimingResultId = result.TimingResultId,
            TimingReused = result.TimingReused,
            CandidateCount = result.CandidateCount,
            GroupIds = groupIds
        };

        Guid AnalysisId(string kind, string key) =>
            new(SHA256.HashData(Encoding.UTF8.GetBytes($"{result.ResultId:N}/{kind}/{key}")).AsSpan(0, 16));

        static string IdentityKey(AnalyzedSpeaker speaker) => speaker.IdentityIndex is { } index
            ? SpeakerInferencePipeline.SpeakerId(index) : speaker.SpeakerId;
    }

    private IReadOnlyDictionary<string, Guid> GroupIds { get; init; } = new Dictionary<string, Guid>();

    public Guid? FindGroup(int index) =>
        GroupIds.TryGetValue(SpeakerInferencePipeline.SpeakerId(index), out var id) ? id : null;
}
