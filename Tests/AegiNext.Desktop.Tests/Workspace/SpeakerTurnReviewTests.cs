using AegiNext.Desktop.Speech;

namespace AegiNext.Desktop.Tests.Workspace;

public sealed class SpeakerTurnReviewTests
{
    private const int RATE = SpeakerWaveFile.SAMPLE_RATE;
    private readonly Guid role = Guid.NewGuid();
    private readonly float[] known = [1, 0];
    private readonly float[] other = [0, 1];

    private SpeakerVoiceTemplate Template => new(role, "Known", Guid.NewGuid(), known, [known], ["sample"], []);
    private SpeakerVoiceIndex Library => new([], SpeakerRecognitionPolicy.CamPlus, [Template]);

    [Fact]
    public void WorkersRequireOneExplicitStepEvenWithVoiceReferences()
    {
        var request = new SpeakerInferenceRequest(new("p", "e", null, null, "campplus-zh-en"), [], Templates: [Template]);
        Assert.Throws<InvalidDataException>(request.ValidateStep);
        (request with { Training = true }).ValidateStep();
        (request with { CamWindows = [] }).ValidateStep();
        (request with { Nemotron = true }).ValidateStep();
        Assert.Throws<InvalidDataException>((request with { Nemotron = true, Training = true }).ValidateStep);
        Assert.Throws<InvalidDataException>((request with { CamWindows = [], Training = true }).ValidateStep);
        var progress = new SpeakerInferenceProgress(SpeakerInferenceProgress.REVIEW, 1, 3);
        Assert.True(SpeakerInferenceProgress.TryParse(progress.ToProtocolLine(), out var parsed));
        Assert.Equal(progress, parsed);
    }

    [Fact]
    public void SourceFeaturesAreSharedOnlyForExactIntervalsIncludingMissingVoice()
    {
        var reads = new List<(long, int)>();
        var audio = new SpeakerTurnEmbeddings((start, length) =>
        {
            reads.Add((start, length));
            return [(float)start];
        }, samples => samples[0] == 0 ? null : known);
        var turn = new SpeakerInferenceTurn(0, 0, 60 * RATE, false);
        Assert.Same(known, audio.ForRange(26 * RATE, 8 * RATE));
        Assert.Same(known, audio.ForTurn(turn));
        Assert.Same(known, audio.ForTurn(turn with { ReviewReason = "speaker_identity_uncertain" }));
        Assert.Null(audio.ForRange(0, RATE));
        Assert.Null(audio.ForRange(0, RATE));
        Assert.Null(audio.ForRange(0, 2 * RATE));
        Assert.Equal(3, reads.Count);
    }

    [Fact]
    public void LongTurnReportsBatchProgressAndCoversBothEndsWithoutDenseRescans()
    {
        var batches = new List<int>();
        var progress = new List<(long Done, long Total)>();
        var turn = new SpeakerInferenceTurn(0, 0, 60 * RATE, false);
        var speakers = new List<AnalyzedSpeaker> { new("speaker-1", role, "Known", .9) };
        var audio = new SpeakerTurnEmbeddings((_, n) =>
        {
            var pcm = new float[n];
            Array.Fill(pcm, .5f);
            pcm[0] = .25f;
            pcm[^1] = .75f;
            return pcm;
        }, _ => known, windows =>
        {
            if (batches.Count == 0)
            {
                Assert.Equal(.25f, windows[0][0]);
            }
            if (windows.Count < SpeakerTurnWindows.BATCH_SIZE)
            {
                Assert.Equal(.75f, windows[^1][^1]);
            }
            batches.Add(windows.Count);
            Assert.All(windows, samples => Assert.Equal(SpeakerTurnWindows.WIDTH, samples.Length));
            return windows.Select(_ => known).ToArray();
        });
        var output = SpeakerTurnReview.Apply([turn], speakers, Library, audio,
            (done, total) => progress.Add((done, total)));
        Assert.Equal(turn, Assert.Single(output));
        Assert.Equal([16, 16, 16, 16, 11], batches);
        Assert.Equal([0L, 16, 32, 48, 64, 75, 76], progress.Select(item => item.Done));
        Assert.All(progress, item => Assert.Equal(76, item.Total));
    }

    [Fact]
    public void MixedBatchSkipsSilenceAndKeepsEachTurnInOrder()
    {
        const int width = SpeakerTurnWindows.WIDTH;
        var calls = 0;
        var audio = new SpeakerTurnEmbeddings((start, n) =>
        {
            var pcm = new float[n];
            Array.Fill(pcm, start == 0 ? .5f : -.5f);
            Array.Clear(pcm, width, width);
            return pcm;
        }, _ => known, windows =>
        {
            calls++;
            Assert.Equal(6, windows.Count);
            return windows.Select(samples => samples[0] > 0 ? known : other).ToArray();
        });
        var work = 0;
        var result = SpeakerTurnWindows.Measure([new(0, 0, 4 * width, false), new(1, 4 * width, 8 * width, false)],
            [new("s1", role, "Known", .9), new("s2", null, "Other", null)], Library.Search, audio, n => work += n);
        Assert.Equal(8, work);
        Assert.Equal(1, calls);
        Assert.Equal(known, result[0]!.Interior);
        Assert.Equal(other, result[1]!.Interior);
    }

    [Fact]
    public void IndependentMatchNeverRenamesAnotherTurnOrChangesTemplate()
    {
        var speakers = new List<AnalyzedSpeaker> { new("speaker-1", null, "S1", null) };
        var turns = new List<SpeakerInferenceTurn>
        {
            new(0, 0, RATE, false, "speaker_identity_uncertain"),
            new(0, RATE, 2 * RATE, false),
            new(0, 2 * RATE, 3 * RATE, true, "overlap_review"),
            new(0, 3 * RATE, 4 * RATE, false, "target_voice_unverified"),
            new(0, 4 * RATE, 5 * RATE, false, null, "protected.wav")
        };
        var last = (0L, 0L);
        var library = Library;
        var output = SpeakerTurnReview.Apply(turns, speakers, library, new(
            (start, count) => start < 2 * RATE ? [(float)start] : throw new InvalidOperationException(),
            samples => samples[0] == 0 ? known : other), (done, total) => last = (done, total));
        Assert.Equal(role, speakers[output[0].Speaker].RoleId);
        Assert.Null(output[0].ReviewReason);
        Assert.Null(speakers[0].RoleId);
        Assert.Equal(turns.Skip(1), output.Skip(1));
        Assert.Equal(1, library.Count);
        Assert.Equal(1d, library.Search.Score(known, role));
        Assert.Equal(last.Item2, last.Item1);
        Assert.True(last.Item1 > 0);
    }

    [Fact]
    public void CompetitionAndTiedNamesCannotBeAutoAssigned()
    {
        var rival = Template with { RoleId = Guid.NewGuid(), Name = "Rival" };
        var library = new SpeakerVoiceIndex([], Library.Policy, [Template, rival]);
        var speakers = new List<AnalyzedSpeaker> { new("speaker-1", null, "S1", null) };
        var input = new SpeakerInferenceTurn(0, 0, RATE, false);
        var result = SpeakerTurnReview.Apply([input], speakers, library, new((_, n) => new float[n],
            _ => known), (_, _) => { });
        Assert.Equal(input, Assert.Single(result));
        Assert.Single(speakers);
    }

    [Fact]
    public void WeakSideOfChangeKeepsReviewAfterSentenceAlignment()
    {
        var speakers = new List<AnalyzedSpeaker> { new("speaker-1", role, "Known", .9) };
        var pcm = Enumerable.Repeat(.5f, 2 * RATE).Concat(Enumerable.Repeat(-.5f, 2 * RATE)).ToArray();
        var revised = SpeakerTurnReview.Apply([new(0, 0, 4 * RATE, false)], speakers, Library, new(
            (_, _) => pcm, audio => audio.Length > RATE || audio.Sum() > 0 ? known : other), (_, _) => { });
        Assert.Equal(2, revised.Count);
        Assert.Null(revised[0].ReviewReason);
        Assert.Equal(revised[0].EndSample, revised[1].StartSample);
        Assert.InRange(revised[1].StartSample, (long)(1.6 * RATE), (long)(2.4 * RATE));
        Assert.Equal("speaker_identity_conflict", revised[1].ReviewReason);
        var aligned = SpeakerTimingAlignment.Align(revised, [new(0, 4 * RATE)], 4 * RATE,
            new(new(0), new(4)), "", speakers: speakers, sentenceSpeakers: [0]);
        Assert.Equal(2, aligned.Count);
        Assert.Null(aligned[0].ReviewReason);
        Assert.Equal("speaker_identity_conflict", aligned[1].ReviewReason);
        Assert.Equal(4 * RATE, aligned[1].EndSample);
    }

    [Fact]
    public void WeakInheritedVoiceIsHeldAndSilentWindowsDoNotInventChanges()
    {
        var speakers = new List<AnalyzedSpeaker> { new("speaker-1", role, "Known", .9) };
        var input = new SpeakerInferenceTurn(0, 0, 2 * RATE, false);
        var revised = SpeakerTurnReview.Apply([input], speakers, Library, new((_, n) => new float[n],
            _ => other), (_, _) => { });
        Assert.True(Assert.Single(revised).PreserveReview);
        var empty = SpeakerTurnReview.Apply([input], speakers, Library, new((_, n) => new float[n],
            _ => null), (_, _) => { });
        Assert.NotNull(Assert.Single(empty).ReviewReason);
    }

    [Fact]
    public void ReferenceRequiresSeparateCleanTurnsOutsideGuardWithoutOverlapConflicts()
    {
        float[] local = [.8f, .6f];
        SpeakerTurnEvidence Seed(int i, int second) =>
            new(new(i, second * RATE, (second + 3) * RATE, false), local, false, local, []);
        var search = Library.Search;
        SpeakerTurnEvidence[] seeds = [Seed(0, 55), Seed(1, 61), Seed(2, 67)];
        var allowed = SpeakerSessionReferences.Build(seeds, 0, 45 * RATE, search, []);
        Assert.True(allowed.Support(role, local, .8) > .99);
        var nearby = SpeakerSessionReferences.Build(seeds, 0, 46 * RATE, search, []);
        Assert.Equal(.8, nearby.Support(role, local, .8));
        var clash = SpeakerSessionReferences.Build(seeds, 0, 45 * RATE, search, [(0, 1)]);
        Assert.Equal(.8, clash.Support(role, local, .8));
        seeds[0] = seeds[0] with { ChangeRisk = true };
        var risky = SpeakerSessionReferences.Build(seeds, 0, 45 * RATE, search, []);
        Assert.Equal(.8, risky.Support(role, local, .8));
    }

    [Fact]
    public void AnonymousGroupCanOnlyVetoAWeakMatch()
    {
        float[] guest = [.42f, .90752f];
        var references = SpeakerSessionReferences.Build(Enumerable.Range(1, 3).Select(i =>
            new SpeakerTurnEvidence(new(i, (60 + 7 * i) * RATE, (63 + 7 * i) * RATE, false),
                guest, false, guest, [])), 0, 45 * RATE, Library.Search, []);
        Assert.Equal(.42, references.Support(role, guest, .42));
        Assert.False(SpeakerTurnReview.Supported(guest, role, Library.Search, references));
        Assert.True(SpeakerTurnReview.Supported(known, role, Library.Search, references));
    }
}
