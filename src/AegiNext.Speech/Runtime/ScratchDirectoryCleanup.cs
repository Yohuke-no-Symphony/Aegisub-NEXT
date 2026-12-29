using System.Diagnostics;

namespace AegiNext.Speech;

public static class ScratchDirectoryCleanup
{
    // The driver or a file scanner may briefly keep a worker directory open after exit.
    // A failed cleanup must never replace the analysis result, cancellation or original error.
    public static async Task RemoveAsync(string path)
    {
        for (var retry = 0; retry < 3; retry++)
        {
            if (TryRemove(path, warn: false))
            {
                return;
            }
            await Task.Delay(50 << retry).ConfigureAwait(false);
        }
        TryRemove(path);
    }

    public static bool TryRemove(string path, bool warn = true)
    {
        try
        {
            Directory.Delete(path, recursive: true);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (warn)
            {
                Trace.TraceWarning("Could not remove a temporary work directory: {0}", error.Message);
            }
            return false;
        }
    }
}
