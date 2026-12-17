namespace AegiNext.Desktop.Updates;

internal static class UpdateEndpoints
{
    private const string MANIFEST_PATH = "/updates/desktop.json";

    internal static Uri ManifestUri { get; } = new("https://yohuke-no-symphony.github.io/Aegisub-NEXT-Homepage" + MANIFEST_PATH);
    internal static Uri ReleasesPageUri { get; } = new("https://github.com/Yohuke-no-Symphony/Aegisub-NEXT/releases");

    internal static Uri GetManifestRedirect(Uri? location)
    {
        if (location is not { IsAbsoluteUri: true } || location.Scheme is not ("http" or "https") ||
            location.HostNameType != UriHostNameType.Dns || location.IsLoopback || !location.IsDefaultPort ||
            location.UserInfo.Length != 0 || location.Query.Length != 0 || location.Fragment.Length != 0 ||
            location.AbsolutePath != MANIFEST_PATH || location.IdnHost.TrimEnd('.') == "api.github.com")
        {
            throw new InvalidDataException("Invalid update manifest redirect.");
        }

        return new UriBuilder(Uri.UriSchemeHttps, location.IdnHost, -1, MANIFEST_PATH).Uri;
    }

    internal static Uri GetReleasePage(string tag)
    {
        return new($"{ReleasesPageUri}/tag/{tag}");
    }
}
