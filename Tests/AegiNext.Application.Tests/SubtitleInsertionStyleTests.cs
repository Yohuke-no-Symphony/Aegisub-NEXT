using AegiNext.Core.Editing;
using AegiNext.Core.Projects;

namespace AegiNext.Application.Tests;

public sealed class SubtitleInsertionStyleTests
{
    [Fact]
    public void ContinuousTypingInAnEmptyLineCoalescesAllThreeStylesAndPreservesSpaces()
    {
        var line = new SubtitleLine();
        var original = Document(line);
        var style = new SubtitleInsertionStyle(new() { Bold = true },
            new() { Fill = SceneColor.Transparent }, new() { StrokeWidth = 0 });
        var document = original;
        foreach (var text in new[] { "  ", "字", "\n", "  👩‍💻" })
        {
            document = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id,
                document.Subtitles[0].Text.Length, 0, text, style);
        }

        var result = ProjectStore.Deserialize(ProjectStore.Serialize(document)).Subtitles[0];
        Assert.Equal("  字\n  👩‍💻", result.Text);
        Assert.Equal(new SubtitleInlineSpan(0, result.Text.Length, style.Body!), Assert.Single(result.InlineSpans));
        Assert.Equal(new SubtitleKaraokeStyleSpan(0, result.Text.Length, style.Active, style.Inactive),
            Assert.Single(result.KaraokeStyleSpans));
        Assert.Empty(result.Karaoke);
        Assert.Empty(result.InactiveKaraoke);
        Assert.Equal(line.Style, result.Style);
        Assert.Same(line, original.Subtitles[0]);
    }

    [Fact]
    public void NewStylesReplaceInheritedOverridesAndEachStateCanClearOrInheritIndependently()
    {
        var line = StyledLine();
        var document = Document(line);
        var style = new SubtitleInsertionStyle(new() { Italic = true }, Active: new());
        var result = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, 1, 0, "X", style).Subtitles[0];

        Assert.Equal("aXb", result.Text);
        Assert.Collection(result.InlineSpans,
            first => Assert.Equal(new SubtitleInlineSpan(0, 1, line.InlineSpans[0].Style), first),
            inserted => Assert.Equal(new SubtitleInlineSpan(1, 1, style.Body!), inserted),
            last => Assert.Equal(new SubtitleInlineSpan(2, 1, line.InlineSpans[0].Style), last));
        var previous = line.KaraokeStyleSpans[0];
        Assert.Collection(result.KaraokeStyleSpans,
            first => Assert.Equal(previous with { Utf16Length = 1 }, first),
            inserted => Assert.Equal(new SubtitleKaraokeStyleSpan(1, 1, null, previous.InactiveStyle), inserted),
            last => Assert.Equal(previous with { Utf16Start = 2, Utf16Length = 1 }, last));

        var cleared = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, 2, 0, "X",
            new(Body: new(), Inactive: new())).Subtitles[0];
        Assert.Equal(line.InlineSpans, cleared.InlineSpans);
        Assert.Collection(cleared.KaraokeStyleSpans,
            original => Assert.Equal(previous, original),
            inserted => Assert.Equal(new SubtitleKaraokeStyleSpan(2, 1, previous.ActiveStyle), inserted));
    }

    [Theory]
    [InlineData("a", 1, "\u0301X", 2)]
    [InlineData("\u0301", 0, "XY", 0)]
    public void OnlyWholeNewGraphemesReceiveInsertionStyles(string text, int position, string insertion, int newStart)
    {
        var line = new SubtitleLine { Text = text };
        var style = new SubtitleInsertionStyle(new() { Bold = true }, new() { StrokeBlur = 3 });
        var result = ProjectEditingOperations.ReplaceSubtitleTextRange(Document(line), line.Id, position, 0,
            insertion, style).Subtitles[0];

        Assert.Equal(new SubtitleInlineSpan(newStart, 1, style.Body!), Assert.Single(result.InlineSpans));
        Assert.Equal(new SubtitleKaraokeStyleSpan(newStart, 1, style.Active), Assert.Single(result.KaraokeStyleSpans));
    }

    [Theory]
    [InlineData(0, 1, "XY")]
    [InlineData(0, 1, "")]
    [InlineData(1, 0, "\u0301")]
    [InlineData(1, 0, "")]
    public void ReplacementDeletionAndCompositionWithAnExistingCharacterKeepTheOriginalMapping(
        int start, int length, string replacement)
    {
        var line = StyledLine();
        var document = Document(line);
        var expected = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, start, length, replacement);
        var actual = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, start, length, replacement,
            new(new(), new(), new()));

        Assert.Equal(expected.Subtitles[0].Text, actual.Subtitles[0].Text);
        Assert.Equal(expected.Subtitles[0].InlineSpans.ToArray(), actual.Subtitles[0].InlineSpans.ToArray());
        Assert.Equal(expected.Subtitles[0].KaraokeStyleSpans.ToArray(), actual.Subtitles[0].KaraokeStyleSpans.ToArray());
        if (length == 0 && replacement.Length == 0)
        {
            Assert.Same(document, actual);
        }
    }

    [Fact]
    public void StyledInsertionKeepsExistingTimingAndAnimationRangeMapping()
    {
        var line = new SubtitleLine
        {
            Text = "abc",
            Karaoke = [new(0, 2, new(0), new(1), SceneColor.White)],
            InactiveKaraoke = [new(2, 1, new(1), new(2), SceneColor.Black)],
            AnimationRanges = [new(Guid.NewGuid(), 0, 2)]
        };
        var document = Document(line);
        var style = new SubtitleInsertionStyle(new() { Bold = true }, new() { FillBlur = 3 }, new() { StrokeWidth = 4 });
        var preview = ProjectEditingOperations.ReplaceSubtitleTextRange(line, 1, 0, "字", style);
        var result = ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, 1, 0, "字", style).Subtitles[0];

        Assert.Equal(result.Text, preview.Text);
        Assert.Equal(result.Karaoke.ToArray(), preview.Karaoke.ToArray());
        Assert.Equal(result.InactiveKaraoke.ToArray(), preview.InactiveKaraoke.ToArray());
        Assert.Equal(result.AnimationRanges.ToArray(), preview.AnimationRanges.ToArray());
        Assert.Equal(result.InlineSpans.ToArray(), preview.InlineSpans.ToArray());
        Assert.Equal(result.KaraokeStyleSpans.ToArray(), preview.KaraokeStyleSpans.ToArray());
        Assert.Equal(line.Karaoke[0] with { Utf16Length = 3 }, Assert.Single(result.Karaoke));
        Assert.Equal(line.InactiveKaraoke[0] with { Utf16Start = 3 }, Assert.Single(result.InactiveKaraoke));
        Assert.Equal(line.AnimationRanges[0] with { Utf16Length = 3 }, Assert.Single(result.AnimationRanges));
        Assert.Equal(new SubtitleInlineSpan(1, 1, style.Body!), Assert.Single(result.InlineSpans));
        Assert.Equal(new SubtitleKaraokeStyleSpan(1, 1, style.Active, style.Inactive), Assert.Single(result.KaraokeStyleSpans));
    }

    [Fact]
    public void PreviewAndCommitBothRejectGraphemesJoiningTwoTimingGroups()
    {
        var line = new SubtitleLine
        {
            Text = "👩👧",
            Karaoke = [new(0, 2, new(0), new(1), SceneColor.White), new(2, 2, new(1), new(2), SceneColor.White)]
        };
        var document = Document(line);
        var style = new SubtitleInsertionStyle(new() { Italic = true });
        Assert.Throws<InvalidOperationException>(() =>
            ProjectEditingOperations.ReplaceSubtitleTextRange(line, 2, 0, "\u200d", style));
        Assert.Throws<InvalidOperationException>(() =>
            ProjectEditingOperations.ReplaceSubtitleTextRange(document, line.Id, 2, 0, "\u200d", style));
        Assert.Same(line, document.Subtitles[0]);
    }

    private static SubtitleLine StyledLine() => new()
    {
        Text = "ab",
        InlineSpans = [new(0, 2, new() { Bold = true })],
        KaraokeStyleSpans = [new(0, 2, new() { StrokeWidth = 3 }, new() { ShadowBlur = 2 })]
    };

    private static ProjectDocument Document(SubtitleLine line) => new()
    {
        Subtitles = [line],
        Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
    };
}
