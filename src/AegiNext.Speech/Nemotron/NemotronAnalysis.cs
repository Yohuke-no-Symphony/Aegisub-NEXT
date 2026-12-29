using AegiNext.Application.Tasks;
using AegiNext.Core.Timing;
using AegiNext.Inference;

namespace AegiNext.Speech;

/// <summary>Combines timing, speaker activity, voice matches and overlap scores for a single selection.</summary>
public sealed class NemotronAnalysis(Guid resultId, string directory, MediaTimeRange range,
    SpeakerPrecisionTiming timing, int? expectedSpeakerCount)
{
    public async Task<SpeakerAnalysisResult> RunAsync(SpeakerInferenceRequest template, float[] logits,
        IReadOnlyList<StageExecution> stages, SpeakerVoiceSnapshot? snapshot,
        Func<SpeakerInferenceRequest, CancellationToken, Task<SpeakerInferenceOutput>> run,
        Action<AegiTaskProgress> report, Action<string, Exception> onFailure, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(timing.Original);
        ArgumentNullException.ThrowIfNull(timing.Ranges);
        var plan = new NemotronPlan(logits, timing, SpeakerTimingRanges.OnProjectGrid(range), token);
        var input = template with { CamWindows = plan.Windows };
        var cam = await run(input, token).ConfigureAwait(false);
        if (cam.Observations is not { } observations || observations.Count != plan.Windows.Count)
        {
            throw new InvalidDataException("Incomplete Nemotron speaker observations.");
        }
        if (snapshot is not null && cam.Computed is { Count: > 0 } computed)
        {
            await snapshot.Cache.WriteAsync(snapshot.Batch, computed, token).ConfigureAwait(false);
        }

        report(new(SpeakerInferencePipeline.REVIEW));
        var library = new SpeakerVoiceIndex((cam.CamReferences ?? []).Select(item =>
            new SpeakerEnrollment(item.Reference, item.Vector)), SpeakerRecognitionPolicy.CamPlus,
            input.Templates, multiCenter: true);
        var identities = new NemotronIdentities(plan, observations, library, token);
        await plan.VerifyChangesAsync(identities, async windows =>
        {
            var check = new SpeakerInferenceRequest(template.Models, [], Backend: InferenceBackend.Cpu) { CamWindows = windows };
            var output = await run(check, token).ConfigureAwait(false);
            return output.Observations ?? throw new InvalidDataException("Missing Nemotron boundary observations.");
        }, token).ConfigureAwait(false);
        var resolver = new NemotronResolver(plan, identities);
        var (speakers, turns) = resolver.Resolve(range, token);
        var prior = new NemotronSpeakerPrior(plan, identities);
        prior.Apply(expectedSpeakerCount ?? 0, speakers, turns, token);
        var executions = timing.Reused ? new List<StageExecution>() : timing.Executions.ToList();
        executions.AddRange(stages);
        executions.AddRange(cam.Executions);
        string? warning = null;
        var mixtures = NemotronMixturePlan.Create(plan, identities, library, speakers, turns, token,
            expectedSpeakerCount is > 0);
        if (mixtures.Windows.Length > 0)
        {
            try
            {
                var review = new SpeakerInferenceRequest(template.Models, [], Backend: InferenceBackend.Cpu)
                {
                    Mixtures = mixtures
                };
                var output = await run(review, token).ConfigureAwait(false);
                mixtures.Apply(output.Scores ?? throw new InvalidDataException("Missing SOND scores."), speakers, turns);
                executions.AddRange(output.Executions.Where(s => executions.All(existing => existing.Stage != s.Stage)));
            }
            catch (Exception error) when (error is not OperationCanceledException && !token.IsCancellationRequested)
            {
                warning = "SpeechAnalysis.SondFailed";
                onFailure(warning, error);
            }
        }
        token.ThrowIfCancellationRequested();
        report(new("SpeechAnalysis.ProgressFinalize"));
        prior.ReviewFinal(speakers, turns, token);
        return new(resultId, Microseconds(range.Start),
            Microseconds(range.End), directory, speakers, turns)
        {
            OverlapWarning = warning,
            JointTiming = timing.Original, TimingResultId = timing.TimingResultId, TimingReused = timing.Reused,
            TimingMode = "koumori_joint", TimingCandidates = timing.Ranges,
            IncompatibleModels = snapshot?.IncompatibleModels ?? [], Executions = executions
        };
    }

    private static long Microseconds(MediaTime time) => time.ToTimestamp(new(1, 1_000_000), MediaTimeRounding.TO_EVEN).Value;
}
