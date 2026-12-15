using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.SubtitleFormats;

namespace AegiNext.Rendering.Tests.Reference;

/// <summary>Use the handwritten ASS format and compare it with the actual file exports to determine the final margin settings for libass.</summary>
public sealed class AssResetStyleMarginReferenceTests
{
    /// <summary>Ultimately, the naming mechanism is used to reset the line break and automatic margin settings for an entire row. This ensures that the elements remain aligned as originally intended.</summary>
    [LibassReferenceTheory]
    [InlineData(@"{\rAlternate}Fj Fj Fj Fj")]
    [InlineData(@"Fj Fj Fj Fj{\rAlternate}")]
    [InlineData(@"{\rThird}Fj Fj{\rAlternate} Fj Fj")]
    public void FinalResetStyleControlsWholeLineWrappingAndAutomaticPlacement(string text)
    {
        AssertRoundTripCoverage(File(text));
    }

    /// <summary>In dialogue mode, non-zero values are used for priority-based selection along each axis. For the remaining axes, the final reset method is still applied.</summary>
    [LibassReferenceTheory]
    [InlineData(100, 0, 55)]
    [InlineData(0, 100, 0)]
    public void DialogueOverridesFinalResetMarginsIndependently(int left, int right, int vertical)
    {
        AssertRoundTripCoverage(File(@"Fj Fj Fj Fj{\rAlternate}", left, right, vertical));
    }

    /// <summary>Even with explicit position and origin rotation, the line break width is still determined by the effective margin.</summary>
    [LibassReferenceFact]
    public void ResetStyleWrappingRemainsEffectiveWithPositionAndRotationOrigin()
    {
        AssertRoundTripCoverage(File(@"{\rAlternate\pos(320,100)\org(300,80)\frz37}Fj Fj Fj Fj"));
    }

    /// <summary>The first explicit alignment is not named; it is simply overridden by the default settings. The vertical margins use the final style specified.</summary>
    [LibassReferenceFact]
    public void FirstExplicitAlignmentAndFinalResetMarginsRemainIndependent()
    {
        AssertRoundTripCoverage(File(@"{\an3\rAlternate}Fj Fj Fj Fj"));
    }

    /// <summary>Resetting the margins to their original values for styles with unknown definitions. The width of narrow lines in previously named styles is not preserved.</summary>
    [LibassReferenceTheory]
    [InlineData(@"\r")]
    [InlineData(@"\rMissing")]
    public void TrailingBareAndUnknownResetRestoreOriginalStyleMargins(string reset)
    {
        AssertRoundTripCoverage(File(@"{\rAlternate}Fj Fj Fj Fj{" + reset + "}", 0, 0, 55));
    }

    private static void AssertRoundTripCoverage(string source)
    {
        var parsed = AssSubtitleFormat.Parse(source, 640, 360);
        var document = ProjectEditingOperations.ImportSubtitleLines(new() { Width = 640, Height = 360 }, parsed, "Reset style reference");
        var restored = ProjectStore.Deserialize(ProjectStore.Serialize(document));
        var written = AssSubtitleFormat.Write(restored);
        using var reference = new LibassReferenceRenderer();
        foreach (var time in new long[] { 0, 733, 3999 })
        {
            var expected = reference.Render(source, time);
            var actual = reference.Render(written.Text, time);
            var expectedEnergy = expected.Energy(3);
            var actualEnergy = actual.Energy(3);
            Assert.True(expectedEnergy > 100 && actualEnergy > 100, $"Empty reference ink at {time} ms.");
            Assert.InRange(Math.Abs(actualEnergy / expectedEnergy - 1), 0, 0.02);
            Assert.InRange(Math.Abs(actual.MaximumAlpha - expected.MaximumAlpha), 0, 0.005);
            for (var channel = 0; channel < 4; channel++)
            {
                var difference = 0d;
                for (var index = channel; index < expected.Pixels.Length; index += 4)
                {
                    difference += Math.Abs(actual.Pixels[index] - expected.Pixels[index]);
                }
                Assert.InRange(difference / expectedEnergy, 0, 0.02);
            }
            var expectedBounds = expected.InkBounds();
            var actualBounds = actual.InkBounds();
            Assert.InRange(Math.Abs(actualBounds.Left - expectedBounds.Left), 0, 1);
            Assert.InRange(Math.Abs(actualBounds.Top - expectedBounds.Top), 0, 1);
            Assert.InRange(Math.Abs(actualBounds.Right - expectedBounds.Right), 0, 1);
            Assert.InRange(Math.Abs(actualBounds.Bottom - expectedBounds.Bottom), 0, 1);
        }
    }

    private static string File(string text, int left = 0, int right = 0, int vertical = 0)
    {
        return $$"""
            [Script Info]
            ScriptType: v4.00+
            PlayResX: 640
            PlayResY: 360
            WrapStyle: 1
            ScaledBorderAndShadow: yes
            YCbCr Matrix: None
            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,Noto Sans,48,&H0000FF00,&H000000FF,&H00FF0000,&HFF000000,0,0,0,0,100,100,0,0,1,0,0,7,32,32,32,1
            Style: Alternate,Noto Sans,48,&H0000FF00,&H000000FF,&H00FF0000,&HFF000000,0,0,0,0,100,100,0,0,1,0,0,3,280,280,70,1
            Style: Third,Noto Sans,48,&H0000FF00,&H000000FF,&H00FF0000,&HFF000000,0,0,0,0,100,100,0,0,1,0,0,5,110,150,50,1
            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:00.00,0:00:04.00,Default,,{{left}},{{right}},{{vertical}},,{{text}}
            """;
    }
}
