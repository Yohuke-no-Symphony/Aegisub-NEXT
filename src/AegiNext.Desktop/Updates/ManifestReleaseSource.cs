using System.Net;
using System.Text.Json;

namespace AegiNext.Desktop.Updates;

internal sealed class ManifestReleaseSource : IUpdateReleaseSource
{
    private const int MAX_MANIFEST_BYTES = 1024 * 1024;
    private static readonly JsonSerializerOptions jsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    private readonly HttpClient client;
    private readonly TimeSpan timeout;

    internal ManifestReleaseSource(HttpClient client, TimeSpan? timeout = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        this.client = client;
        this.timeout = timeout ?? TimeSpan.FromSeconds(15);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(this.timeout, TimeSpan.Zero);
    }

    /// <inheritdoc />
    public async Task<UpdateRelease?> GetLatestAsync(UpdateChannel channel, CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(channel))
        {
            throw new ArgumentOutOfRangeException(nameof(channel));
        }
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cancellation.CancelAfter(timeout);
        try
        {
            var manifest = await ReadManifestAsync(UpdateEndpoints.ManifestUri, cancellation.Token).ConfigureAwait(false);
            cancellation.Token.ThrowIfCancellationRequested();
            return manifest.SelectRelease(channel);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The update check timed out.", error);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid update manifest.", error);
        }
        catch (HttpRequestException error) when (error.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            throw new InvalidDataException("The update manifest is too large.", error);
        }
    }

    private async Task<UpdateManifest> ReadManifestAsync(Uri uri, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("AegiNext");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
        {
            if (uri != UpdateEndpoints.ManifestUri)
            {
                throw new InvalidDataException("Only GitHub Pages can redirect the update manifest.");
            }
            var target = UpdateEndpoints.GetManifestRedirect(response.Headers.Location);
            return await ReadManifestAsync(target, cancellationToken).ConfigureAwait(false);
        }

        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MAX_MANIFEST_BYTES, cancellationToken).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return await JsonSerializer.DeserializeAsync<UpdateManifest>(stream, jsonOptions, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Empty update manifest.");
    }
}
