using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Desktop.Settings.Projects;

/// <summary>Input fields that can be independently confirmed or restored during project setup.</summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "Field identifiers follow the ALL_UPPER enum member convention.")]
public enum ProjectSettingsField
{
    WORKSPACE_ROOT,
    AUTO_SAVE_INTERVAL,
    BACKUP_INTERVAL,
    MAXIMUM_BACKUP_COUNT
}
