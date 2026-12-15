namespace AegiNext.Application;

/// <summary>One request is sent to prepare the image resources. This request specifies the current identity used for collection, updating, or repositioning purposes.</summary>
public sealed record ProjectImageImport(string SourcePath, bool CopyToProject, Guid? AssetId = null,
    string? ExpectedSha256 = null, string? FileName = null);
