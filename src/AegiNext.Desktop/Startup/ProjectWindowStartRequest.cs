using AegiNext.Application;

namespace AegiNext.Desktop.Startup;

internal sealed record ProjectWindowStartRequest(string? Path, ProjectCreationRequest? Creation, string? ResponsePipe,
    bool? OpenWithoutMedia)
{
    internal static ProjectWindowStartRequest? Parse(string[] args) => args switch
    {
        ["--open-project", var path] => new(path, null, null, null),
        ["--open-project", var path, "--project-launch-response", var pipe, "--open-without-media", var value] =>
            new(path, null, pipe, bool.Parse(value)),
        ["--create-project-window", var name, var parent, "--project-launch-response", var pipe] =>
            new(null, new ProjectCreationRequest(name, parent), pipe, null),
        [var path] when System.IO.Path.IsPathFullyQualified(path) &&
                        System.IO.Path.GetExtension(path).Equals(".aeginext", StringComparison.OrdinalIgnoreCase) =>
            new(path, null, null, null),
        _ => null
    };
}
