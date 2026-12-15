using AegiNext.Core.Projects;

namespace AegiNext.Desktop.Editing;

/// <summary>The linear color that is submitted after being verified by explicit user operations.</summary>
public sealed class ColorDraftCommittedEventArgs(SceneColor value) : EventArgs
{
    public SceneColor Value { get; } = value;
}
