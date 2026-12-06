using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering.Fonts;
using AegiNext.Rendering.SubtitleFormats;
using AegiNext.SubtitleFormats;

namespace AegiNext.Rendering.Tests.Reference;

public sealed class AssFontSizeReferenceTests
{
    [LibassReferenceTheory]
    [InlineData("MMMM")]
    [InlineData(@"{\fs64}MMMM")]
    [InlineData(@"{\t(0,3000,\fs96)}MMMM")]
    [InlineData(@"{\t(0,3000,\fs+10)}MMMM")]
    public void ImportedAndReexportedAssMatchIndependentAbsoluteInkDimensions(string text)
    {
        var catalog = new SystemFontCatalog([ApplicationFontFixture.Latin()], SystemFontCatalog.Empty);
        using var sizes = new AssFontSizeResolver(AppContext.BaseDirectory, catalog);
        var source = ReferenceSubtitleProject.Script(text);
        var imported = ReferenceSubtitleProject.Import(source, sizes);
        Assert.Equal(48 * 1000d / 1519, imported.Subtitles[0].Style.FontSize, 8);
        using var exportSizes = new AssFontSizeResolver(AppContext.BaseDirectory, catalog, imported.Assets);
        var exported = AssSubtitleFormat.Write(imported, fontSizeResolver: exportSizes);
        using var renderer = ReferenceSubtitleProject.Renderer();
        using var reference = new LibassReferenceRenderer();

        foreach (var time in new long[] { 0, 1000, 2000, 3000 })
        {
            var expected = reference.Render(source, time);
            AssertInkSize(expected, ReferenceSubtitleProject.Render(renderer, imported, time));
            AssertInkSize(expected, reference.Render(exported.Text, time));
        }
    }

    [LibassReferenceFact]
    public void NewlyAuthoredSubtitleRetainsNativeInkDimensionsInExportedAss()
    {
        var font = new ProjectAsset(Guid.NewGuid(), ProjectAssetKind.FONT, "Fixtures/NotoSans.ttf");
        var line = new SubtitleLine
        {
            Text = "MMMM", Start = new MediaTime(0), End = new MediaTime(4),
            Style = new()
            {
                Scaling = new() { ReferenceWidth = 640, ReferenceHeight = 360 },
                FontSize = 48, FontFamily = "Noto Sans", FontAssetId = font.Id, StrokeWidth = 0,
                ShadowOffset = new(0, 0), ShadowColor = SceneColor.Transparent
            }
        };
        var document = new ProjectDocument
        {
            Width = 640, Height = 360, Assets = [font], Subtitles = [line],
            Layers = [new() { Kind = LayerKind.SUBTITLE, SubtitleId = line.Id, Start = line.Start, End = line.End }]
        };
        using var sizes = new AssFontSizeResolver(AppContext.BaseDirectory, SystemFontCatalog.Empty, document.Assets);
        var output = AssSubtitleFormat.Write(document, fontSizeResolver: sizes);
        Assert.Equal(48 * 1519d / 1000, AssSubtitleFormat.Parse(output.Text, 640, 360).Lines[0].Style.FontSize, 8);
        using var renderer = ReferenceSubtitleProject.Renderer();
        using var reference = new LibassReferenceRenderer();

        AssertInkSize(ReferenceSubtitleProject.Render(renderer, document, 1000), reference.Render(output.Text, 1000));
    }

    private static void AssertInkSize(SubtitleReferenceFrame expected, SubtitleReferenceFrame actual)
    {
        var expectedInk = expected.InkBounds();
        var actualInk = actual.InkBounds();
        var expectedWidth = expectedInk.Right - expectedInk.Left + 1;
        var expectedHeight = expectedInk.Bottom - expectedInk.Top + 1;
        var actualWidth = actualInk.Right - actualInk.Left + 1;
        var actualHeight = actualInk.Bottom - actualInk.Top + 1;
        Assert.True(expectedWidth > 0 && expectedHeight > 0);
        Assert.InRange(actualWidth, expectedWidth - 2, expectedWidth + 2);
        Assert.InRange(actualHeight, expectedHeight - 2, expectedHeight + 2);
    }
}
