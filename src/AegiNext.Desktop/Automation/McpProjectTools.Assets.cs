using System.Text.Json;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Desktop.Workspace;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Desktop.Automation;

internal sealed partial class McpProjectTools
{
    private const string PATHS = """{"type":"array","minItems":1,"maxItems":256,"items":{"type":"string","minLength":1}}""";

    private static McpProjectTool[] AssetTools() =>
    [
        Read("list_assets", "Read project resource records, image items and logical folders.", (session, _) =>
            Result(new { session.DocumentSnapshot.Assets, library = session.DocumentSnapshot.AssetLibrary })),
        Write("add_asset_folder", "Create a logical asset folder. Omit parentId for the root.", AddAssetFolder, false,
            Required("name", NONEMPTY_TEXT), Optional("parentId", NULLABLE_ID)),
        Write("update_asset_folder", "Rename or move an asset folder. Set parentId to null to move to the root.", UpdateAssetFolder, false,
            Required("folderId", ID), Optional("name", NONEMPTY_TEXT), Optional("parentId", NULLABLE_ID)),
        Write("delete_asset_folder", "Remove a logical folder and move its contents to the parent folder.", DeleteAssetFolder, true,
            Required("folderId", ID)),
        Write("update_asset_item", "Rename or move an image item. Set folderId to null to move to the root.", UpdateAssetItem, false,
            Required("itemId", ID), Optional("name", NONEMPTY_TEXT), Optional("folderId", NULLABLE_ID)),
        Write("delete_asset_items", "Remove unused image items and unused resource records from the project.", DeleteAssetItems, true,
            Required("itemIds", IDS)),
        WriteAsync("import_images", "Import local image files as project image items. Set copyToProject to request managed copies.", ImportImagesAsync, false,
            Required("paths", PATHS), Optional("folderId", ID), Optional("copyToProject", FLAG)),
        WriteAsync("place_image", "Create an image clip from a project image item at an exact project interval. A conflicting track gets a new adjacent track.", PlaceImageAsync, false,
            Required("itemId", ID), Required("start", TIME), Required("end", TIME), Optional("trackId", ID),
            Optional("center", ObjectSchema<ScenePoint>())),
        WriteAsync("import_font", "Import a font file into the project and apply its resource to a specified subtitle.", ImportFontAsync, false,
            Required("subtitleId", ID), Required("path", NONEMPTY_TEXT)),
        Write("add_shape", "Create a shape clip at an exact project interval. A conflicting track gets a new adjacent track.", AddShape, false,
            Required("shape", ObjectSchema<LayerShape>()), Required("start", TIME), Required("end", TIME), Optional("name", NONEMPTY_TEXT),
            Optional("trackId", ID), Optional("transform", ObjectSchema<LayerTransform>()), Optional("fill", ObjectSchema<SceneColor>())),
        Write("edit_graphic", "Update a shape, convert a shape to a path, set image crop or edit animated image playback.", EditGraphic, false,
            Required("clipId", ID), Optional("shape", ObjectSchema<LayerShape>()), Optional("convertToPath", FLAG),
            Optional("crop", ObjectSchema<NormalizedImageCrop>()), Optional("playback", ObjectSchema<ImagePlayback?>())),
        Write("edit_clip_appearance", "Edit clip base fields such as transform, opacity, blend, graphic paint or motion path. Use keyframe tools for animated overrides.", EditClipAppearance, false,
            Required("clipId", ID), Optional("name", NONEMPTY_TEXT), Optional("transform", ObjectSchema<LayerTransform>()),
            Optional("position", ObjectSchema<LayerPosition?>()), Optional("opacity", NUMBER), Optional("blur", NUMBER),
            Optional("blend", ObjectSchema<BlendMode>()), Optional("fill", ObjectSchema<SceneColor>()), Optional("stroke", ObjectSchema<SceneColor>()),
            Optional("strokeWidth", NUMBER), Optional("motionPath", ObjectSchema<MotionPath?>())),
        Write("set_clip_mask", "Set or replace a clip mask. Omit mask to remove it and its dependent node animation.", SetClipMask, true,
            Required("clipId", ID), Optional("mask", ObjectSchema<ClipMask>())),
        Write("edit_mask_topology", "Remove one mask node or contour using the existing topology and animation cleanup rules.", EditMaskTopology, true,
            Required("clipId", ID), Optional("nodeId", ID), Optional("contourId", ID)),
        Write("edit_subtitle_animation_range", "Add or update a subtitle animation range, move an existing range, or remove an existing range.", EditSubtitleAnimationRange, false,
            Required("subtitleId", ID), Required("operation", Choices("set", "move", "delete")),
            Optional("range", ObjectSchema<SubtitleAnimationRange>()), Optional("rangeId", ID), Optional("index", INDEX))
    ];

    private static McpToolResult AddAssetFolder(WorkbenchSession session, JsonElement arguments)
    {
        var folder = new ProjectAssetFolder(Guid.NewGuid(), String(arguments, "name").Trim(), OptionalGuid(arguments, "parentId"));
        session.Editor.Apply("Add asset folder", document => ProjectEditingOperations.AddAssetFolder(document, folder));
        return Result(new { folderId = folder.Id });
    }

    private static McpToolResult UpdateAssetFolder(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "folderId");
        var name = OptionalString(arguments, "name")?.Trim();
        var move = arguments.TryGetProperty("parentId", out _);
        var parent = OptionalGuid(arguments, "parentId");
        if (name is null && !move)
        {
            throw Invalid("Provide name or parentId.");
        }
        session.Editor.Apply("Update asset folder", document =>
        {
            var changed = name is null ? document : ProjectEditingOperations.RenameAssetFolder(document, id, name);
            return move ? ProjectEditingOperations.MoveAssetFolder(changed, id, parent) : changed;
        });
        return Result(new { folderId = id });
    }

    private static McpToolResult DeleteAssetFolder(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "folderId");
        session.Editor.Apply("Remove asset folder", document => ProjectEditingOperations.RemoveAssetFolder(document, id));
        return Result(new { folderId = id });
    }

    private static McpToolResult UpdateAssetItem(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "itemId");
        var name = OptionalString(arguments, "name")?.Trim();
        var move = arguments.TryGetProperty("folderId", out _);
        var folder = OptionalGuid(arguments, "folderId");
        if (name is null && !move)
        {
            throw Invalid("Provide name or folderId.");
        }
        session.Editor.Apply("Update asset item", document =>
        {
            var changed = name is null ? document : ProjectEditingOperations.RenameAssetLibraryItem(document, id, name);
            return move ? ProjectEditingOperations.MoveAssetLibraryItem(changed, id, folder) : changed;
        });
        return Result(new { itemId = id });
    }

    private static McpToolResult DeleteAssetItems(WorkbenchSession session, JsonElement arguments)
    {
        var ids = GuidArray(arguments, "itemIds");
        session.Editor.Apply("Remove unused assets", document => ProjectEditingOperations.RemoveUnusedAssetLibraryItems(document, ids));
        return Result(new { itemIds = ids });
    }

    private static async Task<McpToolResult> ImportImagesAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var paths = PathArray(arguments, "paths");
        var folderId = OptionalGuid(arguments, "folderId");
        var ids = await session.Assets.ImportAsync(paths, false, folderId, forceManaged: Boolean(arguments, "copyToProject"),
            cancellationToken: cancellationToken, automation: true);
        return Result(new { itemIds = ids });
    }

    private static async Task<McpToolResult> PlaceImageAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = GuidArgument(arguments, "itemId");
        if (!session.DocumentSnapshot.AssetLibrary.Items.Any(item => item.Id == id))
        {
            throw Missing("Image item", id);
        }
        var placement = new GraphicClipPlacement(Time(arguments, "start"), Time(arguments, "end"), OptionalGuid(arguments, "trackId"),
            arguments.TryGetProperty("center", out _) ? Object<ScenePoint>(arguments, "center") : null);
        var clipId = await session.Assets.PlaceAsync(id, capturedPlacement: placement, cancellationToken: cancellationToken, automation: true);
        return Result(new { itemId = id, clipId });
    }

    private static async Task<McpToolResult> ImportFontAsync(WorkbenchSession session, JsonElement arguments, CancellationToken cancellationToken)
    {
        var id = GuidArgument(arguments, "subtitleId");
        _ = FindSubtitle(session, id);
        var path = String(arguments, "path");
        if (!new[] { ".ttf", ".otf", ".ttc" }.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            throw Invalid("Choose a .ttf, .otf, or .ttc font file.");
        }
        await session.SubmitMcpProjectTaskAsync(new ImportSubtitleFontTask(session, path, id, session.DocumentSnapshot,
            session.TaskInputRevision, session.ProjectDirectory, automation: true), cancellationToken);
        return Result(new { subtitleId = id, fontAssetId = FindSubtitle(session, id).Style.FontAssetId });
    }

    private static McpToolResult AddShape(WorkbenchSession session, JsonElement arguments)
    {
        var shape = Object<LayerShape>(arguments, "shape");
        var layer = new ProjectLayer
        {
            Kind = LayerKind.SHAPE, Shape = shape, Name = OptionalString(arguments, "name")?.Trim() ?? "Shape",
            Start = Time(arguments, "start"), End = Time(arguments, "end"),
            Transform = arguments.TryGetProperty("transform", out _) ? Object<LayerTransform>(arguments, "transform") : new(),
            Fill = arguments.TryGetProperty("fill", out _) ? Object<SceneColor>(arguments, "fill") : SceneColor.White
        };
        var trackId = OptionalGuid(arguments, "trackId");
        var result = ProjectEditingOperations.CreateGraphicClip(session.DocumentSnapshot, layer, trackId);
        session.Editor.Apply("Create shape", _ => result.Document);
        return Result(new { clipId = result.ClipId, result.TrackId, result.CreatedTrackId });
    }

    private static McpToolResult EditGraphic(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "clipId");
        var shape = arguments.TryGetProperty("shape", out _) ? Object<LayerShape>(arguments, "shape") : null;
        var convert = Boolean(arguments, "convertToPath");
        var crop = arguments.TryGetProperty("crop", out _) ? Object<NormalizedImageCrop>(arguments, "crop") : (NormalizedImageCrop?)null;
        var hasPlayback = arguments.TryGetProperty("playback", out var playback);
        if (shape is null && !convert && crop is null && !hasPlayback)
        {
            throw Invalid("Provide shape, convertToPath, crop, or playback.");
        }
        session.Editor.Apply("Edit graphic", document =>
        {
            var changed = shape is null ? document : ProjectEditingOperations.UpdateShapeGeometry(document, id, shape);
            if (convert)
            {
                changed = ProjectEditingOperations.ConvertShapeToPath(changed, id);
            }
            if (crop is { } value)
            {
                changed = ProjectEditingOperations.SetImageCrop(changed, id, value);
            }
            return hasPlayback ? ProjectEditingOperations.SetImagePlayback(changed, id, playback.Deserialize<ImagePlayback>(ArgumentsJson)) : changed;
        });
        return Result(new { clipId = id });
    }

    private static McpToolResult EditClipAppearance(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "clipId");
        session.Editor.UpdateLayer(id, layer => layer with
        {
            Name = OptionalString(arguments, "name")?.Trim() ?? layer.Name,
            Transform = arguments.TryGetProperty("transform", out _) ? Object<LayerTransform>(arguments, "transform") : layer.Transform,
            Position = arguments.TryGetProperty("position", out var position) ? position.Deserialize<LayerPosition>(ArgumentsJson) : layer.Position,
            Opacity = arguments.TryGetProperty("opacity", out _) ? FiniteNumber(arguments, "opacity") : layer.Opacity,
            Blend = arguments.TryGetProperty("blend", out _) ? EnumArgument<BlendMode>(arguments, "blend") : layer.Blend,
            Fill = arguments.TryGetProperty("fill", out _) ? Object<SceneColor>(arguments, "fill") : layer.Fill,
            Stroke = arguments.TryGetProperty("stroke", out _) ? Object<SceneColor>(arguments, "stroke") : layer.Stroke,
            StrokeWidth = arguments.TryGetProperty("strokeWidth", out _) ? FiniteNumber(arguments, "strokeWidth") : layer.StrokeWidth,
            Blur = arguments.TryGetProperty("blur", out _) ? FiniteNumber(arguments, "blur") : layer.Blur,
            MotionPath = arguments.TryGetProperty("motionPath", out var path) ? path.Deserialize<MotionPath>(ArgumentsJson) : layer.MotionPath
        });
        return Result(new { clipId = id });
    }

    private static McpToolResult SetClipMask(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "clipId");
        if (arguments.TryGetProperty("mask", out _))
        {
            session.Editor.SetClipMask(id, Object<ClipMask>(arguments, "mask"));
        }
        else
        {
            session.Editor.ClearClipMask(id);
        }
        return Result(new { clipId = id });
    }

    private static McpToolResult EditMaskTopology(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "clipId");
        var nodeId = OptionalGuid(arguments, "nodeId");
        var contourId = OptionalGuid(arguments, "contourId");
        if (nodeId.HasValue == contourId.HasValue)
        {
            throw Invalid("Provide exactly one nodeId or contourId.");
        }
        if (nodeId is { } node)
        {
            session.Editor.RemoveClipMaskNode(id, node);
        }
        else
        {
            session.Editor.RemoveClipMaskContour(id, contourId!.Value);
        }
        return Result(new { clipId = id });
    }

    private static McpToolResult EditSubtitleAnimationRange(WorkbenchSession session, JsonElement arguments)
    {
        var id = GuidArgument(arguments, "subtitleId");
        switch (String(arguments, "operation"))
        {
            case "set":
                session.Editor.SetSubtitleAnimationRange(id, Object<SubtitleAnimationRange>(arguments, "range"),
                    arguments.TryGetProperty("index", out _) ? Integer(arguments, "index") : null);
                break;
            case "move":
                session.Editor.MoveSubtitleAnimationRange(id, GuidArgument(arguments, "rangeId"), Integer(arguments, "index"));
                break;
            case "delete":
                session.Editor.RemoveSubtitleAnimationRange(id, GuidArgument(arguments, "rangeId"));
                break;
            default:
                throw Invalid("Unknown subtitle animation range operation.");
        }
        return Result(new { subtitleId = id, ranges = FindSubtitle(session, id).AnimationRanges });
    }

    private static string[] PathArray(JsonElement arguments, string name) =>
        ArrayArgument(arguments, name).Select(value => value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw Invalid($"Argument '{name}' must contain nonempty paths.")).ToArray();
}
