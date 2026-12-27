using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignMergeTests
{
    [Fact]
    public void LocalHeightAndNewRotationSurviveWhileOnlyConflictingDelayNeedsAChoice()
    {
        var height = new EffectDesignNode { Kind = "at", Text = "at 0 position offset(0, -20)" };
        var hold = new EffectDesignNode { Kind = "segment", Text = "segment hold fixed 80ms" };
        var rotation = new EffectDesignNode { Kind = "at", Text = "at 1 rotation 15" };
        var original = new BlockVersion { Name = "果冻", Nodes = [height, hold] };
        var incoming = original with
        {
            VersionId = Guid.NewGuid(),
            Version = "1.1",
            Nodes = [height, hold with { Text = "segment hold fixed 50ms" }, rotation]
        };
        var local = EffectDesignBlocks.Instantiate(original);
        local = local with
        {
            Children =
            [
                local.Children[0] with { Text = "at 0 position offset(0, -30)" },
                local.Children[1] with { Text = "segment hold fixed 120ms" }
            ]
        };
        var preview = EffectDesignMerge.Preview(original, local, incoming);
        var conflict = Assert.Single(preview.Conflicts);
        Assert.Equal("80ms", conflict.Original);
        Assert.Equal("120ms", conflict.Local);
        Assert.Equal("50ms", conflict.Incoming);
        Assert.Equal(local.Children[1].Text, preview.Node.Children[1].Text);
        var resolved = EffectDesignMerge.Preview(original, local, incoming, new Dictionary<Guid, bool> { [conflict.Id] = true });
        Assert.Empty(resolved.Conflicts);
        Assert.Equal(local.Id, resolved.Node.Id);
        Assert.Equal(incoming.VersionId, resolved.Node.VersionId);
        Assert.Equal(local.Children[0].Text, resolved.Node.Children[0].Text);
        Assert.Equal(incoming.Nodes[1].Text, resolved.Node.Children[1].Text);
        Assert.Equal(rotation.Text, resolved.Node.Children[2].Text);
        Assert.Equal(preview.Node.Children[2].Id, resolved.Node.Children[2].Id);
        Assert.Same(resolved.Node, EffectDesignMerge.Preview(incoming, resolved.Node, incoming).Node);
    }

    [Fact]
    public void SeparateEditsOnOneLineKeepTheMaterializedInputAndTheUpdatedPortName()
    {
        var height = new EffectDesignNode { Kind = "at", Text = "at 0 position offset(10, 20)" };
        var port = new BlockPort { Name = "Height", NodeId = height.Id, Index = 2, DefaultValue = "20", Value = "20" };
        var original = new BlockVersion { Name = "Move", Nodes = [height], Ports = [port] };
        var local = EffectDesignBlocks.Instantiate(original);
        local = local with
        {
            Children = [local.Children[0] with { Text = "at 0 position offset(10, 30)" }],
            Ports = [local.Ports[0] with { Value = "30" }]
        };
        var next = original with
        {
            VersionId = Guid.NewGuid(),
            Nodes = [height with { Text = "at 0 position offset(15, 20)" }],
            Ports = [port with { Name = "Y" }]
        };
        var preview = EffectDesignMerge.Preview(original, local, next);
        Assert.Empty(preview.Conflicts);
        Assert.Equal("at 0 position offset(15, 30)", preview.Node.Children[0].Text);
        var input = Assert.Single(preview.Node.Ports);
        Assert.Equal("Y", input.Name);
        Assert.Equal("30", input.Value);
        Assert.Equal(preview.Node.Children[0].Id, input.NodeId);
    }

    [Fact]
    public void OpposingOrdersAndDeleteVersusEditRequireExplicitChoices()
    {
        var a = new EffectDesignNode { Kind = "at", Text = "at 0 opacity 0" };
        var b = new EffectDesignNode { Kind = "at", Text = "at 0.5 opacity 0.5" };
        var c = new EffectDesignNode { Kind = "at", Text = "at 1 opacity 1" };
        var original = new BlockVersion { Name = "Fade", Nodes = [a, b, c] };
        var local = EffectDesignBlocks.Instantiate(original);
        var next = original with { VersionId = Guid.NewGuid(), Nodes = [b, c, a] };
        var order = EffectDesignMerge.Preview(original, local with { Children = [local.Children[2], local.Children[0], local.Children[1]] }, next);
        Assert.Single(order.Conflicts);

        var deletion = next with { Nodes = [a, c] };
        var edit = local with { Children = local.Children.SetItem(1, local.Children[1] with { Text = "at 0.7 opacity 0.5" }) };
        var preview = EffectDesignMerge.Preview(original, edit, deletion);
        var conflict = Assert.Single(preview.Conflicts);
        Assert.Equal(3, preview.Node.Children.Length);
        var choice = new Dictionary<Guid, bool> { [conflict.Id] = true };
        Assert.Equal(2, EffectDesignMerge.Preview(original, edit, deletion, choice).Node.Children.Length);
    }

    [Fact]
    public void ExplicitArgumentSurvivesChangedDefaultWithoutAFormulaConflict()
    {
        var original = EffectDesignPortsTests.Height();
        var local = EffectDesignBlocks.Instantiate(original);
        var changed = EffectDesignPorts.Change(local, local.Ports[0], "30");
        var defaults = EffectDesignPorts.Defaults(changed with { Ports = [changed.Ports[0] with { DefaultValue = "25" }] });
        var incoming = EffectDesignBlocks.CreateVersion(defaults, original, "1.1");
        var preview = EffectDesignMerge.Preview(original, changed, incoming);
        Assert.Empty(preview.Conflicts);
        Assert.Equal("30", preview.Node.Ports[0].Value);
        Assert.Equal("25", preview.Node.Ports[0].DefaultValue);
        Assert.Equal("at 0 position offset(0, 30)", preview.Node.Children[0].Text);
        var unchanged = EffectDesignMerge.Preview(original, local, incoming);
        Assert.Empty(unchanged.Conflicts);
        Assert.Equal("at 0 position offset(0, 25)", unchanged.Node.Children[0].Text);
    }

    [Theory]
    [InlineData("type")]
    [InlineData("input")]
    [InlineData("node")]
    public void IncompatibleOrRemovedInputIsOneChoiceThatControlsBothBindingAndText(string change)
    {
        var original = EffectDesignPortsTests.Height();
        var local = EffectDesignBlocks.Instantiate(original);
        var changed = EffectDesignPorts.Change(local, local.Ports[0], "30");
        var incoming = original with
        {
            VersionId = Guid.NewGuid(),
            Version = "1.1",
            Nodes = change switch
            {
                "node" => [],
                "type" => [original.Nodes[0] with { Kind = "delay", Text = "delay 25ms" }],
                _ => original.Nodes
            },
            Ports = change == "type" ? [original.Ports[0] with { Index = 0, Value = "25ms", DefaultValue = "25ms" }] : []
        };
        var conflict = Assert.Single(EffectDesignMerge.Preview(original, changed, incoming).Conflicts);
        var keep = EffectDesignMerge.Preview(original, changed, incoming, new Dictionary<Guid, bool> { [conflict.Id] = false });
        Assert.Empty(keep.Conflicts);
        Assert.Equal("30", Assert.Single(keep.Node.Ports).Value);
        Assert.Equal("at 0 position offset(0, 30)", keep.Node.Children[0].Text);
        var accept = EffectDesignMerge.Preview(original, changed, incoming, new Dictionary<Guid, bool> { [conflict.Id] = true });
        Assert.Empty(accept.Conflicts);
        Assert.Equal(incoming.Ports.Select(p => p.Value), accept.Node.Ports.Select(p => p.Value));
        Assert.Equal(incoming.Nodes.Select(n => n.Text), accept.Node.Children.Select(n => n.Text));
    }

    [Fact]
    public void RepeatedNestedDefinitionEditsRemainScopedWhenTheOtherInstanceMoves()
    {
        var inner = EffectDesignPortsTests.Height();
        var first = EffectDesignBlocks.Instantiate(inner);
        var second = EffectDesignBlocks.Instantiate(inner);
        var original = new BlockVersion { Name = "Double", Nodes = [first, second] };
        var local = EffectDesignBlocks.Instantiate(original);
        var secondEdited = EffectDesignPorts.Change(local.Children[1], local.Children[1].Ports[0], "30");
        local = local with { Children = [secondEdited, local.Children[0]] };
        var incoming = original with
        {
            VersionId = Guid.NewGuid(),
            Version = "1.1",
            Nodes = [EffectDesignPorts.Change(first, first.Ports[0], "25"), second]
        };
        var preview = EffectDesignMerge.Preview(original, local, incoming);
        Assert.Empty(preview.Conflicts);
        Assert.Equal(2, preview.Node.Children.Length);
        Assert.Equal(secondEdited.Id, preview.Node.Children[0].Id);
        Assert.Equal("at 0 position offset(0, 30)", Assert.Single(preview.Node.Children[0].Children).Text);
        Assert.Equal("at 0 position offset(0, 25)", Assert.Single(preview.Node.Children[1].Children).Text);
        Assert.Equal(local.Children[1].Children[0].Id, preview.Node.Children[1].Children[0].Id);
        var created = EffectDesignBlocks.CreateVersion(local, original, "1.2");
        Assert.Equal(second.Children[0].Id, created.Nodes[0].Children[0].Id);
        Assert.Equal(first.Children[0].Id, created.Nodes[1].Children[0].Id);
    }
}
