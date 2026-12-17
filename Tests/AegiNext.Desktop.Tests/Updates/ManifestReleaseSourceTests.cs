using System.Net;
using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Tests.Updates;

public sealed class ManifestReleaseSourceTests
{
    private const string MANIFEST = "https://yohuke-no-symphony.github.io/Aegisub-NEXT-Homepage/updates/desktop.json";
    private const string REDIRECT = "https://updates.example.org/updates/desktop.json";

    [Fact]
    public async Task StableChannelReadsOnlyTheManifestAndPreservesReleaseDetails()
    {
        using var handler = new UpdateHttpMessageHandler((request, _) =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Contains(request.Headers.Accept, value => value.MediaType == "application/json");
            Assert.Null(request.Headers.Authorization);
            var manifest = UpdateTestData.Manifest("rel/stable/0.12.0.1", "rel/beta/1.0.0.5");
            return Task.FromResult(UpdateTestData.Response(manifest));
        });
        using var client = new HttpClient(handler);

        var release = await new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None);

        Assert.Equal(MANIFEST, Assert.Single(handler.Requests).AbsoluteUri);
        Assert.NotNull(release);
        Assert.Equal(new Version(0, 12, 0, 1), release.Version);
        Assert.Equal("Release name", release.Name);
        Assert.Equal("## Changes\n- Fixed playback", release.ReleaseNotesMarkdown);
        Assert.Equal("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/tag/rel/stable/0.12.0.1", release.PageUri.AbsoluteUri);
    }

    [Theory]
    [InlineData(UpdateChannel.STABLE, null, "rel/beta/1.0.0.5", null)]
    [InlineData(UpdateChannel.INCLUDE_PRERELEASE, null, null, null)]
    [InlineData(UpdateChannel.INCLUDE_PRERELEASE, null, "rel/beta/1.0.0.5", "rel/beta/1.0.0.5")]
    [InlineData(UpdateChannel.INCLUDE_PRERELEASE, "rel/stable/1.0.0.2", null, "rel/stable/1.0.0.2")]
    [InlineData(UpdateChannel.INCLUDE_PRERELEASE, "rel/stable/1.0.0.0", "rel/beta/1.0.0.65534", "rel/stable/1.0.0.0")]
    [InlineData(UpdateChannel.INCLUDE_PRERELEASE, "rel/stable/1.0.0.2", "rel/beta/1.0.1.0", "rel/beta/1.0.1.0")]
    public async Task ChannelSelectionUsesCompleteReleaseIdentity(UpdateChannel channel, string? stable, string? beta, string? expected)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) =>
            Task.FromResult(UpdateTestData.Response(UpdateTestData.Manifest(stable, beta))));
        using var client = new HttpClient(handler);

        var release = await new ManifestReleaseSource(client).GetLatestAsync(channel, CancellationToken.None);

        Assert.Equal(expected, release?.TagName);
        Assert.Equal(MANIFEST, Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Fact]
    public async Task EveryCheckRediscoversTheCustomDomainAndUsesHttpsEvenForHttpLocations()
    {
        var target = "http://first.example.org/updates/desktop.json";
        using var handler = new UpdateHttpMessageHandler((request, _) => Task.FromResult(
            request.RequestUri!.AbsoluteUri == MANIFEST
                ? UpdateTestData.Redirect(target)
                : UpdateTestData.Response(UpdateTestData.Manifest(beta: "rel/beta/1.0.0.5"))));
        using var client = new HttpClient(handler);
        var source = new ManifestReleaseSource(client);

        var first = await source.GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);
        target = REDIRECT;
        var second = await source.GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);

        Assert.Equal("rel/beta/1.0.0.5", first?.TagName);
        Assert.Equal(first, second);
        Assert.Equal([MANIFEST, "https://first.example.org/updates/desktop.json", MANIFEST, REDIRECT],
            handler.Requests.Select(uri => uri.AbsoluteUri));
    }

    [Theory]
    [InlineData(MANIFEST)]
    [InlineData("/updates/desktop.json")]
    [InlineData("file:///updates/desktop.json")]
    [InlineData("https://user@updates.example.org/updates/desktop.json")]
    [InlineData("https://updates.example.org:1234/updates/desktop.json")]
    [InlineData("https://updates.example.org/other.json")]
    [InlineData(REDIRECT + "?location=other")]
    [InlineData(REDIRECT + "#other")]
    [InlineData("https://127.0.0.1/updates/desktop.json")]
    [InlineData("https://api.github.com/updates/desktop.json")]
    public async Task InvalidRedirectsAreRejectedBeforeTheSecondRequest(string location)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Redirect(location)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
        Assert.Equal(MANIFEST, Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Theory]
    [InlineData(MANIFEST)]
    [InlineData("https://other.example.org/updates/desktop.json")]
    public async Task CustomDomainCannotRedirectTheClientAgain(string destination)
    {
        using var handler = new UpdateHttpMessageHandler((request, _) => Task.FromResult(
            UpdateTestData.Redirect(request.RequestUri!.AbsoluteUri == MANIFEST ? REDIRECT : destination)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
        Assert.Equal([MANIFEST, REDIRECT], handler.Requests.Select(uri => uri.AbsoluteUri));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    public async Task HttpFailuresNeverFallBackToTheApi(int status)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)));
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));

        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Equal(MANIFEST, Assert.Single(handler.Requests).AbsoluteUri);
    }

    [Theory]
    [InlineData("rel/beta/1.2.3.4", null)]
    [InlineData(null, "rel/stable/1.2.3.4")]
    [InlineData("rel/stable/1.2.3", null)]
    [InlineData("v1.2.3.4", null)]
    [InlineData(null, "rel/beta/1.2.3.65535")]
    [InlineData(null, "rel/beta/1.2.3.4/../../other")]
    public async Task MalformedOrMismatchedChannelTagsFailTheCheck(string? stable, string? beta)
    {
        await AssertInvalidManifestAsync(UpdateTestData.Manifest(stable, beta));
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("""{"schemaVersion":2,"generatedAt":"2026-12-17T00:00:00Z","stable":null,"beta":null}""")]
    [InlineData("""{"schemaVersion":1,"generatedAt":"2026-12-17T00:00:00Z","stable":null}""")]
    [InlineData("""{"schemaVersion":1,"generatedAt":"2026-12-17T00:00:00Z","beta":null}""")]
    [InlineData("""{"schemaVersion":1,"generatedAt":"2026-12-17T00:00:00Z","stable":{},"beta":null}""")]
    [InlineData("""{"schemaVersion":1,"generatedAt":"2026-12-17T00:00:00Z","stable":null,"beta":null,"beta":null}""")]
    public async Task InvalidManifestsDoNotMasqueradeAsEmptyChannels(string json)
    {
        await AssertInvalidManifestAsync(json);
    }

    [Fact]
    public async Task OversizedResponsesAreRejectedEvenWithValidJson()
    {
        await AssertInvalidManifestAsync(UpdateTestData.Manifest() + new string(' ', 1024 * 1024));
    }

    [Fact]
    public async Task TimeoutAfterRedirectIsAFailureRatherThanUserCancellation()
    {
        using var handler = new UpdateHttpMessageHandler(async (request, token) =>
        {
            if (request.RequestUri!.AbsoluteUri == MANIFEST)
            {
                return UpdateTestData.Redirect(REDIRECT);
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The request must be cancelled.");
        });
        using var client = new HttpClient(handler);
        var source = new ManifestReleaseSource(client, TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAsync<TimeoutException>(() => source.GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None));
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task CallerCancellationRemainsCancellation()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new UpdateHttpMessageHandler(async (_, token) =>
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The request must be cancelled.");
        });
        using var client = new HttpClient(handler);
        using var cancellation = new CancellationTokenSource();
        var pending = new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }

    private static async Task AssertInvalidManifestAsync(string json)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response(json)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ManifestReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
        Assert.Equal(MANIFEST, Assert.Single(handler.Requests).AbsoluteUri);
    }
}
