namespace AegiNext.Desktop.Updates;

internal sealed record UpdateManifestRelease(string Tag, string Name, DateTimeOffset PublishedAt, string Notes)
{
    internal UpdateRelease ToRelease(ReleaseChannel channel)
    {
        var prefix = channel == ReleaseChannel.STABLE ? "rel/stable/" : "rel/beta/";
        if (!ReleaseIdentity.TryParse(Tag, out var identity) || Tag != prefix + identity.Version)
        {
            throw new InvalidDataException("The update manifest contains an invalid release tag for its channel.");
        }

        return new(identity.Version, Tag, string.IsNullOrWhiteSpace(Name) ? Tag : Name, Notes,
            UpdateEndpoints.GetReleasePage(Tag), identity);
    }
}
