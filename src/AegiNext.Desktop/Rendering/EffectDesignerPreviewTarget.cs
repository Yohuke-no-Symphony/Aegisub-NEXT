using System.Collections.Immutable;
using AegiNext.Application;
using AegiNext.Core.Projects;
using AegiNext.Core.Timing;
using AegiNext.Rendering.Projects;

namespace AegiNext.Desktop.Rendering;

internal sealed record EffectDesignerPreviewTarget(ProjectDocument Document, string Directory,
    ImmutableArray<Guid> LayerIds, AnimationTrackTarget? Context, MediaTime Origin, string? VideoPath)
{
    internal bool Matches(EffectDesignerPreviewTarget? other)
    {
        return other is not null && ReferenceEquals(Document, other.Document) && Directory == other.Directory &&
            LayerIds.AsSpan().SequenceEqual(other.LayerIds.AsSpan()) && Context == other.Context &&
            Origin == other.Origin && VideoPath == other.VideoPath;
    }

    internal EffectPresetPreviewScene CreateScene(EffectScriptPreviewInput input, CancellationToken cancellationToken)
    {
        var copy = ProjectEditingOperations.AddEffectInstances(Document, LayerIds, "Preview", input.Source,
            input.Parameters, Context, cancellationToken);
        return new(copy, new DirectoryProjectAssetResolver(Directory));
    }
}
