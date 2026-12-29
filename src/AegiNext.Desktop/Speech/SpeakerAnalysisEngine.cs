using AegiNext.Application.Tasks;
using AegiNext.Desktop.I18n;

namespace AegiNext.Desktop.Speech;

internal static class SpeakerAnalysisEngine
{
    private const string DECODE = "SpeechAnalysis.ProgressDecode";

    internal static async Task<SpeakerAnalysisResult> AnalyzeAsync(SpeakerAnalysisRequest request,
        SpeakerPrecisionTiming timing, Func<string, CancellationToken, Task> prepareInput, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var resultId = Guid.NewGuid();
        var directory = Path.GetFullPath(Path.Combine(request.ScratchDirectory, "speaker-" + resultId.ToString("N")));
        Directory.CreateDirectory(directory);
        var stage = DECODE;
        var succeeded = false;
        void Report(AegiTaskProgress progress)
        {
            Volatile.Write(ref stage, progress.Stage ?? DECODE);
            request.ReportProgress(progress);
        }

        try
        {
            Report(new(DECODE));
            var sourcePath = Path.Combine(directory, SpeakerInferenceWorker.INPUT);
            await prepareInput(sourcePath, cancellationToken).ConfigureAwait(false);
            new SpeakerWaveFile(sourcePath).DeleteDiarizationContext();
            var result = await SpeakerNemotronAnalysis.RunAsync(resultId, directory, request, timing,
                Report, cancellationToken).ConfigureAwait(false);
            succeeded = true;
            return result;
        }
        catch (TimeoutException failure)
        {
            throw new TimeoutException(Localization.Format("SpeechAnalysis.Stalled", Localization.Get(Volatile.Read(ref stage))), failure);
        }
        finally
        {
            if (!succeeded)
            {
                await ScratchDirectoryCleanup.RemoveAsync(directory).ConfigureAwait(false);
            }
        }
    }
}
