using AegiNext.Core.Editing;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.SubtitleFormats;

namespace AegiNext.Application.Tests;

/// <summary>Verify the event rotation origin in the leading common text; the mixed nested cases only protect the existing track parsing, and do not prove the semantic equivalence of the libass nested animations.</summary>
public sealed class AssRotationOriginTransformPrefixTests
{
    /// <summary>The forms of each transform parameter and their nesting positions adopt the first valid origin, while maintaining public export for both directions.</summary>
    [Theory]
    [InlineData(@"\t(comment\org(200,140))")]
    [InlineData(@"\t(2,comment\org(200,140))")]
    [InlineData(@"\t(0,1000,comment\org(200,140))")]
    [InlineData(@"\t(0,1000,2,comment\org(200,140))")]
    [InlineData(@"\t(comment\t(inner\org(200,140))\org(300,250))")]
    [InlineData(@"\t(0,1000,\t(inner\org(200,140))\org(300,250))")]
    [InlineData(@"\t(comment\org(200,140))\r\org(300,250)")]
    [InlineData(@"\org(200,140)\t(comment\org(300,250))")]
    public void LeadingTextOriginSurvivesPublicImportAndExport(string tags)
    {
        var parsed = Parse(@"{\pos(120,80)\frz23" + tags + "}Axis");
        var clip = Assert.Single(parsed.Clips);

        Assert.Equal(new ScenePoint(80, 60), clip.Transform.Position);
        Assert.Equal(new ScenePoint(80, 60), clip.Transform.Pivot);
        Assert.Equal("Axis", clip.Line.Text);
        AssertNoOriginLoss(parsed);

        var document = ProjectEditingOperations.ImportSubtitleLines(new() { Width = 640, Height = 360 }, parsed, "ASS");
        var written = AssSubtitleFormat.Write(document);
        Assert.Contains(@"\org(200,140)", written.Text, StringComparison.Ordinal);
        Assert.Contains(@"\pos(120,80)", written.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(written.Diagnostics, diagnostic => diagnostic.Code is "Ass.RotationOrigin" or "Ass.TransformPivotAnimation");

        var roundTrip = AssSubtitleFormat.Parse(written.Text, 640, 360);
        Assert.Equal(clip.Transform, Assert.Single(roundTrip.Clips).Transform);
        AssertNoOriginLoss(roundTrip);
    }

    /// <summary>When filtering nested pure origin, it retains both the outer rotation track and its evaluation results. The semantics of the libass for this mixed nesting notation is not verified.</summary>
    [Fact]
    public void NestedOriginKeepsTheExistingOuterRotationTrack()
    {
        var parsed = Parse(@"{\pos(120,80)\frz23\t(0,1000,\t(comment\org(200,140))\frz47)}Axis");
        var clip = Assert.Single(parsed.Clips);
        var rotation = Assert.Single(clip.Tracks.Where(track => track.Property == AnimationProperty.ROTATION_3D));

        Assert.Equal(new ScenePoint(80, 60), clip.Transform.Pivot);
        Assert.Equal(new SceneVector3(0, 0, -23), SceneEvaluator.EvaluateTrack(rotation, MediaTime.Zero).Vector3);
        Assert.Equal(new SceneVector3(0, 0, -35), SceneEvaluator.EvaluateTrack(rotation, new(1, 2)).Vector3);
        Assert.Equal(new SceneVector3(0, 0, -47), SceneEvaluator.EvaluateTrack(rotation, new(3, 2)).Vector3);
        AssertNoOriginLoss(parsed);
    }

    /// <summary>The original identification retains the existing outer color tracks, without verifying the semantics of the mixed nesting notation used in libass.</summary>
    [Fact]
    public void NestedOriginKeepsTheExistingOuterColorTrack()
    {
        var parsed = Parse(@"{\pos(120,80)\frz23\t(0,1000,\t(comment\org(200,140))\1c&H0000FF&)}Axis");
        var clip = Assert.Single(parsed.Clips);
        var fill = Assert.Single(clip.Tracks.Where(track => track.Property == AnimationProperty.FILL));

        Assert.Equal(new ScenePoint(80, 60), clip.Transform.Pivot);
        Assert.NotEqual(SceneEvaluator.EvaluateTrack(fill, MediaTime.Zero), SceneEvaluator.EvaluateTrack(fill, new(1)));
        AssertNoOriginLoss(parsed);
    }

    /// <summary>When the nested geometry is discarded, the outer track is retained. The origin transformation reports the loss, but the complete source geometry is not inferred.</summary>
    [Fact]
    public void MixedNestedTransformKeepsItsUnsupportedDiagnosticAndTheOuterAnimation()
    {
        var parsed = Parse(@"{\pos(120,80)\frz23\t(0,1000,\t(comment\org(200,140)\frz97)\frz47)}Axis");
        var clip = Assert.Single(parsed.Clips);
        var rotation = Assert.Single(clip.Tracks.Where(track => track.Property == AnimationProperty.ROTATION_3D));

        Assert.Equal(default, clip.Transform.Pivot);
        Assert.Equal(new SceneVector3(0, 0, -35), SceneEvaluator.EvaluateTrack(rotation, new(1, 2)).Vector3);
        Assert.Contains(parsed.Diagnostics, diagnostic => diagnostic.Code == "Ass.UnsupportedTag");
        Assert.Contains(parsed.Diagnostics, diagnostic => diagnostic.Code == "Ass.RotationOrigin");
    }

    /// <summary>The processing of leading text does not introduce any additional strict numerical rules. Illegal entries will still be detected locally.</summary>
    [Fact]
    public void MalformedNumberRemainsDiagnosedAndDoesNotConsumeTheValidOrigin()
    {
        var parsed = Parse(@"{\pos(120,80)\frz23\t(comment\org(no,140)\org(200,140))}Axis");

        Assert.Equal(new ScenePoint(80, 60), Assert.Single(parsed.Clips).Transform.Pivot);
        Assert.Single(parsed.Diagnostics.Where(diagnostic => diagnostic.Code == "Ass.RotationOrigin"));
        Assert.DoesNotContain(parsed.Diagnostics, diagnostic => diagnostic.Code is "Ass.UnsupportedTag" or "Ass.TransformTiming");
    }

    /// <summary>The syntax and numbers are valid, but the first origin points that exceed the native range still consume event origins. The subsequent values cannot replace them.</summary>
    [Fact]
    public void UnstorableFirstOriginIsNotReplacedByTheFollowingOrigin()
    {
        var parsed = Parse(@"{\pos(120,80)\frz23\t(comment\org(2000000000,140)\org(200,140))}Axis");
        var clip = Assert.Single(parsed.Clips);

        Assert.Equal(new ScenePoint(), clip.Transform.Position);
        Assert.Equal(new ScenePoint(), clip.Transform.Pivot);
        Assert.Equal(-23, clip.Transform.Rotation);
        Assert.Contains(parsed.Diagnostics, diagnostic => diagnostic.Code == "Ass.RotationOrigin");
    }

    private static AssImportResult Parse(string body) => AssSubtitleFormat.Parse("""
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 640
        PlayResY: 360
        WrapStyle: 2
        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, Outline, Shadow, Alignment
        Style: Default,Noto Sans,20,&H00FFFFFF,0,0,7
        [Events]
        Format: Layer, Start, End, Style, Text
        Dialogue: 0,0:00:10.00,0:00:12.00,Default,
        """ + body, 640, 360);

    private static void AssertNoOriginLoss(AssImportResult parsed)
    {
        Assert.DoesNotContain(parsed.Diagnostics, diagnostic => diagnostic.Code is "Ass.RotationOrigin" or "Ass.UnsupportedTag" or "Ass.TransformTiming");
    }
}
