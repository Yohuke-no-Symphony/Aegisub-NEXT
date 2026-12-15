using System.Collections.Immutable;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

public static partial class ProjectEditingOperations
{
    /// <summary>Modified the default copy strategy for subsequent image imports. Existing materials will not be migrated.</summary>
    public static ProjectDocument SetAssetAutoCopy(ProjectDocument document, bool enabled)
    {
        ProjectValidator.Validate(document);
        return document.AssetLibrary.AutoCopyToSources == enabled ? document :
            Verified(document with { AssetLibrary = document.AssetLibrary with { AutoCopyToSources = enabled } });
    }

    /// <summary>A new logical material folder has been created. No disk directories are accessed or created in this folder.</summary>
    public static ProjectDocument AddAssetFolder(ProjectDocument document, ProjectAssetFolder folder)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(folder);
        return Verified(document with { AssetLibrary = document.AssetLibrary with { Folders = document.AssetLibrary.Folders.Add(folder) } });
    }

    /// <summary>Rename the logical folder while keeping the content and disk resources in the same position.</summary>
    public static ProjectDocument RenameAssetFolder(ProjectDocument document, Guid folderId, string name)
    {
        return EditAssetFolder(document, folderId, folder => folder with { Name = name });
    }

    /// <summary>Move the logical folder and its entire subtree; illegal parent levels or circular references result in refusal.</summary>
    public static ProjectDocument MoveAssetFolder(ProjectDocument document, Guid folderId, Guid? parentId)
    {
        return EditAssetFolder(document, folderId, folder => folder with { ParentId = parentId });
    }

    /// <summary>Deleting a single logical folder will also remove all its child folders and related files, which will then be moved to their parent folder.</summary>
    public static ProjectDocument RemoveAssetFolder(ProjectDocument document, Guid folderId)
    {
        ProjectValidator.Validate(document);
        var folder = document.AssetLibrary.Folders.FirstOrDefault(value => value.Id == folderId)
            ?? throw new KeyNotFoundException("The material folder does not exist.");
        return Verified(document with
        {
            AssetLibrary = document.AssetLibrary with
            {
                Folders = document.AssetLibrary.Folders.Where(value => value.Id != folderId)
                    .Select(value => value.ParentId == folderId ? value with { ParentId = folder.ParentId } : value).ToImmutableArray(),
                Items = document.AssetLibrary.Items.Select(value => value.FolderId == folderId
                    ? value with { FolderId = folder.ParentId } : value).ToImmutableArray()
            }
        });
    }

    /// <summary>Materials that reference existing image resources can be registered. Different materials are allowed to share the same physical resource.</summary>
    public static ProjectDocument AddAssetLibraryItem(ProjectDocument document, ProjectAssetLibraryItem item)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(item);
        return Verified(document with { AssetLibrary = document.AssetLibrary with { Items = document.AssetLibrary.Items.Add(item) } });
    }

    /// <summary>Rename the material item without changing the original file name.</summary>
    public static ProjectDocument RenameAssetLibraryItem(ProjectDocument document, Guid itemId, string name)
    {
        return EditAssetLibraryItem(document, itemId, item => item with { Name = name });
    }

    /// <summary>Move the material items to the specified logical folder. An empty indicator indicates the root directory.</summary>
    public static ProjectDocument MoveAssetLibraryItem(ProjectDocument document, Guid itemId, Guid? folderId)
    {
        return EditAssetLibraryItem(document, itemId, item => item with { FolderId = folderId });
    }

    /// <summary>Removes assets unused by clips and resource records whose last reference was removed. Files remain available for undo and shared references.</summary>
    public static ProjectDocument RemoveUnusedAssetLibraryItems(ProjectDocument document, IReadOnlyCollection<Guid> itemIds)
    {
        ProjectValidator.Validate(document);
        ArgumentNullException.ThrowIfNull(itemIds);
        var ids = itemIds.ToHashSet();
        var selected = document.AssetLibrary.Items.Where(item => ids.Contains(item.Id)).ToArray();
        if (selected.Length != ids.Count)
        {
            throw new KeyNotFoundException("The material item does not exist.");
        }
        var usedAssets = document.Layers.Where(layer => layer.Image is not null).Select(layer => layer.Image!.AssetId).ToHashSet();
        if (selected.Any(item => usedAssets.Contains(item.AssetId)))
        {
            throw new InvalidOperationException("The materials still used for the clip cannot be removed.");
        }
        if (ids.Count == 0)
        {
            return document;
        }
        var remaining = document.AssetLibrary.Items.Where(item => !ids.Contains(item.Id)).ToImmutableArray();
        var removableAssets = selected.Select(item => item.AssetId).Except(remaining.Select(item => item.AssetId)).ToHashSet();
        return Verified(document with
        {
            Assets = document.Assets.Where(asset => !removableAssets.Contains(asset.Id)).ToImmutableArray(),
            AssetLibrary = document.AssetLibrary with { Items = remaining }
        });
    }

    private static ProjectDocument EditAssetFolder(ProjectDocument document, Guid id, Func<ProjectAssetFolder, ProjectAssetFolder> edit)
    {
        ProjectValidator.Validate(document);
        var folder = document.AssetLibrary.Folders.FirstOrDefault(value => value.Id == id)
            ?? throw new KeyNotFoundException("The material folder does not exist.");
        var changed = edit(folder);
        return changed == folder ? document : Verified(document with
        {
            AssetLibrary = document.AssetLibrary with { Folders = document.AssetLibrary.Folders.Replace(folder, changed) }
        });
    }

    private static ProjectDocument EditAssetLibraryItem(ProjectDocument document, Guid id, Func<ProjectAssetLibraryItem, ProjectAssetLibraryItem> edit)
    {
        ProjectValidator.Validate(document);
        var item = document.AssetLibrary.Items.FirstOrDefault(value => value.Id == id)
            ?? throw new KeyNotFoundException("The material item does not exist.");
        var changed = edit(item);
        return changed == item ? document : Verified(document with
        {
            AssetLibrary = document.AssetLibrary with { Items = document.AssetLibrary.Items.Replace(item, changed) }
        });
    }
}
