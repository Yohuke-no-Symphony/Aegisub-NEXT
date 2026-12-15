using System.Globalization;
using System.Text.Json;
using AegiNext.Core.Projects;
using AegiNext.Export.Worker;

namespace AegiNext.Export.Tests;

/// <summary>Protocol verification and project loading errors at the public entrance of independent workers.</summary>
public sealed class ExportWorkerHostTests
{
    /// <summary>An empty input generates a unique error report before loading the project and native modules.</summary>
    [Fact]
    public async Task MissingInputReturnsProtocolErrorWithoutLoadingProject()
    {
        using var input = new StringReader(string.Empty);
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var errors = new StringWriter(CultureInfo.InvariantCulture);
        var loaded = false;

        var exitCode = await ExportWorkerHost.RunAsync(input, output, errors, _ =>
        {
            loaded = true;
            return new();
        });

        Assert.Equal(1, exitCode);
        Assert.False(loaded);
        var message = JsonSerializer.Deserialize<ExportWorkerMessage>(output.ToString(), ExportWire.Options)!;
        Assert.Equal("error", message.Type);
        Assert.Contains("snapshot request", message.Error, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidDataException), errors.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Old protocols must be rejected before deserialization occurs in the application. Valid protocols, on the other hand, allow applications to continue loading even if there are errors during deserialization.</summary>
    [Theory]
    [InlineData(0, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(ExportWire.VERSION, true)]
    public async Task ProtocolValidationPrecedesTheApplicationProjectLoader(int version, bool expectedLoad)
    {
        var job = new ExportWorkerJob(JsonSerializer.SerializeToElement(new ProjectDocument(), ExportWire.Options), Path.GetTempPath(), Path.GetTempPath(), ".mkv",
            "ffmpeg", ExportWorkerOperation.BURN_IN, new(VideoCodec.H264, "medium", 20, AudioExportMode.None, 192000, RateControlMode: VideoRateControlMode.CRF),
            ProtocolVersion: version);
        using var input = new StringReader(JsonSerializer.Serialize(job, ExportWire.Options));
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        using var errors = new StringWriter(CultureInfo.InvariantCulture);
        var loaded = false;

        var exitCode = await ExportWorkerHost.RunAsync(input, output, errors, project =>
        {
            loaded = true;
            Assert.Equal(job.Project.GetRawText(), project.GetRawText());
            throw new InvalidDataException("application project rejected");
        });

        Assert.Equal(1, exitCode);
        Assert.Equal(expectedLoad, loaded);
        var message = JsonSerializer.Deserialize<ExportWorkerMessage>(output.ToString(), ExportWire.Options)!;
        Assert.Equal("error", message.Type);
        Assert.Contains(expectedLoad ? "application project rejected" : "protocol", message.Error, StringComparison.Ordinal);
    }
}
