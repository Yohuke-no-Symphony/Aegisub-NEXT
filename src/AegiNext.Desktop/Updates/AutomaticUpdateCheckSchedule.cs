using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace AegiNext.Desktop.Updates;

internal sealed class AutomaticUpdateCheckSchedule(string preferencesDirectory, TimeProvider? timeProvider = null)
{
    private readonly string path = Path.Combine(preferencesDirectory, "last-automatic-update-check.txt");
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

    internal bool TryReserveToday()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var stream = File.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var today = Encoding.UTF8.GetBytes(clock.GetLocalNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
            Span<byte> previous = stackalloc byte[today.Length];
            if (stream.ReadAtLeast(previous, previous.Length, throwOnEndOfStream: false) == previous.Length &&
                previous.SequenceEqual(today))
            {
                return false;
            }

            stream.Position = 0;
            stream.Write(today);
            stream.SetLength(today.Length);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("Could not reserve the automatic update check: {0}", error.Message);
            return false;
        }
    }
}
