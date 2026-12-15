namespace AegiNext.Desktop.Settings.Assets;

/// <summary>The personal preferences for the material browser are not saved as items or history records.</summary>
public sealed record AssetBrowserPreferences
{
    internal const double MINIMUM_THUMBNAIL_SIZE = 48;
    internal const double MAXIMUM_THUMBNAIL_SIZE = 192;
    internal const double MINIMUM_FOLDER_WIDTH = 80;
    internal const double MAXIMUM_FOLDER_WIDTH = 640;
    public AssetBrowserViewMode ViewMode { get; init; }
    public double ThumbnailSize { get; init; } = 64;
    public double FolderPaneWidth { get; init; } = 140;

    /// <summary>It checks the display mode, thumbnail size, and width of the folder column.</summary>
    public void Validate()
    {
        if (!Enum.IsDefined(ViewMode) || !double.IsFinite(ThumbnailSize) ||
            ThumbnailSize is < MINIMUM_THUMBNAIL_SIZE or > MAXIMUM_THUMBNAIL_SIZE ||
            !double.IsFinite(FolderPaneWidth) || FolderPaneWidth is < MINIMUM_FOLDER_WIDTH or > MAXIMUM_FOLDER_WIDTH)
        {
            throw new InvalidDataException("Asset browser display preferences are invalid.");
        }
    }
}
