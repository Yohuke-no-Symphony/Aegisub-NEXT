using System.Text.Json.Serialization.Metadata;
using AegiNext.Application.Presets;
using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Publishes an explicit work revision as an independent v3 preset using a durable publication record.</summary>
public static class EffectDesignPublisher
{
    private static readonly JsonTypeInfo<EffectDesignPublication> publicationType =
        EffectDesignStorage.Metadata<EffectDesignPublication>(EffectDesignPublicationJsonContext.Default);

    public static Task<EffectDesignDocument> PublishAsync(EffectDesignStore store, EffectLibraryRepository repository,
        EffectDesignDocument savedDocument, CancellationToken cancellationToken = default)
    {
        return PublishCoreAsync(store, repository, savedDocument, false, cancellationToken);
    }

    public static Task<EffectDesignDocument> PublishAsNewAsync(EffectDesignStore store, EffectLibraryRepository repository,
        EffectDesignDocument savedDocument, CancellationToken cancellationToken = default)
    {
        return PublishCoreAsync(store, repository, savedDocument, true, cancellationToken);
    }

    /// <summary>Return standalone source with a personal script identity. The editable header is never modified.</summary>
    public static string GetSource(EffectDesignDocument document)
    {
        return BuildSource(document, document.PublishedSource is { } source
            ? EffectScriptParser.Parse(source).Id
            : PersonalId(document.WorkId));
    }

    /// <summary>Reconcile pending receipts after a restart without ever creating a preset during recovery.</summary>
    public static async Task<int> RecoverAsync(EffectDesignStore store, EffectLibraryRepository repository,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(repository);
        using var lease = await store.AcquireAsync(cancellationToken).ConfigureAwait(false);
        var recovered = 0;
        foreach (var path in Directory.EnumerateFiles(store.DirectoryPath, "publication-*.json"))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path).AsSpan(12), "N", out var workId))
            {
                continue;
            }
            await repository.RefreshAsync(cancellationToken).ConfigureAwait(false);
            var work = await store.LoadAsync(workId, cancellationToken).ConfigureAwait(false);
            var reconciled = await RecoverWorkAsync(store, repository, work, cancellationToken).ConfigureAwait(false);
            if (reconciled.Revision != work.Revision)
            {
                recovered++;
            }
        }
        return recovered;
    }

    private static async Task<EffectDesignDocument> PublishCoreAsync(EffectDesignStore store, EffectLibraryRepository repository,
        EffectDesignDocument requested, bool asNew, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(requested);
        if (requested.Revision == Guid.Empty)
        {
            throw new InvalidOperationException("Save the work before publishing.");
        }

        using var lease = await store.AcquireAsync(cancellationToken).ConfigureAwait(false);
        var current = await store.LoadAsync(requested.WorkId, cancellationToken).ConfigureAwait(false);
        await repository.RefreshAsync(cancellationToken).ConfigureAwait(false);
        current = await RecoverWorkAsync(store, repository, current, cancellationToken).ConfigureAwait(false);

        var prior = Receipt(current);
        var id = asNew ? Guid.NewGuid() : current.PresetId ?? Guid.NewGuid();
        var sourceId = asNew ? PersonalId(id) : prior is null ? PersonalId(current.WorkId) : EffectScriptParser.Parse(prior.Source).Id;
        var source = BuildSource(current, sourceId);
        var target = new EffectScriptPreset(id, current.Name.Trim(), source);
        if (requested.Name != current.Name || BuildSource(requested, sourceId) != source ||
            (requested.Revision != current.Revision && (asNew || target != prior)))
        {
            throw new InvalidOperationException("The saved work changed. Reload it before publishing.");
        }
        _ = EffectScriptParameterBinder.Bind(EffectScriptPresetService.Validate(target));
        var path = PendingPath(store, current.WorkId);
        if (!asNew)
        {
            CheckPrevious(repository.Snapshot, prior);
            if (target == prior)
            {
                return current;
            }
        }

        var pending = new EffectDesignPublication(1, current.WorkId, current.Revision, prior, target);
        await EffectDesignStorage.WriteAsync(path, pending, publicationType, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = repository.Snapshot;
            if (!asNew)
            {
                CheckPrevious(snapshot, prior);
            }
            try
            {
                await repository.UpdateAsync(snapshot.Revision, state =>
                {
                    var presets = state.Effects.Presets;
                    var changed = asNew || prior is null ? presets.Add(target) : presets.Replace(prior, target);
                    return state with { Effects = state.Effects with { Presets = changed } };
                }, cancellationToken: cancellationToken).ConfigureAwait(false);
                break;
            }
            catch (InvalidOperationException) when (repository.Snapshot.Revision != snapshot.Revision)
            {
                // Another process won the library lease. Re-check the target against its latest entry.
            }
        }

        try
        {
            return await SaveReceiptAsync(store, current, target, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            throw new EffectDesignReceiptException(error);
        }
    }

    private static async Task<EffectDesignDocument> RecoverWorkAsync(EffectDesignStore store, EffectLibraryRepository repository,
        EffectDesignDocument current, CancellationToken cancellationToken)
    {
        var path = PendingPath(store, current.WorkId);
        if (!File.Exists(path))
        {
            return current;
        }
        var pending = await EffectDesignStorage.ReadAsync(path, publicationType, cancellationToken).ConfigureAwait(false);
        if (pending.SchemaVersion != 1 || pending.WorkId != current.WorkId || pending.Revision == Guid.Empty || pending.Target is null)
        {
            throw new InvalidDataException("Invalid pending effect design publication.");
        }
        var actual = repository.Snapshot.Effects.Presets.FirstOrDefault(p => p.Id == pending.Target.Id);
        var prior = Receipt(current);
        if (actual == pending.Target && prior != pending.Target && prior == pending.Previous)
        {
            // Only attach the receipt. A newer editable draft must remain the active work.
            return await SaveReceiptAsync(store, current, pending.Target, cancellationToken).ConfigureAwait(false);
        }
        File.Delete(path);
        return current;
    }

    private static async Task<EffectDesignDocument> SaveReceiptAsync(EffectDesignStore store, EffectDesignDocument document,
        EffectScriptPreset target, CancellationToken cancellationToken)
    {
        var withReceipt = document with
        {
            PresetId = target.Id,
            PublishedName = target.Name,
            PublishedSource = target.Source
        };
        var saved = await store.SaveLockedAsync(withReceipt, Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        File.Delete(PendingPath(store, document.WorkId));
        return saved;
    }

    private static void CheckPrevious(EffectLibrarySnapshot snapshot, EffectScriptPreset? prior)
    {
        if (prior is not null && snapshot.Effects.Presets.FirstOrDefault(p => p.Id == prior.Id) != prior)
        {
            throw new InvalidOperationException("The published preset was modified or deleted externally. Review it or publish a new copy.");
        }
    }

    private static EffectScriptPreset? Receipt(EffectDesignDocument document) => document.PresetId is { } id
        ? new(id, document.PublishedName!, document.PublishedSource!)
        : null;

    private static string BuildSource(EffectDesignDocument document, string id)
    {
        if (document.Drafts.Count != 0)
        {
            throw new InvalidDataException("Finish all formula drafts before publishing.");
        }
        _ = EffectDesignBlocks.RequiredVersions(document);
        EffectDesignDependencies.ValidatePorts(document.Nodes, []);
        var source = EffectDesignScript.Export(document.Nodes);
        var firstQuote = source.IndexOf('"');
        var lastQuote = source.IndexOf('"', firstQuote + 1);
        return string.Concat(source.AsSpan(0, firstQuote + 1), id, source.AsSpan(lastQuote));
    }

    private static string PersonalId(Guid id) => $"design-{id:N}";

    private static string PendingPath(EffectDesignStore store, Guid id) =>
        Path.Combine(store.DirectoryPath, $"publication-{id:N}.json");
}
