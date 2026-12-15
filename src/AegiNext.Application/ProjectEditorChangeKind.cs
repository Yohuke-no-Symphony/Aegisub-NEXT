using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Application;

/// <summary>Source of changes in the project editor notifications.</summary>
public enum ProjectEditorChangeKind
{
    DOCUMENT,
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The project change enum follows the established ALL_UPPER public contract.")]
    SAVE_POINT,
    RELOCATION
}
