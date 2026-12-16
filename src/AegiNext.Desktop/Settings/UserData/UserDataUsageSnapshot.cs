using System.Collections.Immutable;

namespace AegiNext.Desktop.Settings.UserData;

internal sealed record UserDataUsageSnapshot(ImmutableDictionary<UserDataCategory, long> Bytes, bool IsIncomplete)
{
    internal static UserDataUsageSnapshot Empty { get; } = new(ImmutableDictionary<UserDataCategory, long>.Empty, false);
    internal long TotalBytes { get; } = Bytes.Values.Sum();
    internal long CacheBytes => Bytes.GetValueOrDefault(UserDataCategory.CACHE);
}
