using AegiNext.Core.Projects;
using AegiNext.Rendering.Projects;

namespace AegiNext.Rendering.Tests;

internal sealed class CancellingProjectAssetResolver(IProjectAssetResolver source, CancellationTokenSource cancellation) : IProjectAssetResolver
{
    internal int OpenCount { get; private set; }

    /// <summary>The synthesis is canceled due to an updated preview request, indicating that the resource reading process has been completed successfully.</summary>
    public Stream Open(ProjectAsset asset)
    {
        var stream = source.Open(asset);
        OpenCount++;
        if (OpenCount == 1)
        {
            cancellation.Cancel();
        }
        return stream;
    }
}
