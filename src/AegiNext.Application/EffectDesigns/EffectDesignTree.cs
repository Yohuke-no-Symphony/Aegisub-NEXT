using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

public static class EffectDesignTree
{
    public static IEnumerable<EffectDesignNode> Walk(this ImmutableArray<EffectDesignNode> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            foreach (var child in Walk(node.Children))
            {
                yield return child;
            }
            foreach (var child in Walk(node.Alternative))
            {
                yield return child;
            }
        }
    }

    public static bool IsContainer(this EffectDesignNode node) =>
        node.Kind is "if" or "elif" or "for" or "scope" or "segment" or "group";

    public static bool IsField(this EffectDesignNode node) =>
        node.Kind is "unit" or "order" or "state" or "delay" or "stagger";

    public static DesignSlot? Locate(this ImmutableArray<EffectDesignNode> nodes, Guid id, Guid? parent = null, bool alternative = false)
    {
        for (var index = 0; index < nodes.Length; index++)
        {
            var node = nodes[index];
            if (node.Id == id)
            {
                return new(parent, alternative, index);
            }
            var found = node.Children.Locate(id, node.Id) ?? node.Alternative.Locate(id, node.Id, true);
            if (found.HasValue)
            {
                return found;
            }
        }
        return null;
    }

    public static ImmutableArray<EffectDesignNode> Branch(this ImmutableArray<EffectDesignNode> nodes, DesignSlot slot)
    {
        if (slot.Parent is not { } id)
        {
            return nodes;
        }
        var parent = nodes.Walk().First(node => node.Id == id);
        return slot.Alternative ? parent.Alternative : parent.Children;
    }

    public static ImmutableArray<EffectDesignNode> ReplaceBranch(this ImmutableArray<EffectDesignNode> nodes,
        DesignSlot slot, ImmutableArray<EffectDesignNode> branch)
    {
        if (slot.Parent is not { } parent)
        {
            return branch;
        }
        return nodes.Update(parent, item => slot.Alternative
            ? item with { Alternative = branch, HasElse = branch.Length != 0 }
            : item with { Children = branch });
    }

    public static ImmutableArray<EffectDesignNode> Update(this ImmutableArray<EffectDesignNode> nodes,
        Guid id, Func<EffectDesignNode, EffectDesignNode> edit)
    {
        for (var i = 0; i < nodes.Length; i++)
        {
            var item = nodes[i];
            if (item.Id == id)
            {
                return nodes.SetItem(i, edit(item));
            }
            var children = item.Children.Update(id, edit);
            var other = item.Alternative.Update(id, edit);
            if (children != item.Children || other != item.Alternative)
            {
                return nodes.SetItem(i, item with { Children = children, Alternative = other });
            }
        }
        return nodes;
    }

    public static ImmutableArray<EffectDesignNode> Remove(this ImmutableArray<EffectDesignNode> nodes, Guid id)
    {
        if (nodes.Locate(id) is not { } slot)
        {
            return nodes;
        }
        var branch = nodes.Branch(slot);
        return nodes.ReplaceBranch(slot, branch.RemoveAt(slot.Index));
    }

    public static bool Fits(this ImmutableArray<EffectDesignNode> nodes, DesignSlot target, EffectDesignNode node)
    {
        var level = 0;
        var cursor = target.Parent;
        while (cursor is { } id)
        {
            var parent = nodes.Walk().FirstOrDefault(n => n.Id == id);
            if (parent == null || !parent.IsContainer() || id == node.Id ||
                (target.Parent == id && target.Alternative && parent.Kind is not ("if" or "elif")))
            {
                return false;
            }
            if (level == 0)
            {
                level = parent.Kind switch { "segment" => 2, "scope" => 1, _ => 0 };
            }
            cursor = nodes.Locate(id)?.Parent;
        }
        var branch = nodes.Branch(target);
        if (target.Index < 0 || target.Index > branch.Length || node.Kind is "effect" or "short-clip" or "elif" ||
            (branch.Length > 0 && branch[0].Kind == "elif"))
        {
            return false;
        }
        if (node.Kind == "var")
        {
            return target.Parent == null && target.Index > 0 &&
                branch.Take(target.Index).All(n => n.Kind is "effect" or "short-clip" or "var");
        }
        if (target.Parent == null && branch.Skip(target.Index).Any(n => n.Kind is "effect" or "var" or "short-clip"))
        {
            return false;
        }
        if (node.IsField())
        {
            return level == 1 && !branch.Any(n => n.Kind == node.Kind && n.Id != node.Id) &&
                branch.Take(target.Index).All(n => n.IsField());
        }
        if (branch.Skip(target.Index).Any(n => n.IsField()))
        {
            return false;
        }
        return Compatible(node, level);
    }

    private static bool Compatible(EffectDesignNode node, int level) => node.Kind switch
    {
        "scope" => level == 0,
        "segment" => level == 1,
        "at" => level == 2,
        "if" or "elif" or "for" or "group" =>
            node.Children.All(n => Compatible(n, level)) && node.Alternative.All(n => Compatible(n, level)),
        _ => level == 1 && node.IsField()
    };

    public static ImmutableArray<EffectDesignNode> Place(this ImmutableArray<EffectDesignNode> nodes,
        DesignSlot target, EffectDesignNode item)
    {
        if (!nodes.Fits(target, item))
        {
            return nodes;
        }
        if (nodes.Locate(item.Id) is { } previous)
        {
            if (target.Parent == previous.Parent && target.Alternative == previous.Alternative)
            {
                if (target.Index > previous.Index)
                {
                    target = target with { Index = target.Index - 1 };
                }
                if (target.Index == previous.Index)
                {
                    return nodes;
                }
            }
            nodes = nodes.Remove(item.Id);
        }
        return nodes.ReplaceBranch(target, nodes.Branch(target).Insert(target.Index, item));
    }
}
