namespace AegiNext.Rendering.Projects;

/// <summary>The version of the cache for transparent foreground and the target write status; the empty foreground is represented by a status, which does not depend on the target buffer content.</summary>
public readonly record struct CachedFramePixelUpdate(ulong Revision, bool Updated, bool Empty);
