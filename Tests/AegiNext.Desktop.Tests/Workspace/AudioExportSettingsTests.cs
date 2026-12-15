using AegiNext.Desktop.Editing;
using AegiNext.Desktop.Panels.Export;
using AegiNext.Export;

namespace AegiNext.Desktop.Tests.Workspace;

/// <summary>Verified that the draft of independent audio tracks does not interfere with the draft of video encoding.</summary>
[Collection("Workspace session")]
public sealed class AudioExportSettingsTests
{
    /// <summary>The hidden videos in the draft are skipped during the recording process. However, the original errors that occurred after the recording can still be identified.</summary>
    [Fact]
    public async Task AudioMethodPreservesVideoDraftsAndProjectIdentity()
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var model = context.Session.ViewModel.Export;
        var snapshot = context.Editor.Snapshot;
        model.QualityText = "unfinished quality";
        model.VideoBitrateText = "unfinished video bitrate";
        model.AudioMode = 1;
        model.AudioBitrateText = "unfinished video audio bitrate";

        model.SelectedMethod = ExportMethod.AUDIO;

        Assert.True(model.IsAudioExport);
        Assert.False(model.IsBurnIn);
        Assert.False(model.IsSubtitleMux);
        Assert.True(context.Session.TryCommitDrafts(false));
        model.AudioExport.Format = AudioFileFormat.Mp3;
        model.AudioExport.BitrateText = "256";
        Assert.True(context.Session.TryCommitDrafts(false));
        model.SelectedMethod = ExportMethod.SUBTITLE_MUX;
        model.SelectedMethod = ExportMethod.AUDIO;
        Assert.Equal(AudioFileFormat.Mp3, model.AudioExport.Format);
        Assert.Equal("256", model.AudioExport.BitrateText);
        model.SelectedMethod = ExportMethod.BURN_IN;

        Assert.False(context.Session.TryCommitDrafts(false));
        Assert.Equal("QualityInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Equal("unfinished quality", model.QualityText);
        Assert.Equal("unfinished video bitrate", model.VideoBitrateText);
        Assert.Equal("unfinished video audio bitrate", model.AudioBitrateText);
        Assert.Same(snapshot, context.Editor.Snapshot);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>The validate function does not verify the hidden bitrate for lossless formats and copy modes. When switching back to lossy encoding, it is still necessary to perform corrections.</summary>
    [Theory]
    [InlineData(AudioFileFormat.Copy)]
    [InlineData(AudioFileFormat.Wav)]
    [InlineData(AudioFileFormat.Flac)]
    public async Task InactiveInvalidBitrateSurvivesFormatRoundTrip(AudioFileFormat format)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var model = context.Session.ViewModel.Export;
        model.SelectedMethod = ExportMethod.AUDIO;
        model.AudioExport.Format = AudioFileFormat.Mp3;
        model.AudioExport.BitrateText = "unfinished bitrate";

        model.AudioExport.Format = format;
        var settings = model.AudioExport.CaptureSettings();

        Assert.Equal(format, settings.Format);
        Assert.False(model.AudioExport.IsBitrateActive);
        Assert.True(context.Session.TryCommitDrafts(false));
        Assert.Equal("unfinished bitrate", model.AudioExport.BitrateText);
        model.AudioExport.Format = AudioFileFormat.Mp3;

        Assert.True(model.AudioExport.IsBitrateActive);
        var error = Assert.Throws<ExportSettingsValidationException>(() => model.AudioExport.CaptureSettings());
        Assert.Equal("AudioExportBitrateInput", error.FieldKey);
        Assert.False(context.Session.TryCommitDrafts(false));
        Assert.Equal("AudioExportBitrateInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Equal("unfinished bitrate", model.AudioExport.BitrateText);
        Assert.False(context.Editor.CanUndo);
    }

    /// <summary>Each format has its own upper limit for bitrate. Immutable settings are used, and illegal inputs are not allowed to be processed.</summary>
    [Theory]
    [InlineData(AudioFileFormat.Mp3, "320", 320000, "321", 320)]
    [InlineData(AudioFileFormat.Aac, "512", 512000, "513", 512)]
    [InlineData(AudioFileFormat.Opus, "512", 512000, "513", 512)]
    public async Task ActiveBitrateLimitsMatchTheSelectedFormat(AudioFileFormat format,
        string valid, int expected, string invalid, int maximum)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var model = context.Session.ViewModel.Export.AudioExport;
        model.Format = format;
        model.BitrateText = valid;

        var settings = model.CaptureSettings();
        model.BitrateText = invalid;

        Assert.True(model.IsBitrateActive);
        Assert.Equal(maximum, model.BitrateMaximum);
        Assert.Equal(format, settings.Format);
        Assert.Equal(expected, settings.Bitrate);
        Assert.Throws<ExportSettingsValidationException>(() => model.CaptureSettings());
        Assert.Equal(invalid, model.BitrateText);
    }

    /// <summary>The active bitrate field rejects values below the minimum and values that cannot be represented as integers.</summary>
    [Theory]
    [InlineData("31")]
    [InlineData("192.5")]
    [InlineData("invalid")]
    public async Task InvalidActiveBitratesRemainUncommitted(string raw)
    {
        await using var context = new WorkspaceSessionTestContext();
        await context.InitializeAsync();
        var model = context.Session.ViewModel.Export;
        model.SelectedMethod = ExportMethod.AUDIO;
        model.AudioExport.Format = AudioFileFormat.Aac;
        model.AudioExport.BitrateText = raw;

        Assert.False(context.Session.TryCommitDrafts(false));

        Assert.Equal("AudioExportBitrateInput", context.Session.ViewModel.InvalidFieldKey);
        Assert.Equal(raw, model.AudioExport.BitrateText);
        Assert.False(context.Editor.CanUndo);
    }
}
