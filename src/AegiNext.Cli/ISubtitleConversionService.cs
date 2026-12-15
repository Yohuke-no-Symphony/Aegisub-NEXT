using AegiNext.SubtitleFormats;

namespace AegiNext.Cli;

/// <summary>Convert the subtitle or project completely into the target subtitle format, and write it down as per the command.</summary>
public interface ISubtitleConversionService
{
    /// <summary>Read and convert the input data, while returning all the necessary diagnostic information.</summary>
    Task<SubtitleFormatWriteResult> ConvertAsync(string inputPath, string target, CancellationToken cancellationToken);
}
