using System.Net;
using System.Text;
using System.Text.Json;
using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Tests.Updates;

internal static class UpdateTestData
{
    internal static UpdateRelease Release(string version = "0.8.0.0")
    {
        return new(new(version), "rel/beta/" + version, version + " Beta", "## Changes\n- Fixed playback",
            new("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases/tag/rel/beta/" + version));
    }

    internal static string Manifest(string? stable = null, string? beta = null)
    {
        return JsonSerializer.Serialize(new
        {
            schemaVersion = 1,
            generatedAt = "2026-12-17T04:30:00.000Z",
            stable = ManifestEntry(stable),
            beta = ManifestEntry(beta)
        });
    }

    internal static HttpResponseMessage Response(string json)
    {
        return new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }

    internal static HttpResponseMessage Redirect(string target)
    {
        var response = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
        response.Headers.Location = new(target, UriKind.RelativeOrAbsolute);
        return response;
    }

    private static object? ManifestEntry(string? tag)
    {
        return tag is null ? null : new
        {
            tag,
            name = "Release name",
            publishedAt = "2026-12-16T04:30:00.000Z",
            notes = "## Changes\n- Fixed playback"
        };
    }
}
