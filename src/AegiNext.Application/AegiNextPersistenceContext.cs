using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;
using AegiNext.Core.Presets;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Export.Presets;

namespace AegiNext.Application;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ProjectDocument))]
[JsonSerializable(typeof(ImmutableArray<AnimationTrack>))]  
[JsonSerializable(typeof(ImmutableArray<SubtitleKaraokeStyleSpan>))]
[JsonSerializable(typeof(SubtitleStylePresetCollection))]
[JsonSerializable(typeof(EffectScriptPresetDocument))]
[JsonSerializable(typeof(VideoExportPresetCollection))]
[JsonSerializable(typeof(System.Text.Json.Nodes.JsonObject))]
[JsonSerializable(typeof(EffectLibraryManifest))]
[JsonSerializable(typeof(EffectLibraryPackageManifest))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(MediaTime))]
[JsonSerializable(typeof(SubtitleStyle))]
[JsonSerializable(typeof(LayerTransform))]
[JsonSerializable(typeof(SceneColor))]
[JsonSerializable(typeof(ScenePoint))]
[JsonSerializable(typeof(LayerPosition))]
[JsonSerializable(typeof(MaskReferenceFrame))]
[JsonSerializable(typeof(ClipMask))]
[JsonSerializable(typeof(ProjectLayer))]
[JsonSerializable(typeof(BlendMode))]
[JsonSerializable(typeof(ProjectTrack))]
[JsonSerializable(typeof(KaraokeVisualStyleOverride))]
internal sealed partial class AegiNextPersistenceContext : JsonSerializerContext
{
    internal static void AddStrictEnumConverters(JsonSerializerOptions options)
    {
        options.Converters.Add(new JsonStringEnumConverter<AnimationColorSpace>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<AnimationProperty>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<AnimationTransformMode>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<AnimationValueKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<BlendMode>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<EffectScriptParameterKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ImageFit>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ImagePlaybackMode>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<KaraokeHighlightKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<KaraokeVisualState>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<KeyframeInterpolation>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<LayerKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ProjectAssetKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ProjectAssetStorage>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<ShapeKind>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<SubtitleAnimationPivot>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<SubtitleAnimationState>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<SubtitleTextAlignment>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<SubtitleWrapMode>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<TextAlignment>(allowIntegerValues: false));
        options.Converters.Add(new JsonStringEnumConverter<TimelineRowScope>(allowIntegerValues: false));
    }
}
