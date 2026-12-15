using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Versioning JSON project storage; temporary files in the same directory are saved before atomic replacement of the target.</summary>
public static class ProjectStore
{
    private static readonly JsonSerializerOptions options = CreateOptions();
    private static readonly JsonTypeInfo<ProjectDocument> typeInfo = (JsonTypeInfo<ProjectDocument>)options.GetTypeInfo(typeof(ProjectDocument));
    private static readonly JsonDocumentOptions documentOptions = new()
    {
        MaxDepth = 128,
        AllowDuplicateProperties = false
    };

    /// <summary>Rejecting projects that load from files; duplicate keys, unknown fields, missing required fields, and invalid versions.</summary>
    public static async Task<ProjectDocument> LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true);
        try
        {
            using var parsed = await JsonDocument.ParseAsync(stream, documentOptions, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var document = DeserializeCore(parsed.RootElement);
            cancellationToken.ThrowIfCancellationRequested();
            return document;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The project JSON format is invalid.", error);
        }
    }

    /// <summary>First, verify the snapshot and write it completely to the temporary file. If the commit is canceled or fails, the existing project will not be modified.</summary>
    public static Task SaveAsync(ProjectDocument document, string path, CancellationToken cancellationToken = default)
    {
        return WriteAsync(document, path, true, null, cancellationToken);
    }

    /// <summary>After writing the complete temporary file, it enters the commit phase of the caller before atomic replacement.</summary>
    public static Task SaveAsync(ProjectDocument document, string path, Action beforeCommit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeCommit);
        return WriteAsync(document, path, true, beforeCommit, cancellationToken);
    }

    /// <summary>The atomic commit of the new project file; existing files or directories will never be overwritten.</summary>
    public static Task CreateAsync(ProjectDocument document, string path, CancellationToken cancellationToken = default)
    {
        return WriteAsync(document, path, false, null, cancellationToken);
    }

    /// <summary>Enter the commit stage of the caller before committing the new file, ensuring that the semantics are not overwritten.</summary>
    public static Task CreateAsync(ProjectDocument document, string path, Action beforeCommit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeCommit);
        return WriteAsync(document, path, false, beforeCommit, cancellationToken);
    }

    private static async Task WriteAsync(ProjectDocument document, string path, bool overwrite, Action? beforeCommit,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        cancellationToken.ThrowIfCancellationRequested();
        document = RotationVectorProjectMigration.Normalize(document);
        ProjectValidator.Validate(document);
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, document, typeInfo, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            File.Move(temporary, fullPath, overwrite);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Output a UTF-8 to JSON bytes of readable data. The time is represented in a rational format.</summary>
    public static byte[] Serialize(ProjectDocument document)
    {
        document = RotationVectorProjectMigration.Normalize(document);
        ProjectValidator.Validate(document);
        return JsonSerializer.SerializeToUtf8Bytes(document, typeInfo);
    }

    /// <summary>The verification process can complete the serialization based on the storage configuration, without retaining the entire JSON byte array.</summary>
    public static void ValidateSerialization(ProjectDocument document)
    {
        document = RotationVectorProjectMigration.Normalize(document);
        ProjectValidator.Validate(document);
        JsonSerializer.Serialize(Stream.Null, document, typeInfo);
    }

    /// <summary>Calculate the SHA-256 lowercase fingerprint of the storage JSON. Do not retain the entire JSON bytes.</summary>
    public static string ComputeFingerprint(ProjectDocument document)
    {
        document = RotationVectorProjectMigration.Normalize(document);
        ProjectValidator.Validate(document);
        using var hash = SHA256.Create();
        using var stream = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write);
        JsonSerializer.Serialize(stream, document, typeInfo);
        stream.FlushFinalBlock();
        return Convert.ToHexStringLower(hash.Hash!);
    }

    /// <summary>Analyze UTF-8 JSON, and report unified project format errors.</summary>
    public static ProjectDocument Deserialize(ReadOnlySpan<byte> json)
    {
        try
        {
            using var parsed = JsonDocument.Parse(json.ToArray(), documentOptions);
            return DeserializeCore(parsed.RootElement);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The project JSON format is invalid.", error);
        }
    }

    /// <summary>Parse the external JSON elements; reject duplicate fields at all levels before migration and maintain strict project validation.</summary>
    public static ProjectDocument Deserialize(JsonElement json)
    {
        try
        {
            RejectDuplicateKeys(json);
            return DeserializeCore(json);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or OverflowException)
        {
            throw new InvalidDataException("The project JSON format is invalid.", error);
        }
    }

    private static ProjectDocument DeserializeCore(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("version", out var version) ||
            version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var number) || number is < 3 or > ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException($"Only project versions 3 through {ProjectDocument.CURRENT_VERSION} are supported; open older projects with the corresponding application version.");
        }

        if (number >= 5)
        {
            ClipMaskJsonMigration.RejectCurrentLegacyFields(root);
        }

        if (number >= 20)
        {
            var current = ReadCurrent(root);
            ProjectValidator.Validate(current);
            return current;
        }

        var content = JsonNode.Parse(root.GetRawText(), documentOptions: documentOptions)!.AsObject();
        EffectInstanceJsonMigration.Upgrade(content);
        if (number < 17)
        {
            RotationVectorJsonMigration.RejectUndeclaredFields(content);
        }
        if (number < 16)
        {
            SpatialTransformJsonMigration.RejectUndeclaredFields(content);
        }
        GraphicAssetJsonMigration.Upgrade(content);
        if (number < 13)
        {
            SubtitleAnimationJsonMigration.RejectScopedTransformFields(content);
        }
        if (number < 12)
        {
            SubtitleAnimationJsonMigration.RejectUndeclaredFields(content);
        }
        SubtitleAppearanceJsonMigration.UpgradeProject(content, number);
        SubtitleMarginsJsonMigration.UpgradeProject(content, number);
        SubtitleScalingJsonMigration.UpgradeProject(content, number);
        if (number is 3 or 4)
        {
            SubtitleContentJsonMigration.UpgradeProject(content, number);
            ClipMaskJsonMigration.UpgradeLegacy(content);
            using var normalized = JsonDocument.Parse(content.ToJsonString(options), documentOptions);
            content = VectorAnimationJsonMigration.Upgrade(normalized.RootElement, options);
        }

        ClipMaskPlacementJsonMigration.Upgrade(content, options);
        PlaybackOriginJsonMigration.Upgrade(content, number);
        if (number < 9)
        {
            FlatClipJsonMigration.Upgrade(content, options);
        }
        if (number < 11)
        {
            SubtitleKaraokeStyleJsonMigration.Upgrade(content, options);
        }
        content["version"] = ProjectDocument.CURRENT_VERSION;
        using var upgraded = JsonDocument.Parse(content.ToJsonString(options), documentOptions);
        var document = ReadCurrent(upgraded.RootElement);
        if (number < 11)
        {
            return LegacySubtitleKaraokeMigration.Upgrade(document);
        }
        ProjectValidator.Validate(document);
        return document;
    }

    private static ProjectDocument ReadCurrent(JsonElement root)
    {
        var project = root.Deserialize(typeInfo) ??
            throw new JsonException("The project cannot be null.");
        return RotationVectorProjectMigration.Normalize(ProjectStorageDefaults.Restore(project, root));
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var resolver = AegiNextPersistenceContext.Default.WithAddedModifier(info =>
        {
            if (info.Type.Namespace == typeof(ProjectDocument).Namespace && info.Kind == JsonTypeInfoKind.Object)
            {
                foreach (var property in info.Properties)
                {
                    if ((info.Type == typeof(LayerTransform) || info.Type == typeof(SubtitleAnimationRange)) &&
                        property.Name == "perspectiveDistance")
                    {
                        property.ShouldSerialize = (_, value) => value is not double distance || distance != SceneProjection.DEFAULT_DISTANCE;
                    }
                    property.IsRequired = (property.Get is not null || property.Set is not null) &&
                        !((info.Type == typeof(LayerTransform) || info.Type == typeof(SubtitleAnimationRange)) &&
                          property.Name is "rotationX" or "rotationY" or "perspectiveDistance" or "projectionTranslation") &&
                        !(info.Type == typeof(ProjectDocument) && property.Name == "timelineViewState") &&
                        !(info.Type == typeof(ProjectDocument) && property.Name is "colorTags" or "speakers") &&
                        !(info.Type == typeof(LayerShape) && property.Name == "cornerRadii") &&
                        !(info.Type == typeof(ProjectLayer) && property.Name == "position") &&
                        !(info.Type == typeof(ProjectLayer) && property.Name == "effectRowOrder") &&
                        !(info.Type == typeof(TimelineEffectRowIdentity) && property.Name is "target" or "instanceId") &&
                        !(info.Type == typeof(TimelineEffectClipId) && property.Name == "instanceId") &&
                        !(info.Type == typeof(TimelineViewState) && property.Name is "collapsedTrackIds" or "collapsedAnimationRows" or "expandedAnimationClips") &&
                        !(info.Type == typeof(SubtitleStyle) && property.Name is "fontVariant" or "textAlign") &&
                        !(info.Type == typeof(SubtitleFontVariant) && property.Name == "postScriptName") &&
                        !(info.Type == typeof(SubtitleInlineStyleOverride) && property.Name is "fontVariant" or "clearFontVariant") &&
                        !(info.Type == typeof(Keyframe) && property.Name is "componentCurves" or "exponent" or "reverse") &&
                        !(info.Type == typeof(AnimationCurve) && property.Name is "exponent" or "reverse") &&
                        !(info.Type == typeof(AnimationTrack) && property.Name is "initialValue" or "transforms" or "colorSpace") &&
                        !(info.Type == typeof(AnimationTrackTarget) && property.Name is "textRangeId" or "state") &&
                        !(info.Type == typeof(TimelineAnimationRowId) && property.Name is "textRangeId" or "state") &&
                        !(info.Type == typeof(AnimationTransformOperation) && property.Name is "componentMask" or "mode" or "curve") &&
                        !(info.Type == typeof(SubtitleAnimationRange) && property.Name is "rotation" or "pivot" or "offset" or "generatedOrigin") &&
                        !(info.Type == typeof(SubtitleLine) && property.Name is "karaokeStyle" or "karaokeStyleSpans" or "inactiveKaraoke" or "styleName" or "stylePresetId" or "colorTagId" or "speakerId" or "animationRanges") &&
                        !(info.Type == typeof(SubtitleKaraokeStyleSpan) && property.Name is "activeStyle" or "inactiveStyle") &&
                        !(info.Type == typeof(ProjectTrack) && property.Name is "defaultStyle" or "stylePresetId" or "stylePresetName" or "autoApplyStyle" or "isHidden" or "speakerId");
                    if (info.Type == typeof(SubtitleLine) && property.Name == "inactiveKaraoke")
                    {
                        property.ShouldSerialize = static (instance, _) => !((SubtitleLine)instance).InactiveKaraoke.IsEmpty;
                    }
                    if (info.Type == typeof(SubtitleLine) && property.Name == "speakerId")
                    {
                        property.ShouldSerialize = static (instance, _) => ((SubtitleLine)instance).SpeakerId.HasValue;
                    }
                    if (info.Type == typeof(ProjectDocument) && property.Name == "speakers")
                    {
                        property.ShouldSerialize = static (instance, _) => !((ProjectDocument)instance).Speakers.IsEmpty;
                    }
                    if (info.Type == typeof(ProjectTrack) && property.Name == "speakerId")
                    {
                        property.ShouldSerialize = static (instance, _) => ((ProjectTrack)instance).SpeakerId.HasValue;
                    }
                    if (info.Type == typeof(TimelineViewState) && property.Name == "collapsedAnimationRows")
                    {
                        property.ShouldSerialize = static (_, _) => false;
                    }
                    if (info.Type == typeof(ProjectLayer) && property.Name == "effectRowOrder")
                    {
                        property.ShouldSerialize = static (instance, _) => !((ProjectLayer)instance).EffectRowOrder.IsEmpty;
                    }
                    if (info.Type == typeof(SubtitleLine) && property.Name == "animationRanges")
                    {
                        property.ShouldSerialize = static (instance, _) => !((SubtitleLine)instance).AnimationRanges.IsEmpty;
                    }
                    if (info.Type == typeof(SubtitleLine) && property.Name == "karaokeStyleSpans")
                    {
                        property.ShouldSerialize = static (instance, _) => !((SubtitleLine)instance).KaraokeStyleSpans.IsEmpty;
                    }
                    if (info.Type == typeof(ProjectDocument) && property.Name == "colorTags")
                    {
                        property.ShouldSerialize = static (instance, _) => !((ProjectDocument)instance).ColorTags.IsEmpty;
                    }
                    if (info.Type == typeof(SubtitleLine) && property.Name == "colorTagId")
                    {
                        property.ShouldSerialize = static (instance, _) => ((SubtitleLine)instance).ColorTagId.HasValue;
                    }
                }
            }
        });
        var result = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            MaxDepth = 128,
            AllowDuplicateProperties = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            TypeInfoResolver = resolver
        };
        result.Converters.Add(new MediaTimeJsonConverter());
        AegiNextPersistenceContext.AddStrictEnumConverters(result);
        return result;
    }

    private static void RejectDuplicateKeys(JsonElement element, int depth = 0)
    {
        if (element.ValueKind is JsonValueKind.Object or JsonValueKind.Array && depth >= options.MaxDepth)
        {
            throw new JsonException("The project JSON nesting is too deep.");
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name))
                {
                    throw new JsonException($"Duplicate field: {property.Name}");
                }

                RejectDuplicateKeys(property.Value, depth + 1);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                RejectDuplicateKeys(item, depth + 1);
            }
        }
    }
}
