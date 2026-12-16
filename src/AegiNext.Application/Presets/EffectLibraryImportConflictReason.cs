using System.Diagnostics.CodeAnalysis;

namespace AegiNext.Application.Presets;

/// <summary>The reasons for import conflicts, displayed in the local language of the host.</summary>
[SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores", Justification = "The project enumeration members use ALL_UPPER.")]
public enum EffectLibraryImportConflictReason
{
    NONE,
    DIFFERENT_CONTENT,
    MULTIPLE_TARGETS,
    MULTIPLE_INPUT_VERSIONS,
    BUILTIN_READ_ONLY,
    VOICE_MODEL_ID
}
