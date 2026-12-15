using AegiNext.Core.Projects;

namespace AegiNext.Rendering.Projects;

/// <summary>Provides readable resources for immutable projects; the returned stream is closed by the renderer.</summary>
public interface IProjectAssetResolver
{
    /// <summary>Open the specified resource, and do not use the working directory to determine the project position.</summary>
    Stream Open(ProjectAsset asset);
}
