using AegiNext.Core.Projects;

namespace AegiNext.Rendering.Projects;

/// <summary>There is an error in rendering the image that contains resource identities. The resource can be isolated during preview, but the export must be reported as a failure.</summary>
public sealed class ProjectImageRenderException : IOException
{
    /// <summary>Retains specific details regarding decoding errors, file abnormalities, and failed resource identities.</summary>
    public ProjectImageRenderException(ProjectAsset asset, Exception innerException)
        : base($"Image asset {asset.Id} ({Path.GetFileName(asset.ExternalPath ?? asset.RelativePath)}) could not be rendered: {innerException.Message}", innerException)
    {
        AssetId = asset.Id;
    }

    public Guid AssetId { get; }
}
