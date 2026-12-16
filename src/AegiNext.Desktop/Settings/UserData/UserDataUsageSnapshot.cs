using System.Collections.Immutable;

namespace AegiNext.Desktop.Settings.UserData;

internal sealed record UserDataUsageSnapshot(ImmutableDictionary<UserDataCategory, long> Bytes, bool IsIncomplete,
    (long Bytes, int Count) FontPreviews = default, (long Bytes, int Count) SpeakerEmbeddings = default)
{
    internal static UserDataUsageSnapshot Empty { get; } = new(ImmutableDictionary<UserDataCategory, long>.Empty, false);
    internal long TotalBytes { get; } = Bytes.Values.Sum();
    internal long CacheBytes => Bytes.GetValueOrDefault(UserDataCategory.CACHE);

    internal (long Bytes, int Count) Cache(UserDataCacheKind kind) => kind switch
    {
        UserDataCacheKind.ALL => (CacheBytes, FontPreviews.Count + SpeakerEmbeddings.Count),
        UserDataCacheKind.FONT_PREVIEWS => FontPreviews,
        UserDataCacheKind.SPEAKER_EMBEDDINGS => SpeakerEmbeddings,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
