using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Converts pinned definitions into independent editable subtrees while preserving port and origin identities.</summary>
public static class EffectDesignBlocks
{
    public static EffectDesignNode Instantiate(BlockVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        var ids = version.Nodes.Walk().ToDictionary(n => n.Id, _ => Guid.NewGuid());
        return new()
        {
            Kind = "group",
            Text = version.Name,
            VersionId = version.VersionId,
            Children = Rename(version.Nodes, ids, true),
            Ports = RemapPorts(version.Ports, ids)
        };
    }

    public static EffectDesignNode Restore(EffectDesignNode local, BlockVersion original)
    {
        ArgumentNullException.ThrowIfNull(local);
        if (local.VersionId != original.VersionId)
        {
            throw new InvalidOperationException("The selected block no longer references this definition.");
        }
        return Instantiate(original) with { Id = local.Id, OriginId = local.OriginId };
    }

    public static BlockVersion CreateVersion(EffectDesignNode group, BlockVersion? previous, string version)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (group.Kind != "group" || string.IsNullOrWhiteSpace(group.Text) ||
            (previous is not null && previous.VersionId != group.VersionId))
        {
            throw new InvalidOperationException("Select a named block and its original definition.");
        }
        var origins = Origins(previous?.Nodes ?? []).ToDictionary(n => n.Path, n => n.Id);
        var ids = Origins(group.Children).ToDictionary(n => n.Id, n => origins.GetValueOrDefault(n.Path, n.Id));
        var definition = (previous ?? new BlockVersion()) with
        {
            VersionId = Guid.NewGuid(),
            Version = version.Trim(),
            Name = group.Text.Trim(),
            Nodes = Rename(group.Children, ids, false),
            Ports = RemapPorts(group.Ports, ids)
        };
        EffectDesignValidation.ValidateVersions([definition]);
        return definition;
    }

    /// <summary>Attach one pinned definition and only the dependencies it needs, without changing existing references.</summary>
    public static (EffectDesignDocument Document, BlockVersion Version) Include(EffectDesignDocument document,
        BlockVersion version, ImmutableArray<BlockVersion> versions)
    {
        var (catalog, root) = EffectDesignDependencies.Include(document.Versions, version, versions);
        return (document with { Versions = catalog }, root);
    }

    public static ImmutableArray<BlockVersion> RequiredVersions(EffectDesignDocument document)
    {
        EffectDesignValidation.Validate(document);
        return EffectDesignDependencies.Order(document.Versions, EffectDesignDependencies.References(document.Nodes));
    }

    // A nested definition can occur twice with the same child origins. Only the enclosing instance path
    // distinguishes them after reordering. Ordinary statement moves keep their origin within that path.
    internal static IEnumerable<(Guid Id, string Path)> Origins(ImmutableArray<EffectDesignNode> nodes, string prefix = "")
    {
        foreach (var node in nodes)
        {
            var origin = prefix + (node.OriginId ?? node.Id).ToString("N");
            yield return (node.Id, origin);
            var childPrefix = node.Kind == "group" ? origin : prefix;
            foreach (var child in Origins(node.Children, childPrefix))
            {
                yield return child;
            }
            foreach (var child in Origins(node.Alternative, childPrefix))
            {
                yield return child;
            }
        }
    }

    internal static ImmutableArray<EffectDesignNode> Rename(ImmutableArray<EffectDesignNode> nodes,
        IReadOnlyDictionary<Guid, Guid> ids, bool instantiate)
    {
        return [.. nodes.Select(n => n with
        {
            Id = ids[n.Id],
            OriginId = instantiate ? n.OriginId ?? n.Id : n.OriginId == ids[n.Id] ? null : n.OriginId,
            Ports = RemapPorts(n.Ports, ids),
            Children = Rename(n.Children, ids, instantiate),
            Alternative = Rename(n.Alternative, ids, instantiate)
        })];
    }

    internal static ImmutableArray<BlockPort> RemapPorts(ImmutableArray<BlockPort> ports, IReadOnlyDictionary<Guid, Guid> ids)
    {
        return [.. ports.Select(p => p with
        {
            NodeId = ids.TryGetValue(p.NodeId, out var id) ? id : throw new InvalidDataException("Missing block input target.")
        })];
    }
}
