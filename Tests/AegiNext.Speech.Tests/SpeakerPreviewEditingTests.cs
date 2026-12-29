using AegiNext.Core.Projects;
using AegiNext.Core.Timing;

namespace AegiNext.Speech.Tests;

public sealed class SpeakerPreviewEditingTests
{
    private readonly ProjectSpeaker role = new() { Name = "A" };

    [Fact]
    public void ShiftWithinSelectionPreservesVoiceButInvalidatesEvidenceAndAudioStem()
    {
        var turn = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(9), new(11), "text", true, null, true, 0, 0.98)
        {
            GroupId = Guid.NewGuid(), CandidateIndices = [2], SuggestedSpeakerId = role.Id
        };
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(8), new(14), [role], [turn]);
        var updated = SpeakerPreviewEditing.Retiming(preview,
            new Dictionary<Guid, MediaTimeRange> { [turn.Id] = new(new(10), new(13)) });
        var item = Assert.Single(updated.Turns);
        Assert.True(item.TimingEdited);
        Assert.False(item.HasTargetAudio);
        Assert.Null(item.GroupId);
        Assert.Null(item.SuggestedSpeakerId);
        Assert.Null(item.VoiceMatchScore);
        Assert.Empty(item.CandidateIndices);
        Assert.Equal(role.Id, item.SpeakerId);
        Assert.True(turn.HasTargetAudio);
        Assert.Throws<ArgumentOutOfRangeException>(() => SpeakerPreviewEditing.Split(preview, turn.Id, new(9)));
        Assert.Throws<ArgumentOutOfRangeException>(() => SpeakerPreviewEditing.Paste(preview, [turn], new(13)));
        var line = Assert.Single(SpeakerReview.SelectSubtitles(updated, [turn.Id])!);
        Assert.Equal(item.Start, line.Start);
        Assert.Equal(item.End, line.End);
        Assert.Equal(turn.Text, line.Text);
    }

    [Fact]
    public void MergeKeepsReviewFlagsAndRejectsInterveningSameRoleOverlapsAndOtherSpeakers()
    {
        var a = new SpeakerTurnPreview(Guid.NewGuid(), role.Id, new(1), new(2), "a", false, null, false, 0);
        var b = a with { Id = Guid.NewGuid(), Start = new(3), End = new(4), Text = "b", ReviewReason = "speaker_overlap" };
        var preview = new SpeakerAnalysisPreview(Guid.NewGuid(), new(0), new(6), [role], [a, b]);
        var selected = new HashSet<Guid> { a.Id, b.Id };
        var merged = Assert.Single(SpeakerPreviewEditing.Merge(preview, selected).Turns);
        Assert.Equal("a\nb", merged.Text);
        Assert.True(merged.NeedsReview);
        Assert.Throws<ArgumentException>(() => SpeakerPreviewEditing.Merge(preview with
            { Turns = [a, b with { SpeakerId = Guid.NewGuid() }] }, selected));
        Assert.Throws<ArgumentException>(() => SpeakerPreviewEditing.Merge(preview with
            { Turns = [a, b with { Start = new(3, 2) }] }, selected));
        Assert.Throws<ArgumentException>(() => SpeakerPreviewEditing.Merge(preview with
            { Turns = [a, b, a with { Id = Guid.NewGuid(), Start = new(2), End = new(3) }] }, selected));
    }

    [Fact]
    public async Task EditedAudioUsesProjectTimeRelativeToTheAnalyzedSelection()
    {
        var directory = Directory.CreateTempSubdirectory();
        using var result = new SpeakerAnalysisResult(Guid.NewGuid(), 12_000_000, 15_000_000, directory.FullName, [], []);
        var audio = new float[3 * SpeakerWaveFile.SAMPLE_RATE];
        audio.AsSpan(SpeakerWaveFile.SAMPLE_RATE, SpeakerWaveFile.SAMPLE_RATE).Fill(.5f);
        SpeakerWaveFile.Write(result.OriginalAudioPath, audio);
        var excerpt = Path.Combine(directory.FullName, "excerpt.wav");
        await result.WriteExcerptAsync(0, false, excerpt, default, new(new(13), new(14)));
        var output = new SpeakerWaveFile(excerpt);
        Assert.Equal(SpeakerWaveFile.SAMPLE_RATE, output.SampleCount);
        Assert.InRange(output.Read(0, 1)[0], .49f, .51f);
    }
}
