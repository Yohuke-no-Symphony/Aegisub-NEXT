using System.Diagnostics;

namespace AegiNext.Application.Presets;

internal static class EffectLibraryFileLease
{
    private const int WINDOWS_SHARING_VIOLATION = unchecked((int)0x80070020);
    private const int DARWIN_WOULD_BLOCK = 35;
    private const int LINUX_WOULD_BLOCK = 11;

    internal static async Task<FileStream> AcquireAsync(string path, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var started = Stopwatch.GetTimestamp();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException error) when (error.HResult is WINDOWS_SHARING_VIOLATION or DARWIN_WOULD_BLOCK or LINUX_WOULD_BLOCK &&
                Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
