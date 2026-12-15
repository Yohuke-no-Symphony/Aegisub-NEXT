namespace AegiNext.Core.Projects;

/// <summary>Image files are hosted by the project, or links to the original files are maintained. The logical material directories and storage locations are independent of each other.</summary>
public enum ProjectAssetStorage
{
    MANAGED,
    LINKED
}
