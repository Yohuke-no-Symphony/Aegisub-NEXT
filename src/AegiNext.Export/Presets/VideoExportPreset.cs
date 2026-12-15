namespace AegiNext.Export.Presets;

/// <summary>A named portable rendering video export configuration that does not hold any project, output, or machine tool paths.</summary>
public sealed record VideoExportPreset(Guid Id, string Name, VideoExportSettings Settings);
