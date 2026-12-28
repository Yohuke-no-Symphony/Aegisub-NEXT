using System.Collections.Immutable;
using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

/// <summary>Validates reusable blocks and inserts independent copies into a design.</summary>
public static class EffectDesignBlocks
{
    private const int MAXIMUM_NODES = 8192;
    private const int MAXIMUM_PORTS = 1024;
    private const int MAXIMUM_DEPTH = 32;

    /// <summary>Checks structure and bindings without evaluating expressions in an unrelated script context.</summary>
    public static void Validate(EffectBlock block)
    {
        if (block is null || block.Id == Guid.Empty || !ValidName(block.Name) || !ValidColor(block.Color) ||
            block.Nodes.IsDefaultOrEmpty)
        {
            throw new InvalidDataException("Invalid effect block.");
        }

        var seen = new HashSet<Guid>();
        var slotCounts = new Dictionary<Guid, int>();
        var remainingPorts = MAXIMUM_PORTS;
        var remainingText = EffectScriptParser.MAXIMUM_SOURCE_CHARACTERS;
        _ = Visit(block.Nodes, 1, null);
        ValidatePorts(block.Nodes, block.Ports);

        int? Visit(ImmutableArray<EffectDesignNode> nodes, int depth, int? level, bool allowElif = false)
        {
            if (nodes.IsDefault || depth > MAXIMUM_DEPTH && !nodes.IsEmpty || nodes.Length > MAXIMUM_NODES - seen.Count)
            {
                throw new InvalidDataException("Invalid or oversized effect block tree.");
            }
            foreach (var node in nodes)
            {
                if (node is null || node.Id == Guid.Empty || !seen.Add(node.Id) || seen.Count > MAXIMUM_NODES ||
                    node.Children.IsDefault || node.Alternative.IsDefault || node.Ports.IsDefault ||
                    string.IsNullOrWhiteSpace(node.Text) || (remainingText -= node.Text.Length) < 0 ||
                    node.Text.AsSpan().ContainsAny('\r', '\n', '\0') || !ValidColor(node.Color))
                {
                    throw new InvalidDataException("Invalid or duplicate block node.");
                }

                var branch = node.Kind is "if" or "elif";
                var group = node.Kind == "group";
                if (!branch && (node.HasElse || !node.Alternative.IsEmpty) ||
                    !node.IsContainer() && !node.Children.IsEmpty ||
                    node.Kind == "elif" && (!allowElif || nodes.Length != 1) ||
                    group && node.Children.IsEmpty ||
                    !group && (!node.Ports.IsEmpty || !node.Text.TrimStart().StartsWith(node.Kind + " ", StringComparison.Ordinal)))
                {
                    throw new InvalidDataException("Invalid block directive or branch.");
                }

                var required = node.Kind switch
                {
                    "scope" => 0,
                    "segment" or "unit" or "order" or "state" or "delay" or "stagger" => 1,
                    "at" => 2,
                    "if" or "elif" or "for" or "group" => level,
                    _ => throw new InvalidDataException("Unsupported block directive.")
                };
                if (level.HasValue && required != level)
                {
                    throw new InvalidDataException("Incompatible statements in an effect block.");
                }
                level = required;
                if (node.Kind is "scope" or "segment")
                {
                    _ = Visit(node.Children, depth + 1, node.Kind == "scope" ? 1 : 2);
                }
                else if (node.IsContainer())
                {
                    level = Visit(node.Children, depth + 1, level);
                    level = Visit(node.Alternative, depth + 1, level, !node.HasElse);
                }
                if (group)
                {
                    ValidatePorts(node.Children, node.Ports);
                }
            }
            return level;
        }

        void ValidatePorts(ImmutableArray<EffectDesignNode> nodes, ImmutableArray<BlockPort> ports)
        {
            if (ports.IsDefault || (remainingPorts -= ports.Length) < 0)
            {
                throw new InvalidDataException("Invalid or oversized block input list.");
            }
            if (ports.IsEmpty)
            {
                return;
            }
            var targets = nodes.Walk().ToDictionary(n => n.Id);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var bindings = new HashSet<(Guid, int)>();
            foreach (var port in ports)
            {
                if (port is null || !ValidName(port.Name) || !names.Add(port.Name) ||
                    port.DefaultValue is null || port.DefaultValue.AsSpan().ContainsAny('\r', '\n', '\0') ||
                    !targets.TryGetValue(port.NodeId, out var target) || target.Kind == "group" ||
                    !bindings.Add((port.NodeId, port.Index)))
                {
                    throw new InvalidDataException("Invalid, duplicate or unbound block input.");
                }
                if (!slotCounts.TryGetValue(port.NodeId, out var count))
                {
                    count = EffectDesignScript.GetExpressions(target.Text).Length;
                    slotCounts.Add(port.NodeId, count);
                }
                if ((uint)port.Index >= (uint)count)
                {
                    throw new InvalidDataException("Missing block input expression.");
                }
            }
        }
    }

    private static bool ValidName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 128 && !name.Any(char.IsControl);

    private static bool ValidColor(string color) =>
        color is "" || color is { Length: 7 } && color[0] == '#' && color[1..].All(char.IsAsciiHexDigit);

    /// <summary>Copies every node and reconnects inputs to the corresponding copies, including nested groups.</summary>
    public static EffectDesignNode Instantiate(EffectBlock block)
    {
        Validate(block);
        var ids = block.Nodes.Walk().ToDictionary(n => n.Id, _ => Guid.NewGuid());
        return new()
        {
            Kind = "group",
            Text = block.Name,
            Color = block.Color,
            Children = CopyNodes(block.Nodes),
            Ports = CopyPorts(block.Ports)
        };

        ImmutableArray<EffectDesignNode> CopyNodes(ImmutableArray<EffectDesignNode> nodes) =>
            [.. nodes.Select(n => n with
            {
                Id = ids[n.Id],
                Children = CopyNodes(n.Children),
                Alternative = CopyNodes(n.Alternative),
                Ports = CopyPorts(n.Ports)
            })];

        ImmutableArray<BlockPort> CopyPorts(ImmutableArray<BlockPort> ports) =>
            [.. ports.Select(p => p with { NodeId = ids[p.NodeId] })];
    }
}
