namespace AegiNext.Desktop.Updates;

internal sealed record UpdateManifest(int SchemaVersion, DateTimeOffset GeneratedAt,
    UpdateManifestRelease? Stable, UpdateManifestRelease? Beta)
{
    internal UpdateRelease? SelectRelease(UpdateChannel channel)
    {
        if (SchemaVersion != 1)
        {
            throw new InvalidDataException("Unsupported update manifest version.");
        }

        var stable = Stable?.ToRelease(ReleaseChannel.STABLE);
        var beta = Beta?.ToRelease(ReleaseChannel.BETA);
        if (channel == UpdateChannel.INCLUDE_PRERELEASE && beta is not null && beta.Identity.CompareTo(stable?.Identity) > 0)
        {
            return beta;
        }
        return stable;
    }
}
