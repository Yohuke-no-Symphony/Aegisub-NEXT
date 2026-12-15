using System.Diagnostics.CodeAnalysis;
using AegiNext.Core.Projects;

namespace AegiNext.Application;

/// <summary>Validate the project position, and commit the complete project in the same directory without overwriting it.</summary>
public static class ProjectCreationService
{
    private const int MAXIMUM_NAME_LENGTH = 128;
    private const string INVALID_NAME_CHARACTERS = "<>:\"/\\|?*";

    /// <summary>Create an initial project snapshot that includes the default track and a line of blank subtitle.</summary>
    public static ProjectDocument CreateDocument(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var document = new ProjectDocument { Name = name };
        return ProjectEditingOperations.CreateSubtitleClips(document, [new()], document.Tracks[0].Id);
    }

    /// <summary>Verification shows that the name, absolute parent directory, and target are conflicting. No changes will be made to the file system.</summary>
    public static void Validate(ProjectCreationRequest request)
    {
        var path = GetProjectPath(request);
        var directory = Path.GetDirectoryName(path)!;
        if (Directory.Exists(directory) || File.Exists(directory))
        {
            throw new IOException("The directory with the same name already exists. Please use a different name or location.");
        }
    }

    /// <summary>Validate the input format and return the absolute path of the standard project main file. The parameter name is used to identify the error fields in the request.</summary>
    [SuppressMessage("Usage", "CA2208:Instantiate argument exceptions correctly", Justification = "The dialog uses the argument name to focus the field with the error. The public contract uses Name and ParentDirectory.")]
    public static string GetProjectPath(ProjectCreationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var name = request.Name;
        if (string.IsNullOrWhiteSpace(name) || name.Length > MAXIMUM_NAME_LENGTH || name != name.Trim() ||
            name is "." or ".." || name.EndsWith('.') || name.Any(char.IsControl) ||
            name.Any(INVALID_NAME_CHARACTERS.Contains) || IsReservedName(name))
        {
            throw new ArgumentException("The project name is not a valid cross-platform directory name.", nameof(request.Name));
        }

        try
        {
            ProjectValidator.ValidateText(name);
        }
        catch (InvalidDataException error)
        {
            throw new ArgumentException("The project name contains invalid characters.", nameof(request.Name), error);
        }

        var parent = request.ParentDirectory;
        if (string.IsNullOrWhiteSpace(parent) || !Path.IsPathFullyQualified(parent) || parent.Any(char.IsControl))
        {
            throw new ArgumentException("The project's position must be the absolute directory of this machine.", nameof(request.ParentDirectory));
        }

        try
        {
            return Path.Combine(Path.GetFullPath(parent), name, name + ".aeginext");
        }
        catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new ArgumentException("The project position is not a valid local directory.", nameof(request.ParentDirectory), error);
        }
    }

    /// <summary>Create the main project and backup directories; cancel or resolve conflicts without overwriting existing directories, and clean up temporary files.</summary>
    public static Task<CreatedProject> CreateAsync(ProjectCreationRequest request,
        CancellationToken cancellationToken = default) => CreateCoreAsync(request, null, cancellationToken);

    /// <summary>Enter the caller's commit stage immediately before the new directory is published.</summary>
    public static Task<CreatedProject> CreateAsync(ProjectCreationRequest request, Action beforeCommit,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(beforeCommit);
        return CreateCoreAsync(request, beforeCommit, cancellationToken);
    }

    private static async Task<CreatedProject> CreateCoreAsync(ProjectCreationRequest request, Action? beforeCommit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Validate(request);
        var path = GetProjectPath(request);
        var directory = Path.GetDirectoryName(path)!;
        var parent = Path.GetDirectoryName(directory)!;
        Directory.CreateDirectory(parent);
        var temporary = Path.Combine(parent, $".aeginext-create-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(temporary);
            Directory.CreateDirectory(Path.Combine(temporary, "backup"));
            var document = CreateDocument(request.Name);
            await ProjectStore.CreateAsync(document, Path.Combine(temporary, request.Name + ".aeginext"),
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            beforeCommit?.Invoke();
            Directory.Move(temporary, directory);
            return new(path, document);
        }
        finally
        {
            if (Directory.Exists(temporary))
            {
                Directory.Delete(temporary, true);
            }
        }
    }

    private static bool IsReservedName(string name)
    {
        var stem = name.Split('.')[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
            stem.Equals("NUL", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return stem.Length == 4 && stem[3] is >= '1' and <= '9' &&
            (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
             stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase));
    }
}
