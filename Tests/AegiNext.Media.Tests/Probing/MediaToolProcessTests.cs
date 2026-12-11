using AegiNext.Media.Processes;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AegiNext.Media.Probing;

namespace AegiNext.Media.Tests.Probing;

public sealed class MediaToolProcessTests
{
    [Fact]
    public void FixtureAppHostCarriesItsOwnRuntime()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "ProbeTestHost");
        var executable = Path.Combine(directory, "AegiNext.Media.TestHost" + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        Assert.True(File.Exists(executable), $"Fixture apphost missing: {executable}");
        using var configuration = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "AegiNext.Media.TestHost.runtimeconfig.json")));
        var runtime = configuration.RootElement.GetProperty("runtimeOptions");
        Assert.False(runtime.TryGetProperty("framework", out _));
        Assert.Contains(runtime.GetProperty("includedFrameworks").EnumerateArray(),
            framework => framework.GetProperty("name").GetString() == "Microsoft.NETCore.App");
        var hostPolicy = OperatingSystem.IsWindows() ? "hostpolicy.dll" : OperatingSystem.IsMacOS() ? "libhostpolicy.dylib" : "libhostpolicy.so";
        Assert.True(File.Exists(Path.Combine(directory, hostPolicy)));
    }

    [Fact]
    public async Task PassesPathsAndMetacharactersAsLiteralArguments()
    {
        var values = new[] { "字幕 文件.mkv", "a\"b'c", "$(echo injected)", "-leading", "a;b&c", "" };
        var result = await RunAsync(["arguments", .. values]);

        Assert.Equal(0, result.ExitCode);
        Assert.Equal(values, JsonSerializer.Deserialize<string[]>(result.StandardOutput));
        Assert.Empty(result.StandardError);
    }

    [Fact]
    public async Task PreservesNonzeroExitEvenWhenJsonLooksValid()
    {
        var result = await RunAsync(["exit"]);

        Assert.Equal(7, result.ExitCode);
        Assert.Equal("{\"streams\":[]}", result.StandardOutput);
        Assert.Equal("fixture failure", result.StandardError);
    }

    [Fact]
    public async Task DrainsBothPipesWithoutDeadlock()
    {
        var result = await RunAsync(["pipes"], limit: 1024 * 1024);

        Assert.Equal(409600, result.StandardOutput.Length);
        Assert.Equal(409600, result.StandardError.Length);
    }

    [Theory]
    [InlineData("stdout")]
    [InlineData("stderr")]
    public async Task RejectsUnboundedOutputAndStopsTheProcess(string stream)
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => RunAsync(["overflow", stream], limit: 1000));

        Assert.Contains("1000", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TimeoutKillsAndReapsTheChild()
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"aeginext-pid-{Guid.NewGuid():N}");
        try
        {
            var error = await Assert.ThrowsAsync<TimeoutException>(() => RunAsync(["wait", pidFile], timeout: TimeSpan.FromSeconds(5)));
            Assert.Contains("execution limit", error.Message, StringComparison.Ordinal);
            AssertStopped(pidFile);
        }
        finally
        {
            File.Delete(pidFile);
            File.Delete(pidFile + ".writing");
        }
    }

    [Fact]
    public async Task HandlesSplitLinesAndDiscardsOversizedProgressWithoutCapturingOutput()
    {
        var outputLines = new List<string>();
        var errorLines = new List<string>();
        var monitor = new MediaToolProcessMonitor(TimeSpan.FromSeconds(5),
            line => { outputLines.Add(line); return true; },
            line => { errorLines.Add(line); return false; });

        var result = await RunAsync(["progress-lines"], limit: 128, captureStandardOutput: false, monitor: monitor);

        Assert.Equal(0, result.ExitCode);
        Assert.Empty(result.StandardOutput);
        Assert.Equal("noise\rprogress 3\nend", result.StandardError);
        Assert.Equal(["progress 1", "progress 2"], outputLines);
        Assert.Equal(["noise", "progress 3", "end"], errorLines);
    }

    [Theory]
    [InlineData("advance", true)]
    [InlineData("repeat", false)]
    public async Task OnlyMeaningfulProgressExtendsTheInactivityDeadline(string mode, bool completes)
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"aeginext-pid-{Guid.NewGuid():N}");
        var highest = 0;
        var monitor = new MediaToolProcessMonitor(TimeSpan.FromSeconds(2), OnStandardOutputLine: line =>
        {
            const string PROGRESS = "progress ";
            if (!line.StartsWith(PROGRESS, StringComparison.Ordinal) ||
                !int.TryParse(line.AsSpan(PROGRESS.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ||
                value <= highest)
            {
                return false;
            }

            highest = value;
            return true;
        });
        try
        {
            var task = RunAsync(["progress", pidFile, mode], captureStandardOutput: false, monitor: monitor);
            if (completes)
            {
                var result = await task;
                Assert.Equal(0, result.ExitCode);
                Assert.Equal(8, highest);
            }
            else
            {
                var error = await Assert.ThrowsAsync<TimeoutException>(() => task);
                Assert.Contains("reported no progress", error.Message, StringComparison.Ordinal);
                Assert.Equal(1, highest);
            }

            AssertStopped(pidFile);
        }
        finally
        {
            File.Delete(pidFile);
            File.Delete(pidFile + ".writing");
        }
    }

    [Fact]
    public async Task PreservesAnObserverFailureDuringCleanup()
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"aeginext-pid-{Guid.NewGuid():N}");
        var failure = new InvalidOperationException("observer failed");
        var monitor = new MediaToolProcessMonitor(TimeSpan.FromSeconds(5), OnStandardOutputLine: _ => throw failure);
        try
        {
            var result = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                RunAsync(["progress", pidFile, "repeat"], monitor: monitor));
            Assert.Same(failure, result);
            AssertStopped(pidFile);
        }
        finally
        {
            File.Delete(pidFile);
            File.Delete(pidFile + ".writing");
        }
    }

    [Fact]
    public async Task CancellationKeepsCallerTokenAndReapsTheProcessTree()
    {
        var pidFile = Path.Combine(Path.GetTempPath(), $"aeginext-pid-{Guid.NewGuid():N}");
        var descendantPidFile = pidFile + ".child";
        using var cancellation = new CancellationTokenSource();
        Task<MediaToolProcessOutput>? task = null;
        try
        {
            task = RunAsync(["wait-tree", pidFile, descendantPidFile], cancellationToken: cancellation.Token,
                monitor: new(TimeSpan.FromSeconds(5)));
            var deadline = Stopwatch.StartNew();
            while (!(File.Exists(pidFile) && File.Exists(descendantPidFile)) && deadline.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(20, cancellation.Token);
            }

            Assert.True(File.Exists(pidFile));
            Assert.True(File.Exists(descendantPidFile));
            await cancellation.CancelAsync();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.Equal(cancellation.Token, error.CancellationToken);
            AssertStopped(pidFile);
            await AssertDescendantStoppedAsync(descendantPidFile);
        }
        finally
        {
            await cancellation.CancelAsync();
            if (task is not null)
            {
                try
                {
                    await task;
                }
                catch (OperationCanceledException)
                {
                }
            }

            File.Delete(pidFile);
            File.Delete(pidFile + ".writing");
            File.Delete(descendantPidFile);
            File.Delete(descendantPidFile + ".writing");
        }
    }

    [Fact]
    public async Task AlreadyCancelledDoesNotStartAProcess()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            MediaToolProcess.RunAsync("this-executable-does-not-exist", [], TimeSpan.FromSeconds(1), 1, 1, cancellation.Token));
    }

    private static Task<MediaToolProcessOutput> RunAsync(string[] args, int limit = 65536, TimeSpan? timeout = null,
        CancellationToken cancellationToken = default, bool captureStandardOutput = true, MediaToolProcessMonitor? monitor = null)
    {
        var host = Path.Combine(AppContext.BaseDirectory, "ProbeTestHost",
            "AegiNext.Media.TestHost" + (OperatingSystem.IsWindows() ? ".exe" : string.Empty));
        return MediaToolProcess.RunAsync(host, args, timeout ?? TimeSpan.FromSeconds(10), limit, limit, cancellationToken,
            workingDirectory: null, captureStandardOutput: captureStandardOutput, monitor: monitor);
    }

    private static void AssertStopped(string pidFile)
    {
        var pid = int.Parse(File.ReadAllText(pidFile), CultureInfo.InvariantCulture);
        try
        {
            using var process = Process.GetProcessById(pid);
            Assert.True(process.HasExited);
        }
        catch (ArgumentException)
        {
        }
    }

    private static async Task AssertDescendantStoppedAsync(string pidFile)
    {
        var pid = int.Parse(File.ReadAllText(pidFile), CultureInfo.InvariantCulture);
        try
        {
            using var process = Process.GetProcessById(pid);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (ArgumentException)
        {
        }
    }
}
