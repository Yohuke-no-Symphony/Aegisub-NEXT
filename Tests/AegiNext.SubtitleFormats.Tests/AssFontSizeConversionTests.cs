using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.SubtitleFormats;

namespace AegiNext.SubtitleFormats.Tests;

public sealed class AssFontSizeConversionTests : IAssFontSizeResolver
{
    [Theory]
    [InlineData(640, 360, 1)]
    [InlineData(1280, 720, 2)]
    public void ImportExportPreservesEffectiveSizesAcrossFontChangesAndNamedResets(int width, int height, int scale)
    {
        var source = Script(@"A{\fnSecond}B{\fs60}C{\fs+5}D{\rAlt\fs}E{\r}F");
        var imported = AssSubtitleFormat.Parse(source, width, height, fontSizeResolver: this);
        var line = Assert.Single(imported.Lines);

        AssertSizes(line, [24 * scale, 36 * scale, 45 * scale, 67.5 * scale, 30 * scale, 24 * scale]);
        var exported = AssSubtitleFormat.Write(Document(imported, width, height), fontSizeResolver: this);
        var assSizes = Assert.Single(AssSubtitleFormat.Parse(exported.Text, width, height).Lines);
        AssertSizes(assSizes, [48 * scale, 48 * scale, 60 * scale, 90 * scale, 40 * scale, 48 * scale]);
    }

    [Fact]
    public void StyleOnlyImportUsesFontMetricsAndKeepsTheSourceReferenceDimensions()
    {
        var parsed = AssSubtitleFormat.ParseStyles(Script("Test"), fontSizeResolver: this);

        Assert.Collection(parsed.Styles,
            item =>
            {
                Assert.Equal("Default", item.Name);
                Assert.Equal(24, item.Style.FontSize);
                Assert.Equal(640, item.Style.Scaling.ReferenceWidth);
                Assert.Equal(360, item.Style.Scaling.ReferenceHeight);
            },
            item => Assert.Equal(30, item.Style.FontSize));
    }

    [Fact]
    public void AssNumberAboveTheNativeMaximumCanConvertToAValidNativeSize()
    {
        var source = Script("A").Replace("Default,First,48,", "Default,First,8192,", StringComparison.Ordinal);
        var imported = AssSubtitleFormat.Parse(source, 640, 360, fontSizeResolver: this);
        AssertSizes(Assert.Single(imported.Lines), [4096]);

        var exported = AssSubtitleFormat.Write(Document(imported, 640, 360), fontSizeResolver: this);
        Assert.Contains("First,8192,", exported.Text, StringComparison.Ordinal);
        AssertSizes(Assert.Single(AssSubtitleFormat.Parse(exported.Text, 640, 360, fontSizeResolver: this).Lines), [4096]);
    }

    [Fact]
    public void MissingMetricsRetainTheAssNumberAndProduceDiagnosticsInBothDirections()
    {
        var source = Script(@"A{\fnUnknown Family\fs65}B");
        var imported = AssSubtitleFormat.Parse(source, 640, 360, fontSizeResolver: this);
        AssertSizes(Assert.Single(imported.Lines), [24, 65]);
        Assert.Contains(imported.Diagnostics, IsUnknownFontDiagnostic);

        var exported = AssSubtitleFormat.Write(Document(imported, 640, 360), fontSizeResolver: this);
        Assert.Contains(exported.Diagnostics, IsUnknownFontDiagnostic);
        AssertSizes(Assert.Single(AssSubtitleFormat.Parse(exported.Text, 640, 360).Lines), [48, 65]);
    }

    [Fact]
    public void NativeFontChangeWithAnInheritedSizeEmitsAnAssSizeForEachFont()
    {
        var imported = AssSubtitleFormat.Parse(Script(@"A{\fnSecond}B"), 640, 360);
        var exported = AssSubtitleFormat.Write(Document(imported, 640, 360), fontSizeResolver: this);

        AssertSizes(Assert.Single(AssSubtitleFormat.Parse(exported.Text, 640, 360).Lines), [96, 64]);
        AssertSizes(Assert.Single(AssSubtitleFormat.Parse(exported.Text, 640, 360, fontSizeResolver: this).Lines), [48, 48]);
    }

    [Fact]
    public void FallbackGlyphsKeepTheRequestedFontsScaleAndProduceDiagnosticsInBothDirections()
    {
        var imported = AssSubtitleFormat.Parse(Script("A字"), 640, 360, fontSizeResolver: this);
        AssertSizes(Assert.Single(imported.Lines), [24, 24]);
        Assert.Contains(imported.Diagnostics, diagnostic => diagnostic.Code == "Ass.FontSizeFontFallback");

        var exported = AssSubtitleFormat.Write(Document(imported, 640, 360), fontSizeResolver: this);
        AssertSizes(Assert.Single(AssSubtitleFormat.Parse(exported.Text, 640, 360).Lines), [48, 48]);
        Assert.Contains(exported.Diagnostics, diagnostic => diagnostic.Code == "Ass.FontSizeFontFallback");
    }

    [Theory]
    [InlineData(@"\fs96", 36, 54)]
    [InlineData(@"\fs+5", 30, 45)]
    public void FontAnimationSamplesUseEachRunsFinalFontMetric(string target, double firstMidpoint, double secondMidpoint)
    {
        var source = Script(@"{\t(0,2000," + target + @")}A{\fnSecond}B");
        var imported = AssSubtitleFormat.Parse(source, 640, 360, fontSizeResolver: this);
        var document = Document(imported, 640, 360);
        Assert.Equal(firstMidpoint, EvaluatedFontSize(document, 0, new(1)), 8);
        Assert.Equal(secondMidpoint, EvaluatedFontSize(document, 1, new(1)), 8);

        var exported = AssSubtitleFormat.Write(document, fontSizeResolver: this);
        var reimported = AssSubtitleFormat.Parse(exported.Text, 640, 360, fontSizeResolver: this);
        var roundTrip = Document(reimported, 640, 360);
        Assert.Equal(firstMidpoint, EvaluatedFontSize(roundTrip, 0, new(1)), 8);
        Assert.Equal(secondMidpoint, EvaluatedFontSize(roundTrip, 1, new(1)), 8);
    }

    bool? IAssFontSizeResolver.HasAllGlyphs(SubtitleStyle style, string text)
    {
        return style.FontFamily != "First" || !text.Contains('字');
    }

    double? IAssFontSizeResolver.ResolveScale(SubtitleStyle style)
    {
        return style.FontFamily switch
        {
            "First" => 0.5,
            "Second" => 0.75,
            _ => null
        };
    }

    private static bool IsUnknownFontDiagnostic(SubtitleFormatDiagnostic diagnostic)
    {
        return diagnostic.Code == "Ass.FontSizeMetricsUnavailable" &&
            diagnostic.Message.Contains("Unknown Family", StringComparison.Ordinal);
    }

    private static void AssertSizes(SubtitleLine line, double[] expected)
    {
        var sizes = Enumerable.Range(0, line.Text.Length).Select(offset => StyleAt(line, offset).FontSize);
        Assert.Equal(expected, sizes);
    }

    private static double EvaluatedFontSize(ProjectDocument document, int offset, MediaTime time)
    {
        var line = Assert.Single(document.Subtitles);
        var evaluated = SceneEvaluator.EvaluateLayer(Assert.Single(document.Layers), line, time);
        return SubtitleAnimationEvaluation.ApplyStyleAnimations(evaluated, StyleAt(line, offset), offset,
            SubtitleAnimationState.NORMAL).FontSize;
    }

    private static SubtitleStyle StyleAt(SubtitleLine line, int offset)
    {
        return line.InlineSpans.FirstOrDefault(span => span.Utf16Start <= offset && offset < span.Utf16Start + span.Utf16Length)
            ?.Style.ApplyTo(line.Style) ?? line.Style;
    }

    private static ProjectDocument Document(AssImportResult imported, int width, int height)
    {
        return new() { Width = width, Height = height, Subtitles = imported.Lines, Layers = imported.Layers };
    }

    private static string Script(string body)
    {
        return $$"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: 640
            PlayResY: 360
            WrapStyle: 1
            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,First,48,&H00FFFFFF,&H000000FF,&H00000000,&HFF000000,0,0,0,0,100,100,0,0,1,0,0,7,10,10,10,1
            Style: Alt,Second,40,&H00FFFFFF,&H000000FF,&H00000000,&HFF000000,0,0,0,0,100,100,0,0,1,0,0,7,10,10,10,1
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.00,0:00:04.00,Default,,0,0,0,,{{body}}
            """;
    }
}
