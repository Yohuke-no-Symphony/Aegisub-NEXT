namespace AegiNext.Desktop.Startup;

internal sealed record ProjectWindowLaunchResult(string Status, string? Path, Guid? ProjectId, string? Error);
