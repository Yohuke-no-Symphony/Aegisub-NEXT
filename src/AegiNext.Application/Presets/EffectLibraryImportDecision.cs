namespace AegiNext.Application.Presets;

/// <summary>Users can choose to store, replace, or skip the items in the preview rows.</summary>
public enum EffectLibraryImportDecision
{
    IMPORT,
    REPLACE,
    SKIP,
    MERGE_PROFILE,
    AS_NEW_VERSION
}
