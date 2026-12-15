using AegiNext.Core.Projects;

namespace AegiNext.Application.Presets;

/// <summary>The project snapshot, styles, and their identities of the resolved font resources can be used for subtitle, track default styles, and highlight-related tasks.</summary>
public sealed record PreparedSubtitleStyle(ProjectDocument Project, SubtitleStyle Style, string StyleName = "Default",
    Guid? StylePresetId = null);
