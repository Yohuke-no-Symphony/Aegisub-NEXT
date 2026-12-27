using System.Collections.Immutable;
using System.Text.Json.Serialization.Metadata;
using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

public sealed partial class EffectDesignStore
{
    private static readonly JsonTypeInfo<EffectDesignBatchFile> batchType =
        EffectDesignStorage.Metadata<EffectDesignBatchFile>(EffectDesignBatchJsonContext.Default);

    /// <summary>Update independent matching references, committing each work once. Conflicts stay in the batch.</summary>
    public Task<EffectDesignBatch> UpdateAsync(BlockVersion target, ImmutableArray<BlockVersion> versions,
        IEnumerable<Guid>? workIds = null, CancellationToken cancellationToken = default)
    {
        return UpdateCoreAsync(target, versions, workIds?.ToHashSet(), null, cancellationToken);
    }

    /// <summary>Apply a reviewed selection only to works still at their previewed revision.</summary>
    public Task<EffectDesignBatch> UpdateCheckedAsync(BlockVersion target, ImmutableArray<BlockVersion> versions,
        IReadOnlyDictionary<Guid, Guid> expectedRevisions, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedRevisions);
        var expected = expectedRevisions.ToImmutableDictionary();
        return UpdateCoreAsync(target, versions, expected.Keys.ToHashSet(), expected, cancellationToken);
    }

    private async Task<EffectDesignBatch> UpdateCoreAsync(BlockVersion target, ImmutableArray<BlockVersion> versions,
        HashSet<Guid>? selection, ImmutableDictionary<Guid, Guid>? expected, CancellationToken cancellationToken)
    {
        var (dependencies, root) = EffectDesignDependencies.Include([], target, versions);
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        if (expected is not null)
        {
            var library = (await ListVersionsAsync(cancellationToken).ConfigureAwait(false)).ToDictionary(v => v.VersionId);
            if (dependencies.Any(v => !library.TryGetValue(v.VersionId, out var current) || current.BranchId != v.BranchId ||
                !EffectDesignDependencies.Equivalent(v, current)))
            {
                throw new InvalidOperationException("The selected definition has changed. Review the update again.");
            }
        }
        var items = ImmutableArray.CreateBuilder<EffectDesignBatchItem>();
        var originals = ImmutableArray.CreateBuilder<EffectDesignDocument>();
        var changes = new List<EffectDesignDocument>();
        foreach (var document in await ListAsync(cancellationToken).ConfigureAwait(false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (selection is not null && !selection.Contains(document.WorkId))
            {
                continue;
            }
            var matching = document.Versions.Where(v => IsUpdate(v, root)).ToDictionary(v => v.VersionId);
            var nodes = document.Nodes.Walk().Where(n => n.VersionId is { } id && matching.ContainsKey(id)).ToArray();
            if (nodes.Length == 0)
            {
                continue;
            }

            originals.Add(document);
            if (expected is not null && expected[document.WorkId] != document.Revision)
            {
                items.AddRange(nodes.Select(n => new EffectDesignBatchItem(document.WorkId, document.Name, n.Id, [], Skipped: true)));
                continue;
            }
            var overlapping = Overlaps(nodes);
            var first = items.Count;
            var (candidate, incoming) = EffectDesignBlocks.Include(document, root, dependencies);
            foreach (var node in nodes)
            {
                var item = new EffectDesignBatchItem(document.WorkId, document.Name, node.Id, []);
                if (document.Drafts.Count > 0 || overlapping.Contains(node.Id) || incoming.BranchId != root.BranchId)
                {
                    items.Add(item with { Skipped = true });
                    continue;
                }
                var result = EffectDesignMerge.Preview(matching[node.VersionId!.Value], node, incoming);
                items.Add(item with { Conflicts = result.Conflicts });
                if (result.Conflicts.IsEmpty)
                {
                    candidate = candidate with { Nodes = candidate.Nodes.Update(node.Id, _ => result.Node) };
                }
            }
            if (candidate.Nodes == document.Nodes)
            {
                continue;
            }
            try
            {
                ValidateCandidate(candidate);
                changes.Add(candidate);
            }
            catch (Exception error) when (error is InvalidDataException or EffectScriptException)
            {
                for (var i = first; i < items.Count; i++)
                {
                    if (items[i].Conflicts.IsEmpty)
                    {
                        items[i] = items[i] with { Skipped = true };
                    }
                }
            }
        }

        var batch = new EffectDesignBatch(Guid.NewGuid(), DateTimeOffset.UtcNow, root, items.ToImmutable());
        if (batch.Items.IsEmpty)
        {
            return batch;
        }
        var file = new EffectDesignBatchFile(1, batch, dependencies, originals.ToImmutable(),
            originals.ToImmutableDictionary(d => d.WorkId, d => d.Revision), null, null, []);
        await WriteBatchAsync(file, cancellationToken).ConfigureAwait(false);
        foreach (var change in changes)
        {
            var next = file.Batch.Items.Select(i => i.WorkId == change.WorkId && !i.Skipped && i.Conflicts.IsEmpty
                ? i with { Applied = true }
                : i).ToImmutableArray();
            file = await CommitBatchWorkAsync(file, change, next, cancellationToken).ConfigureAwait(false);
        }
        return file.Batch;
    }

    public async Task<ImmutableArray<EffectDesignBatch>> ListBatchesAsync(CancellationToken cancellationToken = default)
    {
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var batches = ImmutableArray.CreateBuilder<EffectDesignBatch>();
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "batch-*.json"))
        {
            if (Guid.TryParseExact(Path.GetFileNameWithoutExtension(path).AsSpan(6), "N", out var id))
            {
                batches.Add((await ReadBatchAsync(id, cancellationToken).ConfigureAwait(false)).Batch);
            }
        }
        return [.. batches.OrderByDescending(b => b.CreatedAt)];
    }

    public async Task<EffectDesignBatch> ResolveAsync(Guid batchId, Guid workId, Guid nodeId,
        IReadOnlyDictionary<Guid, bool> choices, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choices);
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var file = await ReadBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        var item = file.Batch.Items.Single(i => i.WorkId == workId && i.NodeId == nodeId);
        var document = await LoadAsync(workId, cancellationToken).ConfigureAwait(false);
        if (item.Applied || item.Skipped || item.Conflicts.IsEmpty || file.Revisions[workId] != document.Revision)
        {
            throw new InvalidOperationException("This work or conflict has changed. Start a fresh comparison.");
        }
        var local = document.Nodes.Walk().Single(n => n.Id == nodeId);
        var original = document.Versions.Single(v => v.VersionId == local.VersionId);
        var (candidate, incoming) = EffectDesignBlocks.Include(document, file.Batch.Target, file.Dependencies);
        var result = EffectDesignMerge.Preview(original, local, incoming, choices);
        if (!result.Conflicts.IsEmpty)
        {
            throw new InvalidOperationException("Resolve all conflicts in this occurrence before updating it.");
        }

        candidate = candidate with { Nodes = candidate.Nodes.Update(nodeId, _ => result.Node) };
        ValidateCandidate(candidate);
        var next = file.Batch.Items.Replace(item, item with { Applied = true, Conflicts = [] });
        return (await CommitBatchWorkAsync(file, candidate, next, cancellationToken).ConfigureAwait(false)).Batch;
    }

    /// <summary>Roll back only works still at the last revision committed by this batch.</summary>
    public async Task<EffectDesignBatch> RollbackAsync(Guid batchId, CancellationToken cancellationToken = default)
    {
        using var lease = await AcquireAsync(cancellationToken).ConfigureAwait(false);
        var file = await ReadBatchAsync(batchId, cancellationToken).ConfigureAwait(false);
        foreach (var original in file.Originals)
        {
            var id = original.WorkId;
            bool Eligible(EffectDesignBatchItem item) => item.WorkId == id && item.Applied && !item.RolledBack && !item.Skipped;
            if (!file.Batch.Items.Any(Eligible))
            {
                continue;
            }
            if (!File.Exists(WorkPath(id)) ||
                (await LoadAsync(id, cancellationToken).ConfigureAwait(false)).Revision != file.Revisions[id])
            {
                var skipped = file.Batch.Items.Select(i => Eligible(i) ? i with { Skipped = true } : i).ToImmutableArray();
                file = file with { Batch = file.Batch with { Items = skipped } };
                await WriteBatchAsync(file, cancellationToken).ConfigureAwait(false);
                continue;
            }
            var next = file.Batch.Items.Select(i => Eligible(i) ? i with { RolledBack = true } : i).ToImmutableArray();
            var restored = original with { Revision = file.Revisions[id] };
            file = await CommitBatchWorkAsync(file, restored, next, cancellationToken).ConfigureAwait(false);
        }
        return file.Batch;
    }

    private static bool IsUpdate(BlockVersion current, BlockVersion target)
    {
        if (current.BlockId != target.BlockId || current.BranchId != target.BranchId ||
            current.VersionId == target.VersionId || current.Version == target.Version)
        {
            return false;
        }
        return !Version.TryParse(current.Version, out var old) || !Version.TryParse(target.Version, out var next) || old < next;
    }

    private static HashSet<Guid> Overlaps(EffectDesignNode[] nodes)
    {
        var ids = nodes.Select(n => n.Id).ToHashSet();
        var result = new HashSet<Guid>();
        foreach (var node in nodes)
        {
            foreach (var child in node.Children.Walk().Where(n => ids.Contains(n.Id)))
            {
                result.Add(node.Id);
                result.Add(child.Id);
            }
        }
        return result;
    }

    private static void ValidateCandidate(EffectDesignDocument document)
    {
        _ = EffectDesignBlocks.RequiredVersions(document);
        EffectDesignDependencies.ValidatePorts(document.Nodes, []);
        _ = EffectDesignScript.Export(document.Nodes);
    }

    private async Task<EffectDesignBatchFile> CommitBatchWorkAsync(EffectDesignBatchFile file, EffectDesignDocument document,
        ImmutableArray<EffectDesignBatchItem> items, CancellationToken cancellationToken)
    {
        var pending = file with { PendingWorkId = document.WorkId, PendingRevision = Guid.NewGuid(), PendingItems = items };
        await WriteBatchAsync(pending, cancellationToken).ConfigureAwait(false);
        var saved = await SaveLockedAsync(document, pending.PendingRevision!.Value, cancellationToken).ConfigureAwait(false);
        var completed = CompleteWrite(pending, saved);
        await WriteBatchAsync(completed, CancellationToken.None).ConfigureAwait(false);
        return completed;
    }

    private static EffectDesignBatchFile CompleteWrite(EffectDesignBatchFile file, EffectDesignDocument saved)
    {
        return file with
        {
            Batch = file.Batch with { Items = file.PendingItems },
            Revisions = file.Revisions.SetItem(saved.WorkId, saved.Revision),
            PendingWorkId = null,
            PendingRevision = null,
            PendingItems = []
        };
    }

    private async Task<EffectDesignBatchFile> ReadBatchAsync(Guid id, CancellationToken cancellationToken)
    {
        var file = await EffectDesignStorage.ReadAsync(BatchPath(id), batchType, cancellationToken).ConfigureAwait(false);
        if (file.SchemaVersion != 1 || file.Batch.BatchId != id || file.Batch.Items.Any(i => i is null) ||
            file.Originals.Any(d => d is null || !file.Revisions.ContainsKey(d.WorkId)))
        {
            throw new InvalidDataException("Invalid effect design batch.");
        }
        // If the process stopped after replacing the work but before confirming its item list, the revision is the receipt.
        if (file.PendingWorkId is { } pending && File.Exists(WorkPath(pending)))
        {
            var current = await LoadAsync(pending, cancellationToken).ConfigureAwait(false);
            if (current.Revision == file.PendingRevision)
            {
                file = CompleteWrite(file, current);
                await WriteBatchAsync(file, cancellationToken).ConfigureAwait(false);
            }
        }
        if (file.Batch.Items.Any(i => !i.Applied && !i.Skipped && i.Conflicts.IsEmpty))
        {
            var interrupted = file.Batch.Items.Select(i => !i.Applied && i.Conflicts.IsEmpty ? i with { Skipped = true } : i);
            file = file with { Batch = file.Batch with { Items = [.. interrupted] } };
        }
        return file;
    }

    private Task WriteBatchAsync(EffectDesignBatchFile file, CancellationToken cancellationToken)
    {
        return EffectDesignStorage.WriteAsync(BatchPath(file.Batch.BatchId), file, batchType, cancellationToken);
    }

    private string BatchPath(Guid id) => Path.Combine(DirectoryPath, $"batch-{id:N}.json");
}
