using System.Collections.Immutable;
using AegiNext.Application.Fonts;
using AegiNext.Core.Presets;
using AegiNext.Core.Timing;

namespace AegiNext.Application.Presets;

/// <summary>All styles in the shared effect library are modified and published through the same listing process.</summary>
public sealed class SubtitleStylePresetLibrary : IDisposable
{
    private readonly EffectLibraryRepository repository;
    private readonly bool ownsRepository;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly Lock lifetime = new();
    private bool disposed;
    private int operations;

    /// <summary>Create a separate directory for the current version; do not use the old template files.</summary>
    public SubtitleStylePresetLibrary(string absoluteDirectoryPath) : this(new EffectLibraryRepository(absoluteDirectoryPath))
    {
        ownsRepository = true;
    }

    /// <summary>Connect to the shared effect libraries owned by the host. Release the backend resources, but do not release the shared repositories.</summary>
    public SubtitleStylePresetLibrary(EffectLibraryRepository repository)
    {
        ArgumentNullException.ThrowIfNull(repository);
        this.repository = repository;
    }

    public SubtitleStylePresetCollection Snapshot => repository.Snapshot.Styles;

    /// <summary>Read and fully verify the current version of the directory library.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default) => ExecuteAsync(() => repository.LoadAsync(cancellationToken), cancellationToken);

    /// <summary>Update style metadata, retaining the current private fonts and personal effects from the same period.</summary>
    public Task UpsertAsync(SubtitleStylePreset preset, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return ExecuteAsync(() => repository.UpdateStylesAsync(current => Upsert(current, preset), cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>Save the captured styles; empty font collections only update parameters. When carrying project font families, save them together with the styles in the same revision.</summary>
    public Task UpsertAsync(CapturedSubtitleStyle captured, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captured);
        if (captured.FontFamilies.IsDefault)
        {
            throw new InvalidDataException("The collected set of font families cannot be set as the default value.");
        }
        if (captured.FontFamilies.IsEmpty)
        {
            return UpsertAsync(captured.Preset, cancellationToken);
        }
        var styles = new SubtitleStylePresetCollection { Presets = [captured.Preset] };
        PrivateFontFiles.ValidateCoverage(styles, captured.FontFamilies);
        return ExecuteAsync(() => repository.UpdateContentAsync(current => current with
        {
            Styles = Upsert(current.Styles, captured.Preset),
            FontFamilies = PrivateFontFiles.Merge(current.FontFamilies, captured.FontFamilies)
        }, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>It only covers the parameters of the saved styles. The identity, name, and time at the time of commit are retained. The project font family is saved atomically.</summary>
    public Task OverwriteAsync(CapturedSubtitleStyle captured, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captured);
        if (captured.FontFamilies.IsDefault)
        {
            throw new InvalidDataException("The collected set of font families cannot be set as the default value.");
        }
        if (!captured.FontFamilies.IsEmpty)
        {
            var styles = new SubtitleStylePresetCollection { Presets = [captured.Preset] };
            PrivateFontFiles.ValidateCoverage(styles, captured.FontFamilies);
        }
        return ExecuteAsync(() => repository.UpdateContentAsync(current =>
        {
            var target = current.Styles.Presets.FirstOrDefault(preset => preset.Id == captured.Preset.Id)
                ?? throw new InvalidDataException("The style preset to be overwritten does not exist.");
            var index = current.Styles.Presets.IndexOf(target);
            return current with
            {
                Styles = current.Styles with
                {
                    Presets = current.Styles.Presets.SetItem(index, target with { Style = captured.Preset.Style })
                },
                FontFamilies = captured.FontFamilies.IsEmpty
                    ? current.FontFamilies
                    : PrivateFontFiles.Merge(current.FontFamilies, captured.FontFamilies)
            };
        }, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>A time subsequent processor that is used to set or remove all the selected styles at once.</summary>
    public Task SetTimingPostProcessorAsync(IEnumerable<Guid> presetIds, TimingPostProcessorOptions? options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(presetIds);
        var ids = presetIds.ToHashSet();
        if (ids.Count == 0)
        {
            return ExecuteAsync(() => Task.CompletedTask, cancellationToken);
        }
        return ExecuteAsync(() => repository.UpdateStylesAsync(current =>
        {
            RequireSelection(current, ids);
            try
            {
                options?.Validate();
            }
            catch (ArgumentOutOfRangeException error)
            {
                throw new InvalidDataException("The time-related parameters associated with the subtitle style are invalid.", error);
            }
            return current with
            {
                Presets = current.Presets.Select(preset => ids.Contains(preset.Id) ? preset with { TimingPostProcessor = options } : preset).ToImmutableArray()
            };
        }, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>Deleting a style does not remove the installed private font families.</summary>
    public Task RemoveAsync(Guid id, CancellationToken cancellationToken = default) => RemoveAsync([id], cancellationToken);

    /// <summary>After the selection is completed, the entire process will be verified. If there are any failures or cancellations, only some of the content will not be published.</summary>
    public Task RemoveAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var selection = ids.ToHashSet();
        if (selection.Count == 0)
        {
            return ExecuteAsync(() => Task.CompletedTask, cancellationToken);
        }
        return ExecuteAsync(() => repository.UpdateStylesAsync(current =>
        {
            RequireSelection(current, selection);
            return current with { Presets = current.Presets.Where(preset => !selection.Contains(preset.Id)).ToImmutableArray() };
        }, cancellationToken: cancellationToken), cancellationToken);
    }

    /// <summary>Importing a current style package; does not automatically resolve conflicts regarding style identities or names.</summary>
    public Task ImportAsync(string path, CancellationToken cancellationToken = default) => ImportAsync([path], cancellationToken);

    /// <summary>Commit all the current style packages completely before making another commit.</summary>
    public Task ImportAsync(IEnumerable<string> paths, CancellationToken cancellationToken = default) => ImportAsync(paths, null, cancellationToken);

    /// <summary>After saving the styles and fonts, call the host to commit the changes.</summary>
    public Task ImportAsync(IEnumerable<string> paths, Action? beforeCommit, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var inputs = paths.ToArray();
        if (inputs.Length == 0)
        {
            return ExecuteAsync(() => Task.CompletedTask, cancellationToken);
        }
        return ExecuteAsync(async () =>
        {
            var presets = ImmutableArray.CreateBuilder<SubtitleStylePreset>();
            var families = new Dictionary<string, AegiNext.Core.Fonts.FontFamilyBundle>(StringComparer.OrdinalIgnoreCase);
            var fontData = new Dictionary<string, ImmutableArray<byte>>(StringComparer.Ordinal);
            long inputBytes = 0;
            foreach (var path in inputs)
            {
                var package = await SubtitleStylePresetStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
                inputBytes = checked(inputBytes + package.Styles.Presets.Sum(preset =>
                    (long)SubtitleStylePresetMetadataStore.Serialize(new() { Presets = [preset] }).Length));
                presets.AddRange(package.Styles.Presets);
                foreach (var family in package.FontFamilies)
                {
                    if (families.TryGetValue(family.FamilyName, out var previous) && !PrivateFontFiles.SameFamily(previous, family))
                    {
                        throw new InvalidDataException("The imported files contain different versions of the same font family.");
                    }
                    families[family.FamilyName] = PrivateFontFiles.ShareFontData(family, fontData);
                }
                PrivateFontFiles.ValidateInputBudget(families.Values, inputBytes);
            }
            await repository.UpdateContentAsync(current => current with
            {
                Styles = current.Styles with { Presets = current.Styles.Presets.AddRange(presets) },
                FontFamilies = families.Count == 0 ? current.FontFamilies : PrivateFontFiles.Merge(current.FontFamilies, families.Values)
            }, beforeCommit, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Export the specified or all styles. By default, the fonts installed in the current library will be included. You can export only the original style parameters.</summary>
    public Task ExportAsync(string path, IEnumerable<Guid>? ids = null, CancellationToken cancellationToken = default, bool includeFonts = true)
    {
        var selected = ids?.ToHashSet();
        return ExecuteAsync(async () =>
        {
            await repository.EnsureInitializedAsync(cancellationToken).ConfigureAwait(false);
            var captured = repository.Snapshot;
            if (selected is not null)
            {
                RequireSelection(captured.Styles, selected);
            }
            var styles = captured.Styles with
            {
                Presets = selected is null ? captured.Styles.Presets : captured.Styles.Presets.Where(preset => selected.Contains(preset.Id)).ToImmutableArray()
            };
            await ExportCoreAsync(styles, captured, path, cancellationToken, includeFonts).ConfigureAwait(false);
        }, cancellationToken);
    }

    /// <summary>Export the frozen individual styles. By default, the complete font family installed during installation will be included in the export file. You can export only the original style parameters.</summary>
    public Task ExportAsync(SubtitleStylePreset preset, string path, CancellationToken cancellationToken = default, bool includeFonts = true)
    {
        ArgumentNullException.ThrowIfNull(preset);
        return ExecuteAsync(() => ExportCoreAsync(new() { Presets = [preset] }, repository.Snapshot, path, cancellationToken, includeFonts), cancellationToken);
    }

    /// <summary>Rejection occurred before the operation was completed. Ensure that the host explicitly waits for the asynchronous tasks to finish.</summary>
    public void Dispose()
    {
        lock (lifetime)
        {
            if (disposed)
            {
                return;
            }
            if (operations != 0)
            {
                throw new InvalidOperationException("Please wait for the style library's asynchronous operations to complete before releasing the library.");
            }
            disposed = true;
            gate.Dispose();
            if (ownsRepository)
            {
                repository.Dispose();
            }
        }
    }

    private Task ExportCoreAsync(SubtitleStylePresetCollection styles, EffectLibrarySnapshot snapshot, string path, CancellationToken cancellationToken,
        bool includeFonts)
    {
        if (repository.IsManagedPath(path))
        {
            throw new InvalidDataException("The exported position cannot overwrite the currently used effect library or private fonts.");
        }
        var names = styles.Presets.Select(preset => preset.Style.FontFamily).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return SubtitleStylePresetStore.SaveAsync(new()
        {
            Styles = styles, IncludesFonts = includeFonts,
            FontFamilies = includeFonts ? snapshot.FontFamilies.Where(family => names.Contains(family.FamilyName)).ToImmutableArray() : []
        }, path, cancellationToken);
    }

    private static SubtitleStylePresetCollection Upsert(SubtitleStylePresetCollection current, SubtitleStylePreset preset)
    {
        var index = current.Presets.IndexOf(current.Presets.FirstOrDefault(item => item.Id == preset.Id)!);
        return current with { Presets = index < 0 ? current.Presets.Add(preset) : current.Presets.SetItem(index, preset) };
    }

    private static void RequireSelection(SubtitleStylePresetCollection current, HashSet<Guid> ids)
    {
        if (current.Presets.Count(preset => ids.Contains(preset.Id)) != ids.Count)
        {
            throw new InvalidDataException("The selected preset does not exist.");
        }
    }

    private async Task ExecuteAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        lock (lifetime)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            operations++;
        }
        var acquired = false;
        try
        {
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            await action().ConfigureAwait(false);
        }
        finally
        {
            if (acquired)
            {
                gate.Release();
            }
            lock (lifetime)
            {
                operations--;
            }
        }
    }
}
