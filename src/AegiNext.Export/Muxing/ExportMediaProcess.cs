using System.Diagnostics;
using System.Globalization;
using System.Text;
using AegiNext.Core.Timing;

namespace AegiNext.Export.Muxing;

internal static class ExportMediaProcess
{
    internal static Task RunAsync(string executable, IReadOnlyList<string> arguments,
        Action<MediaTime> reportPosition, CancellationToken cancellationToken, string? failureMessage = null)
    {
        return RunToolAsync(executable, arguments, line =>
        {
            const string PREFIX = "out_time_us=";
            if (line.StartsWith(PREFIX, StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(PREFIX.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
            {
                reportPosition(new(microseconds, 1000000));
            }
        }, true, cancellationToken, failureMessage);
    }

    internal static Task RunProbeAsync(string executable, IReadOnlyList<string> arguments,
        Action<string> readPacket, CancellationToken cancellationToken)
    {
        return RunToolAsync(executable, arguments, readPacket, false, cancellationToken, null);
    }

    private static async Task RunToolAsync(string executable, IReadOnlyList<string> arguments,
        Action<string> readLine, bool muxing, CancellationToken cancellationToken, string? failureMessage)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var timeout = new CancellationTokenSource(TimeSpan.FromHours(24));
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        using var process = new Process();
        process.StartInfo = new()
        {
            FileName = executable, UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        process.Start();
        process.StandardInput.Close();
        using var cancelled = lifetime.Token.Register(static state => Stop((Process)state!), process);
        var errors = ReadErrorsAsync(process.StandardError);
        try
        {
            while (await process.StandardOutput.ReadLineAsync(lifetime.Token).ConfigureAwait(false) is { } line)
            {
                if (line.Length > 4096)
                {
                    throw new InvalidDataException("A media tool output line exceeds the length limit.");
                }

                readLine(line);
            }

            await process.WaitForExitAsync(lifetime.Token).ConfigureAwait(false);
            var diagnostics = await errors.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                if (muxing)
                {
                    throw new NotSupportedException((failureMessage ?? "The target container cannot preserve all source streams or the added subtitles as-is. Choose a compatible container.") +
                        Environment.NewLine + diagnostics);
                }

                throw new InvalidDataException($"Unable to validate the audio packet: {diagnostics}");
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && timeout.IsCancellationRequested)
        {
            throw new TimeoutException("The media tool exceeded its 24-hour timeout. Its process tree was stopped.");
        }
        finally
        {
            Stop(process);
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            await errors.ConfigureAwait(false);
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException)
        {
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }
    }

    private static async Task<string> ReadErrorsAsync(StreamReader reader)
    {
        var result = new StringBuilder();
        var buffer = new char[4096];
        while (true)
        {
            var count = await reader.ReadAsync(buffer).ConfigureAwait(false);
            if (count == 0)
            {
                break;
            }

            result.Append(buffer, 0, Math.Min(count, Math.Max(0, 65536 - result.Length)));
        }

        return result.ToString();
    }
}
