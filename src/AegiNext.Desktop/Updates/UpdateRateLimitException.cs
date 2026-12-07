using System.Net;

namespace AegiNext.Desktop.Updates;

internal sealed class UpdateRateLimitException(DateTimeOffset retryAt, HttpStatusCode statusCode)
    : HttpRequestException("GitHub is limiting release API requests.", null, statusCode)
{
    internal DateTimeOffset RetryAt { get; } = retryAt;
}
