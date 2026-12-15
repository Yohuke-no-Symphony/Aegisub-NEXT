namespace AegiNext.Application;

/// <summary>The cross-platform name of the new project and the local parent directory.</summary>
public sealed record ProjectCreationRequest(string Name, string ParentDirectory);
