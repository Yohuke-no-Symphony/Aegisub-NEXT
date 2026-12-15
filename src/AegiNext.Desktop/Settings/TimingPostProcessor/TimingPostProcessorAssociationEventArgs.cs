using System.Collections.Immutable;
using AegiNext.Core.Timing;

namespace AegiNext.Desktop.Settings.TimingPostProcessor;

/// <summary>Request parameters should be saved using a stable format. Empty parameters indicate that no associations are required.</summary>
public sealed class TimingPostProcessorAssociationEventArgs(TimingPostProcessorOptions? options,
    ImmutableHashSet<Guid> styleIds) : EventArgs
{
    public TimingPostProcessorOptions? Options { get; } = options;
    public ImmutableHashSet<Guid> StyleIds { get; } = styleIds;
}
