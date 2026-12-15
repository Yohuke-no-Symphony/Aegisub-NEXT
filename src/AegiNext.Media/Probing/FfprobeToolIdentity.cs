using System.Collections.Immutable;

namespace AegiNext.Media.Probing;

/// <summary>
/// Record the actual running tool files and key dynamic libraries. The file hash does not replace the validation of the release package signature.
/// </summary>
public sealed record FfprobeToolIdentity(string ExecutablePath, string Sha256, string Version,
    ImmutableDictionary<string, string> LibraryVersions);
