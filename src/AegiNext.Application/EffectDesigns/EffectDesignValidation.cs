using System.Collections.Immutable;

namespace AegiNext.Application.EffectDesigns;

internal static class EffectDesignValidation
{
    internal static void Validate(EffectDesignDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.SchemaVersion != 1 || document.WorkId == Guid.Empty || document.Name is null ||
            document.Collapsed.IsDefault || document.Drafts is null || document.Drafts.Any(p => p.Key == Guid.Empty || p.Value is null) ||
            document.PresetId == Guid.Empty || document.PresetId.HasValue != (document.PublishedName is not null) ||
            document.PresetId.HasValue != (document.PublishedSource is not null))
        {
            throw new InvalidDataException("Invalid effect design identity, format version or publication record.");
        }

        // Incomplete expressions and unbound slots are valid drafts. Check execution readiness separately.
        ValidateNodes(document.Nodes);
        ValidateVersions(document.Versions);
    }

    internal static void ValidateVersions(ImmutableArray<BlockVersion> versions)
    {
        if (versions.IsDefault)
        {
            throw new InvalidDataException("Missing block definitions.");
        }
        var ids = new HashSet<Guid>();
        foreach (var version in versions)
        {
            if (version is null || version.VersionId == Guid.Empty || !ids.Add(version.VersionId) ||
                version.BlockId == Guid.Empty || version.BranchId == Guid.Empty ||
                string.IsNullOrWhiteSpace(version.Version) || string.IsNullOrWhiteSpace(version.Name) || version.Color is null)
            {
                throw new InvalidDataException("Invalid or duplicate block definition.");
            }
            ValidateNodes(version.Nodes);
            ValidatePorts(version.Ports);
        }
    }

    private static void ValidateNodes(ImmutableArray<EffectDesignNode> nodes)
    {
        var seen = new HashSet<Guid>();
        var remaining = new Stack<ImmutableArray<EffectDesignNode>>();
        remaining.Push(nodes);
        while (remaining.TryPop(out var list))
        {
            if (list.IsDefault)
            {
                throw new InvalidDataException("Missing effect design node list.");
            }
            foreach (var node in list)
            {
                if (node is null || node.Id == Guid.Empty || !seen.Add(node.Id) || string.IsNullOrWhiteSpace(node.Kind) ||
                    node.Text is null || node.OriginId == Guid.Empty || node.VersionId == Guid.Empty ||
                    (node.VersionId.HasValue && node.Kind != "group"))
                {
                    throw new InvalidDataException("Invalid or duplicate effect design node.");
                }
                ValidatePorts(node.Ports);
                remaining.Push(node.Children);
                remaining.Push(node.Alternative);
            }
        }
    }

    private static void ValidatePorts(ImmutableArray<BlockPort> ports)
    {
        if (ports.IsDefault)
        {
            throw new InvalidDataException("Missing block inputs.");
        }
        var ids = new HashSet<Guid>();
        foreach (var port in ports)
        {
            if (port is null || port.PortId == Guid.Empty || !ids.Add(port.PortId) || port.NodeId == Guid.Empty ||
                port.Index < 0 || port.Name is null || port.DefaultValue is null || port.Value is null)
            {
                throw new InvalidDataException("Invalid or duplicate block input.");
            }
        }
    }
}
