using System.Collections.Frozen;
using System.Collections.Immutable;
using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>A immutable render snapshot that is verified only once; repeated frame evaluations reuse the subtitle index without re-verification of the entire text.</summary>
public sealed class PreparedProjectScene
{
    /// <summary>Verify the project and prepare the read-only index; create a new instance after changes to the project snapshot.</summary>
    public PreparedProjectScene(ProjectDocument document, EffectCompilationCache? effectCache = null)
    {
        ProjectValidator.Validate(document);
        Document = document;
        Subtitles = document.Subtitles.ToFrozenDictionary(line => line.Id);
        Clips = new(document);
        var hiddenTracks = document.Tracks.Where(track => track.IsHidden).Select(track => track.Id).ToHashSet();
        VisibleLayersInDrawingOrder = hiddenTracks.Count == 0 ? Clips.LayersInDrawingOrder :
            Clips.LayersInDrawingOrder.Where(layer => !hiddenTracks.Contains(layer.TrackId)).ToImmutableArray();
        Layers = document.Layers.ToFrozenDictionary(layer => layer.Id);
        effectCache ??= new();
        Effects = document.Layers.Where(layer => !layer.Tracks.IsEmpty || !layer.Effects.IsEmpty).ToFrozenDictionary(layer => layer.Id,
            layer => PreparedEffectLayer.Create(layer, layer.SubtitleId is { } id ? Subtitles[id] : null, effectCache));
    }

    public ProjectDocument Document { get; }
    public ProjectClipIndex Clips { get; }
    internal ImmutableArray<ProjectLayer> VisibleLayersInDrawingOrder { get; }

    /// <summary>Read the read-only effect plan for a specified clip, which can be used to construct temporary export projections in external subtitle formats.</summary>
    public ImmutableArray<CompiledEffectScript> GetEffectPlans(Guid layerId)
    {
        return Effects.TryGetValue(layerId, out var layer)
            ? layer.Instances.Select(instance => instance.Plan).ToImmutableArray() : [];
    }
    internal FrozenDictionary<Guid, SubtitleLine> Subtitles { get; }
    internal FrozenDictionary<Guid, PreparedEffectLayer> Effects { get; }
    internal FrozenDictionary<Guid, ProjectLayer> Layers { get; }
}
