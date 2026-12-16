using System.Text.Json;
using AegiNext.Desktop.Settings.Projects;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Settings;

/// <summary>The atomic storage application retains its preferences and does not share the directory with project assets.</summary>
public sealed class WorkbenchPreferencesStore : IDisposable
{
    internal const int MAXIMUM_FILE_BYTES = 64 * 1024;
    private readonly string path;
    private readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Created storage space; it is now possible to inject resources into the dedicated directory.</summary>
    public WorkbenchPreferencesStore(string? directory = null)
    {
        var baseDirectory = directory ??
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                                "AegiNext");
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            throw new InvalidOperationException("The application data directory is unavailable.");
        }

        DirectoryPath = Path.GetFullPath(baseDirectory);
        path = Path.Combine(DirectoryPath, "preferences.json");
    }

    public Exception? LoadError { get; private set; }
    public string DirectoryPath { get; }
    internal bool MigratedColors { get; private set; }

    /// <inheritdoc />
    public void Dispose()
    {
        gate.Dispose();
    }

    /// <summary>Reading settings; defaults are used if there are no values available. Damaged or unreadable files are reserved for diagnostic purposes and displayed on the interface.</summary>
    public WorkbenchPreferences Load() => Load(systemIsLight: false);

    internal WorkbenchPreferences Load(bool systemIsLight)
    {
        LoadError = null;
        MigratedColors = false;
        try
        {
            if (!File.Exists(path))
            {
                return new();
            }

            if (new FileInfo(path).Length > MAXIMUM_FILE_BYTES)
            {
                throw new InvalidDataException("The preference files are too large.");
            }

            var bytes = File.ReadAllBytes(path);
            var value = JsonSerializer.Deserialize<WorkbenchPreferences>(bytes)
                        ?? throw new InvalidDataException("The preference file is empty.");
            value = WorkbenchPreferencesMigration.Upgrade(value, bytes, systemIsLight, out var migratedColors);
            value.Validate();
            MigratedColors = migratedColors;
            return value;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                                          or JsonException)
        {
            LoadError = error;
            return new();
        }
    }

    internal static byte[] Serialize(WorkbenchPreferences value, bool allowForeignWorkspace = false)
    {
        ValidateTransfer(value, allowForeignWorkspace);
        return SettingsTransferJson.Serialize(value, MAXIMUM_FILE_BYTES);
    }

    internal static WorkbenchPreferences Deserialize(ReadOnlySpan<byte> bytes, bool allowForeignWorkspace = false,
        bool systemIsLight = false)
    {
        var value = SettingsTransferJson.Deserialize<WorkbenchPreferences>(bytes, MAXIMUM_FILE_BYTES);
        value = WorkbenchPreferencesMigration.Upgrade(value, bytes, systemIsLight, out _);
        ValidateTransfer(value, allowForeignWorkspace);
        return value;
    }

    private static void ValidateTransfer(WorkbenchPreferences value, bool allowForeignWorkspace)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (allowForeignWorkspace && value.Projects is { } projects && IsForeignAbsolutePath(projects.WorkspaceRoot))
        {
            var validation = value with
            {
                Projects = projects with { WorkspaceRoot = new ProjectPreferences().WorkspaceRoot }
            };
            validation.Validate();
        }
        else
        {
            value.Validate();
        }
    }

    private static bool IsForeignAbsolutePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl) || Path.IsPathFullyQualified(path))
        {
            return false;
        }

        if (path.StartsWith('/'))
        {
            return true;
        }

        if (path.IndexOfAny(['<', '>', '"', '|', '?', '*']) >= 0)
        {
            return false;
        }

        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
        {
            return path.AsSpan(2).IndexOf(':') < 0;
        }

        return path.StartsWith("\\\\", StringComparison.Ordinal) && path.IndexOf(':') < 0 &&
            path[2..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Length >= 2;
    }

    /// <summary>After serially writing temporary files to the same directory, replace them. Cancel the setting that does not commit incomplete tasks.</summary>
    public Task SaveAsync(WorkbenchPreferences value, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(value, false, cancellationToken);

    internal Task SaveFormalPreferencesAsync(WorkbenchPreferences value, CancellationToken cancellationToken = default) =>
        SaveCoreAsync(value, true, cancellationToken);

    private async Task SaveCoreAsync(WorkbenchPreferences value, bool projectFormalPreferences, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(value);
        value.Validate();
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var bytes = Serialize(value);
            if (projectFormalPreferences)
            {
                bytes = WorkspaceSettingsTransfer.ExportPreferences(bytes);
            }
            await File.WriteAllBytesAsync(temporary, bytes, cancellationToken)
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }

            gate.Release();
        }
    }
}
