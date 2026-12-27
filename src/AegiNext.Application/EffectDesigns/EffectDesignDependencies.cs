using System.Collections.Immutable;
using System.Text.Json;

namespace AegiNext.Application.EffectDesigns;

internal static class EffectDesignDependencies
{
    internal static IEnumerable<Guid> References(ImmutableArray<EffectDesignNode> nodes)
    {
        return nodes.Walk().Where(n => n.VersionId.HasValue).Select(n => n.VersionId!.Value).Distinct();
    }

    // Iterative post-order traversal lets a long chain of small definitions share one definition per dependency.
    internal static ImmutableArray<BlockVersion> Order(ImmutableArray<BlockVersion> versions, IEnumerable<Guid> roots)
    {
        EffectDesignValidation.ValidateVersions(versions);
        var byId = versions.ToDictionary(v => v.VersionId);
        var active = new HashSet<Guid>();
        var done = new HashSet<Guid>();
        var ordered = ImmutableArray.CreateBuilder<BlockVersion>();
        var stack = new Stack<(Guid Id, bool Exit)>();
        foreach (var root in roots)
        {
            stack.Push((root, false));
            while (stack.TryPop(out var step))
            {
                if (done.Contains(step.Id))
                {
                    continue;
                }
                if (!byId.TryGetValue(step.Id, out var definition))
                {
                    throw new InvalidDataException($"Missing block definition {step.Id}.");
                }
                if (step.Exit)
                {
                    active.Remove(step.Id);
                    done.Add(step.Id);
                    ordered.Add(definition);
                    continue;
                }
                if (!active.Add(step.Id))
                {
                    throw new InvalidDataException($"Cyclic block dependency at {definition.Name}.");
                }
                ValidatePorts(definition.Nodes, definition.Ports);
                stack.Push((step.Id, true));
                foreach (var child in References(definition.Nodes))
                {
                    stack.Push((child, false));
                }
            }
        }
        return ordered.ToImmutable();
    }

    internal static void ValidatePorts(ImmutableArray<EffectDesignNode> nodes, ImmutableArray<BlockPort> ports)
    {
        ValidateTargets(nodes, ports);
        foreach (var node in nodes.Walk())
        {
            ValidateTargets(node.Children, node.Ports);
        }

        static void ValidateTargets(ImmutableArray<EffectDesignNode> nodes, ImmutableArray<BlockPort> ports)
        {
            if (ports.IsEmpty)
            {
                return;
            }
            var targets = nodes.Walk().ToDictionary(n => n.Id);
            if (ports.Any(p => !targets.TryGetValue(p.NodeId, out var node) || string.IsNullOrWhiteSpace(p.Name) ||
                node.Kind == "group" || (uint)p.Index >= (uint)EffectDesignScript.GetExpressions(node.Text).Length) ||
                ports.DistinctBy(p => (p.NodeId, p.Index)).Count() != ports.Length)
            {
                throw new InvalidDataException("A block input is missing its target or duplicates a binding.");
            }
        }
    }

    internal static (ImmutableArray<BlockVersion> Catalog, BlockVersion Root) Include(
        ImmutableArray<BlockVersion> existing, BlockVersion version, ImmutableArray<BlockVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(version);
        EffectDesignValidation.ValidateVersions(versions);
        var source = versions.Where(v => v.VersionId != version.VersionId).Append(version).ToImmutableArray();
        var sourceIds = source.Select(v => v.VersionId).ToHashSet();
        var ordered = Order(source.AddRange(existing.Where(v => !sourceIds.Contains(v.VersionId))), [version.VersionId]);
        var (catalog, map) = Merge(existing, ordered);
        return (catalog, map[version.VersionId]);
    }

    internal static (ImmutableArray<BlockVersion> Catalog, Dictionary<Guid, BlockVersion> Mapping) Merge(
        ImmutableArray<BlockVersion> existing, ImmutableArray<BlockVersion> ordered)
    {
        var result = existing.ToBuilder();
        var ids = existing.Select(v => v.VersionId).ToHashSet();
        var mapping = new Dictionary<Guid, BlockVersion>();
        var branches = new Dictionary<(Guid, Guid), Guid>();
        var groups = existing.GroupBy(v => (v.BlockId, v.Version)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var source in ordered)
        {
            var current = source with { Nodes = Redirect(source.Nodes, mapping) };
            var key = (current.BlockId, current.Version);
            if (!groups.TryGetValue(key, out var candidates))
            {
                candidates = [];
                groups.Add(key, candidates);
            }

            // Normalize references before comparison. Identical outer blocks can point to different inner content.
            var same = candidates.FirstOrDefault(v => Equivalent(v, current));
            var branchKey = (source.BlockId, source.BranchId);
            if (same is not null)
            {
                mapping.Add(source.VersionId, same);
                branches.TryAdd(branchKey, same.BranchId);
                continue;
            }
            var branch = branches.GetValueOrDefault(branchKey, source.BranchId);
            if (candidates.Any(v => v.BranchId == branch))
            {
                branch = Guid.NewGuid();
                branches[branchKey] = branch;
            }
            current = current with
            {
                VersionId = ids.Add(current.VersionId) ? current.VersionId : Guid.NewGuid(),
                BranchId = branch
            };
            ids.Add(current.VersionId);
            candidates.Add(current);
            result.Add(current);
            mapping.Add(source.VersionId, current);
        }
        return (result.ToImmutable(), mapping);
    }

    internal static ImmutableArray<EffectDesignNode> Redirect(ImmutableArray<EffectDesignNode> nodes,
        IReadOnlyDictionary<Guid, BlockVersion> mapping)
    {
        return [.. nodes.Select(n => n with
        {
            VersionId = n.VersionId is { } id ? mapping[id].VersionId : null,
            Children = Redirect(n.Children, mapping),
            Alternative = Redirect(n.Alternative, mapping)
        })];
    }

    internal static bool Equivalent(BlockVersion left, BlockVersion right)
    {
        var normalized = right with { VersionId = left.VersionId, BranchId = left.BranchId };
        var type = EffectDesignBlocksJsonContext.Default.BlockVersion;
        return JsonSerializer.SerializeToUtf8Bytes(left, type).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(normalized, type));
    }
}
