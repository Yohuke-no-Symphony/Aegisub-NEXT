using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace AegiNext.Media.TestHost;

/// <summary>
/// Provides reliable cross-platform processes for testing media adapters.
/// </summary>
public static class ProbeTestHost
{
    private static async Task<int> Main(string[] args)
    {
        switch (args[0])
        {
            case "-v":
                return await VideoTimingProbeTestHost.RunAsync(args).ConfigureAwait(false);
            case "arguments":
                Console.Write(JsonSerializer.Serialize(args[1..]));
                return 0;
            case "exit":
                Console.Write("{\"streams\":[]}");
                Console.Error.Write("fixture failure");
                return 7;
            case "pipes":
                for (var index = 0; index < 100; index++)
                {
                    await Console.Out.WriteAsync(new string('o', 4096)).ConfigureAwait(false);
                    await Console.Error.WriteAsync(new string('e', 4096)).ConfigureAwait(false);
                }

                return 0;
            case "overflow":
                var output = args[1] == "stderr" ? Console.Error : Console.Out;
                while (true)
                {
                    await output.WriteAsync(new string('x', 4096)).ConfigureAwait(false);
                    await output.FlushAsync().ConfigureAwait(false);
                }
            case "progress-lines":
                await Console.Out.WriteAsync("progress 1\r").ConfigureAwait(false);
                await Console.Out.FlushAsync().ConfigureAwait(false);
                await Console.Out.WriteAsync("\n" + new string('x', 100_000) + "\nprogress ").ConfigureAwait(false);
                await Console.Out.FlushAsync().ConfigureAwait(false);
                await Console.Out.WriteAsync("2").ConfigureAwait(false);
                await Console.Error.WriteAsync("noise\rprogress 3\nend").ConfigureAwait(false);
                return 0;
            case "progress":
                await WriteProcessIdAsync(args[1]).ConfigureAwait(false);
                var advancing = args[2] == "advance";
                for (var index = 1; index <= 8 || !advancing; index++)
                {
                    Console.WriteLine(FormattableString.Invariant($"progress {(advancing ? index : 1)}"));
                    Console.WriteLine("diagnostic");
                    await Task.Delay(350).ConfigureAwait(false);
                }
                return 0;
            case "wait":
                await WriteProcessIdAsync(args[1]).ConfigureAwait(false);
                await Task.Delay(Timeout.InfiniteTimeSpan).ConfigureAwait(false);
                return 0;
            case "wait-tree":
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
                start.ArgumentList.Add("wait");
                start.ArgumentList.Add(args[2]);
                using (var child = Process.Start(start)!)
                {
                    await WriteProcessIdAsync(args[1]).ConfigureAwait(false);
                    await child.WaitForExitAsync().ConfigureAwait(false);
                    return child.ExitCode;
                }
            default:
                return 64;
        }
    }

    private static async Task WriteProcessIdAsync(string file)
    {
        await File.WriteAllTextAsync(file + ".writing", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)).ConfigureAwait(false);
        File.Move(file + ".writing", file);
    }
}
