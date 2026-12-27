using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Three-way comparison of a pinned definition, one edited occurrence and a new definition.</summary>
public sealed class EffectDesignMerge
{
    private readonly ImmutableArray<EffectDesignConflict>.Builder conflicts = ImmutableArray.CreateBuilder<EffectDesignConflict>();
    private readonly IReadOnlyDictionary<Guid, bool>? choices;
    private readonly Dictionary<Guid, bool> incompatibleInputs = [];

    private EffectDesignMerge(IReadOnlyDictionary<Guid, bool>? choices)
    {
        this.choices = choices;
    }

    public static EffectDesignMergeResult Preview(BlockVersion original, EffectDesignNode local, BlockVersion incoming,
        IReadOnlyDictionary<Guid, bool>? choices = null)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(incoming);
        if (local.Kind != "group" || local.VersionId != original.VersionId || original.BlockId != incoming.BlockId)
        {
            throw new InvalidOperationException("The selected block does not match the original and target definitions.");
        }
        if (original.VersionId == incoming.VersionId)
        {
            if (!EffectDesignDependencies.Equivalent(original, incoming))
            {
                throw new InvalidOperationException("Conflicting definitions must be assigned distinct versions first.");
            }
            return new(local, []);
        }

        var merge = new EffectDesignMerge(choices);
        var ids = EffectDesignBlocks.Origins(local.Children).ToDictionary(n => n.Path, n => n.Id);

        EffectDesignNode Align(BlockVersion version)
        {
            var mapping = new Dictionary<Guid, Guid>();
            foreach (var n in EffectDesignBlocks.Origins(version.Nodes))
            {
                mapping.Add(n.Id, ids.TryGetValue(n.Path, out var existing) ? existing : StableId(local.Id, n.Path));
            }
            return local with
            {
                Text = version.Name,
                Children = EffectDesignBlocks.Rename(version.Nodes, mapping, true),
                Ports = EffectDesignBlocks.RemapPorts(version.Ports, mapping)
            };
        }

        var before = Align(original);
        var after = Align(incoming);
        var result = merge.MergeNode(before, local, after);
        // Opposing moves across parent or alternative boundaries must never duplicate a subtree.
        if (result.Children.Walk().Select(n => n.Id).Distinct().Count() != result.Children.Walk().Count() ||
            HasIncompatibleMoves(before, local, after))
        {
            merge.conflicts.Clear();
            result = merge.Choose(local.Id, "move", Describe(before), Describe(local), Describe(after)) ? after : local;
        }
        return new(result with { VersionId = incoming.VersionId }, merge.conflicts.ToImmutable());
    }

    private static bool HasIncompatibleMoves(EffectDesignNode before, EffectDesignNode local, EffectDesignNode after)
    {
        var original = Places(before);
        var ours = Places(local);
        var theirs = Places(after);
        foreach (var (id, start) in original)
        {
            var left = ours.GetValueOrDefault(id);
            var right = theirs.GetValueOrDefault(id);
            if (start != left && start != right && left != right)
            {
                return true;
            }
        }
        return false;

        static Dictionary<Guid, (Guid, bool)> Places(EffectDesignNode root)
        {
            var result = new Dictionary<Guid, (Guid, bool)>();
            foreach (var parent in root.Children.Walk().Prepend(root))
            {
                foreach (var child in parent.Children)
                {
                    result[child.Id] = (parent.Id, false);
                }
                foreach (var child in parent.Alternative)
                {
                    result[child.Id] = (parent.Id, true);
                }
            }
            return result;
        }
    }

    private EffectDesignNode MergeNode(EffectDesignNode before, EffectDesignNode local, EffectDesignNode after)
    {
        if (before.Kind != after.Kind || local.Kind != before.Kind)
        {
            return Choose(local.Id, "kind", Describe(before), Describe(local), Describe(after)) ? after : local;
        }
        AlignInputs(before, ref local, ref after);
        var children = MergeBranch(local.Id, "children", before.Children, local.Children, after.Children);
        var alternative = MergeBranch(local.Id, "alternative", before.Alternative, local.Alternative, after.Alternative);
        var version = local.VersionId == before.VersionId ? after.VersionId : local.VersionId;
        if (local.VersionId != before.VersionId && after.VersionId != before.VersionId && local.VersionId != after.VersionId &&
            Choose(local.Id, "version", $"{before.VersionId}", $"{local.VersionId}", $"{after.VersionId}"))
        {
            version = after.VersionId;
        }
        return local with
        {
            Text = MergeText(local.Id, before.Text, local.Text, after.Text),
            Children = children,
            Alternative = alternative,
            HasElse = local.HasElse == before.HasElse ? after.HasElse : local.HasElse,
            VersionId = version,
            Ports = MergePorts(local.Id, before.Ports, local.Ports, after.Ports, children)
        };
    }

    private ImmutableArray<EffectDesignNode> MergeBranch(Guid parent, string slot, ImmutableArray<EffectDesignNode> before,
        ImmutableArray<EffectDesignNode> local, ImmutableArray<EffectDesignNode> after)
    {
        if (before.IsEmpty && local.IsEmpty && after.IsEmpty)
        {
            return [];
        }
        var old = before.ToDictionary(n => n.Id);
        var left = local.ToDictionary(n => n.Id);
        var right = after.ToDictionary(n => n.Id);
        var surviving = new Dictionary<Guid, EffectDesignNode>();
        foreach (var id in left.Keys.Union(right.Keys))
        {
            old.TryGetValue(id, out var origin);
            left.TryGetValue(id, out var ours);
            right.TryGetValue(id, out var theirs);
            EffectDesignNode? node;
            if (incompatibleInputs.TryGetValue(id, out var takeIncoming))
            {
                node = takeIncoming ? theirs : ours;
            }
            else if (origin is not null && ours is not null && theirs is not null)
            {
                node = MergeNode(origin, ours, theirs);
            }
            else if (Same(ours, origin))
            {
                node = theirs;
            }
            else if (Same(theirs, origin) || Same(theirs, ours))
            {
                node = ours;
            }
            else
            {
                node = Choose(id, "node", Describe(origin), Describe(ours), Describe(theirs)) ? theirs : ours;
            }
            if (node is not null)
            {
                surviving.Add(id, node);
            }
        }

        var stable = old.Keys.Intersect(left.Keys).Intersect(right.Keys).ToHashSet();
        var baseline = before.Where(n => stable.Contains(n.Id)).Select(n => n.Id).ToArray();
        var oursOrder = local.Where(n => stable.Contains(n.Id)).Select(n => n.Id).ToArray();
        var theirsOrder = after.Where(n => stable.Contains(n.Id)).Select(n => n.Id).ToArray();
        var theirsFirst = oursOrder.SequenceEqual(baseline);
        if (!theirsFirst && !theirsOrder.SequenceEqual(baseline) && !oursOrder.SequenceEqual(theirsOrder))
        {
            theirsFirst = Choose(parent, slot, Order(before), Order(local), Order(after));
        }
        var preferred = theirsFirst ? after : local;
        var other = theirsFirst ? local : after;
        var order = preferred.Select(n => n.Id).Where(surviving.ContainsKey).ToList();
        var anchors = order.ToHashSet();
        var missing = new List<Guid>();
        foreach (var item in other)
        {
            if (anchors.Contains(item.Id))
            {
                if (missing.Count > 0)
                {
                    order.InsertRange(order.IndexOf(item.Id), missing);
                    missing.Clear();
                }
            }
            else if (surviving.ContainsKey(item.Id))
            {
                missing.Add(item.Id);
            }
        }
        order.AddRange(missing);
        return [.. order.Select(id => surviving[id])];

        static string Order(ImmutableArray<EffectDesignNode> list) => string.Join("\n", list.Select(n => n.Text));
    }

    private void AlignInputs(EffectDesignNode before, ref EffectDesignNode local, ref EffectDesignNode after)
    {
        foreach (var old in before.Ports)
        {
            var ours = local.Ports.FirstOrDefault(p => p.PortId == old.PortId);
            var theirs = after.Ports.FirstOrDefault(p => p.PortId == old.PortId);
            if (ours is null)
            {
                continue;
            }
            var supplied = ours.Value != old.Value;
            if (theirs is null ? supplied : !Compatible(old, theirs))
            {
                // Removing or changing the type of an input and replacing its directive are one decision.
                if (!incompatibleInputs.ContainsKey(ours.NodeId))
                {
                    var takeIncoming = Choose(ours.NodeId, "binding", old.Value, ours.Value, theirs?.Value ?? "");
                    incompatibleInputs.Add(ours.NodeId, takeIncoming);
                }
                continue;
            }
            if (!supplied || theirs is null)
            {
                continue;
            }

            // The argument is materialized in a directive. Carry it to the new slot before comparing text,
            // so an overridden parameter and a changed default do not also appear as a formula conflict.
            after = EffectDesignPorts.Change(after, theirs, ours.Value);
            if (ours.NodeId != theirs.NodeId || ours.Index != theirs.Index)
            {
                local = EffectDesignPorts.Change(local, ours, old.Value);
            }
        }
    }

    private static bool Compatible(BlockPort original, BlockPort incoming)
    {
        try
        {
            return EffectScriptParameterValue.Parse(original.DefaultValue).Kind ==
                EffectScriptParameterValue.Parse(incoming.DefaultValue).Kind;
        }
        catch (EffectScriptException)
        {
            // Variable-dependent expressions can only be type-checked in their enclosing script.
            return original.NodeId == incoming.NodeId && original.Index == incoming.Index;
        }
    }

    private ImmutableArray<BlockPort> MergePorts(Guid parent, ImmutableArray<BlockPort> before, ImmutableArray<BlockPort> local,
        ImmutableArray<BlockPort> after, ImmutableArray<EffectDesignNode> children)
    {
        if (before.IsEmpty && local.IsEmpty && after.IsEmpty)
        {
            return [];
        }
        var result = ImmutableArray.CreateBuilder<BlockPort>();
        var targets = children.Walk().DistinctBy(n => n.Id).ToDictionary(n => n.Id);
        foreach (var id in after.Concat(local).Select(p => p.PortId).Distinct())
        {
            var old = before.FirstOrDefault(p => p.PortId == id);
            var ours = local.FirstOrDefault(p => p.PortId == id);
            var theirs = after.FirstOrDefault(p => p.PortId == id);
            BlockPort? selected;
            if (ours is not null && incompatibleInputs.TryGetValue(ours.NodeId, out var takeIncoming))
            {
                selected = takeIncoming ? theirs : ours;
            }
            else if (ours == old)
            {
                selected = theirs;
            }
            else if (theirs == old || ours == theirs)
            {
                selected = ours;
            }
            else if (ours is not null && theirs is not null && old is not null &&
                (ours with { Value = old.Value }) == old && ours.NodeId == theirs.NodeId && ours.Index == theirs.Index)
            {
                selected = theirs with { Value = ours.Value };
            }
            else
            {
                selected = Choose(parent, $"input-{id:N}", old?.Value ?? "", ours?.Value ?? "", theirs?.Value ?? "") ? theirs : ours;
            }
            if (selected is not null && targets.TryGetValue(selected.NodeId, out var target))
            {
                var slots = EffectDesignScript.GetExpressions(target.Text);
                if (selected.Index < slots.Length)
                {
                    selected = selected with { Value = slots[selected.Index].Text };
                }
                result.Add(selected);
            }
        }
        return result.ToImmutable();
    }

    private string MergeText(Guid id, string baseline, string local, string incoming)
    {
        if (local == baseline || local == incoming)
        {
            return incoming;
        }
        if (incoming == baseline)
        {
            return local;
        }
        var original = EffectDesignScript.GetExpressions(baseline);
        var ours = EffectDesignScript.GetExpressions(local);
        var theirs = EffectDesignScript.GetExpressions(incoming);
        if (original.Length > 0 && original.Length == ours.Length && ours.Length == theirs.Length &&
            Layout(baseline, original) == Layout(local, ours) && Layout(local, ours) == Layout(incoming, theirs))
        {
            var result = local;
            for (var i = original.Length - 1; i >= 0; i--)
            {
                if (ours[i].Text == original[i].Text || (theirs[i].Text != original[i].Text && ours[i].Text != theirs[i].Text &&
                    Choose(id, $"formula-{i}", original[i].Text, ours[i].Text, theirs[i].Text)))
                {
                    result = ours[i].Replace(result, theirs[i].Text);
                }
            }
            return result;
        }
        return Choose(id, "text", baseline, local, incoming) ? incoming : local;

        static string Layout(string text, ImmutableArray<EffectScriptFormulaSlot> slots)
        {
            foreach (var slot in slots.Reverse())
            {
                text = slot.Replace(text, "\0");
            }
            return text;
        }
    }

    private bool Choose(Guid node, string field, string baseline, string local, string incoming)
    {
        var id = StableId(node, field);
        if (choices is not null && choices.TryGetValue(id, out var takeIncoming))
        {
            return takeIncoming;
        }
        conflicts.Add(new(id, baseline, local, incoming));
        return false;
    }

    private static Guid StableId(Guid scope, string field)
    {
        var bytes = Encoding.UTF8.GetBytes(scope.ToString("N") + "/" + field);
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }

    private static string Describe(EffectDesignNode? node)
    {
        if (node is null)
        {
            return "";
        }
        return node.Text + "\n" + EffectDesignScript.ExportUnchecked(node.Children) +
            (node.Alternative.IsEmpty ? "" : "\nelse\n" + EffectDesignScript.ExportUnchecked(node.Alternative));
    }

    private static bool Same(EffectDesignNode? first, EffectDesignNode? second)
    {
        if (first is null || second is null)
        {
            return first == second;
        }
        return first.Id == second.Id && first.Kind == second.Kind && first.Text == second.Text &&
            first.HasElse == second.HasElse && first.VersionId == second.VersionId && first.Ports.SequenceEqual(second.Ports) &&
            EqualChildren(first.Children, second.Children) && EqualChildren(first.Alternative, second.Alternative);

        static bool EqualChildren(ImmutableArray<EffectDesignNode> left, ImmutableArray<EffectDesignNode> right) =>
            left.Length == right.Length && left.Zip(right).All(pair => Same(pair.First, pair.Second));
    }
}
