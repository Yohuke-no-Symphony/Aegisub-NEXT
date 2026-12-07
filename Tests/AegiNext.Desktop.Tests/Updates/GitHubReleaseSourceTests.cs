using System.Net;
using System.Net.Http.Headers;
using System.Text;
using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Tests.Updates;

public sealed class GitHubReleaseSourceTests
{
    [Fact]
    public async Task StableChannelUsesLatestAndPreservesMarkdown()
    {
        using var handler = new UpdateHttpMessageHandler((request, _) =>
        {
            Assert.Equal("/repos/Yohuke-no-Symphony/Aegisub-NEXT/releases/latest", request.RequestUri!.AbsolutePath);
            Assert.Contains(request.Headers.Accept, value => value.MediaType == "application/vnd.github+json");
            Assert.Contains(request.Headers.UserAgent, value => value.Product?.Name == "AegiNext");
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(UpdateTestData.Response(UpdateTestData.Json("v0.8.0", prerelease: false)));
        });
        using var client = new HttpClient(handler);
        var source = new GitHubReleaseSource(client);

        var release = await source.GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None);

        Assert.NotNull(release);
        Assert.Equal(new Version(0, 8, 0, 0), release.Version);
        Assert.Equal("0.8.0 Beta", release.Name);
        Assert.Equal("## Changes\n- Fixed playback", release.ReleaseNotesMarkdown);
        Assert.Equal("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/tag/v0.8.0", release.PageUri.AbsoluteUri);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task PrereleaseChannelFollowsPagesAndSelectsHighestNumericVersion()
    {
        const string NEXT = "https://api.github.com/repos/Yohuke-no-Symphony/Aegisub-NEXT/releases?per_page=100&page=2";
        using var handler = new UpdateHttpMessageHandler((request, _) => Task.FromResult(
            request.RequestUri!.Query.Contains("page=2", StringComparison.Ordinal)
                ? UpdateTestData.Response("[" + UpdateTestData.Json("v0.10.0", prerelease: false) + "]")
                : UpdateTestData.Response("[" + string.Join(',',
                    UpdateTestData.Json("rel/beta/0.9.0.0"),
                    UpdateTestData.Json("v99.0.0", draft: true),
                    UpdateTestData.Json("unrecognized")) + "]", NEXT)));
        using var client = new HttpClient(handler);

        var release = await new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);

        Assert.NotNull(release);
        Assert.Equal(new Version(0, 10, 0, 0), release.Version);
        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(NEXT, handler.Requests[1].AbsoluteUri);
    }

    [Fact]
    public async Task PrereleasesAreCandidatesAndMissingDescriptionUsesAnEmptyBody()
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(
            UpdateTestData.Response("[" + UpdateTestData.Json(name: null, body: null) + "]")));
        using var client = new HttpClient(handler);

        var release = await new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);

        Assert.NotNull(release);
        Assert.Equal("rel/beta/0.8.0.0", release.Name);
        Assert.Equal(string.Empty, release.ReleaseNotesMarkdown);
    }

    [Fact]
    public async Task StableReleaseWinsAnEqualNumericVersionTie()
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response(
            "[" + UpdateTestData.Json() + "," + UpdateTestData.Json("v0.8.0", prerelease: false, name: "Stable") + "]")));
        using var client = new HttpClient(handler);

        var release = await new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);

        Assert.Equal("Stable", release!.Name);
    }

    [Theory]
    [InlineData("rel/beta/1.2.3.65534", "rel/stable/1.2.3.0", "rel/stable/1.2.3.0")]
    [InlineData("rel/stable/1.2.3.1", "rel/stable/1.2.3.2", "rel/stable/1.2.3.2")]
    [InlineData("rel/stable/1.2.3.2", "rel/beta/1.2.4.0", "rel/beta/1.2.4.0")]
    public async Task ReleaseIdentityDeterminesCandidateOrder(string first, string second, string expected)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response(
            "[" + UpdateTestData.Json(first) + "," + UpdateTestData.Json(second) + "]")));
        using var client = new HttpClient(handler);

        var release = await new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None);

        Assert.Equal(expected, release!.TagName);
    }

    [Fact]
    public async Task MissingLatestAndEmptyListAreReportedAsNoRelease()
    {
        using var handler = new UpdateHttpMessageHandler((request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/latest", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : UpdateTestData.Response("[]")));
        using var client = new HttpClient(handler);
        var source = new GitHubReleaseSource(client);

        Assert.Null(await source.GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
        Assert.Null(await source.GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task LatestDoesNotAcceptDraftOrPrerelease(bool draft, bool prerelease)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response(
            UpdateTestData.Json(draft: draft, prerelease: prerelease))));
        using var client = new HttpClient(handler);

        Assert.Null(await new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
    }

    [Theory]
    [InlineData(403)]
    [InlineData(500)]
    public async Task HttpFailuresKeepStatusAndAreNotRetried(int status)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)));
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));

        Assert.Equal((HttpStatusCode)status, error.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task ExhaustedQuotaBlocksBothChannelsUntilReset()
    {
        var clock = new ManualPlaybackTimeProvider();
        var resetAt = clock.GetUtcNow().AddMinutes(20);
        using var handler = new UpdateHttpMessageHandler((_, _) =>
        {
            if (clock.GetUtcNow() >= resetAt)
            {
                return Task.FromResult(UpdateTestData.Response(UpdateTestData.Json("v0.8.0", prerelease: false)));
            }
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
            response.Headers.Add("X-RateLimit-Remaining", "0");
            response.Headers.Add("X-RateLimit-Reset", "1200");
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromMinutes(2));
            return Task.FromResult(response);
        });
        using var client = new HttpClient(handler);
        var source = new GitHubReleaseSource(client, timeProvider: clock);

        var initial = await Assert.ThrowsAsync<UpdateRateLimitException>(() =>
            source.GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None));
        clock.Advance(TimeSpan.FromMinutes(19));
        var retry = await Assert.ThrowsAsync<UpdateRateLimitException>(() =>
            source.GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, initial.StatusCode);
        Assert.Equal(resetAt, initial.RetryAt);
        Assert.Equal(resetAt, retry.RetryAt);
        Assert.Single(handler.Requests);

        clock.Advance(TimeSpan.FromMinutes(1));
        var release = await source.GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None);
        Assert.Equal("v0.8.0", release?.TagName);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, null, 60)]
    [InlineData(HttpStatusCode.TooManyRequests, 125, 125)]
    [InlineData(HttpStatusCode.Forbidden, null, 60)]
    public async Task SecondaryRateLimitUsesRetryAfterOrWaitsOneMinute(HttpStatusCode status, int? retrySeconds, int expectedSeconds)
    {
        var clock = new ManualPlaybackTimeProvider();
        using var handler = new UpdateHttpMessageHandler((_, _) =>
        {
            var response = new HttpResponseMessage(status);
            if (retrySeconds is { } seconds)
            {
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            }
            if (status == HttpStatusCode.Forbidden)
            {
                response.Content = new StringContent("""{"message":"You have exceeded a secondary rate limit."}""", Encoding.UTF8, "application/json");
            }
            return Task.FromResult(response);
        });
        using var client = new HttpClient(handler);
        var source = new GitHubReleaseSource(client, timeProvider: clock);

        var result = await Assert.ThrowsAsync<UpdateRateLimitException>(() =>
            source.GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));

        Assert.Equal(clock.GetUtcNow().AddSeconds(expectedSeconds), result.RetryAt);
        Assert.Equal(status, result.StatusCode);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task UnrecognizedPublishedTagsAreNotMistakenForUpToDate()
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(
            UpdateTestData.Response("[" + UpdateTestData.Json("nightly") + "]")));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None));
    }

    [Fact]
    public async Task MalformedJsonIsAnInvalidResponse()
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response("{broken")));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
    }

    [Theory]
    [InlineData("file:///tmp/release")]
    [InlineData("https://example.com/release")]
    public async Task SelectedReleaseMustPointToThisGithubRepository(string url)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(
            UpdateTestData.Response(UpdateTestData.Json(prerelease: false, url: url))));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, CancellationToken.None));
    }

    [Theory]
    [InlineData("https://example.com/releases?page=2")]
    [InlineData("https://api.github.com/repos/Yohuke-no-Symphony/Aegisub-NEXT/releases?per_page=100")]
    public async Task PaginationRejectsForeignEndpointsAndLoops(string next)
    {
        using var handler = new UpdateHttpMessageHandler((_, _) => Task.FromResult(UpdateTestData.Response("[]", next)));
        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.INCLUDE_PRERELEASE, CancellationToken.None));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task TimeoutDuringPaginationIsAFailureRatherThanUserCancellation()
    {
        using var handler = new UpdateHttpMessageHandler(async (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("page=2", StringComparison.Ordinal))
            {
                return UpdateTestData.Response("[]",
                    "https://api.github.com/repos/Yohuke-no-Symphony/Aegisub-NEXT/releases?per_page=100&page=2");
            }
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("The request must be cancelled.");
        });
        using var client = new HttpClient(handler);
        var source = new GitHubReleaseSource(client, TimeSpan.FromMilliseconds(200));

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
        var pending = new GitHubReleaseSource(client).GetLatestAsync(UpdateChannel.STABLE, cancellation.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
    }
}
