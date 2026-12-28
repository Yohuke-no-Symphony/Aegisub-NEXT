using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignBlockTests
{
    [Fact]
    public void CopiesRemapNestedInputsAndAlternativesIndependently()
    {
        var inner = EffectDesignBlocks.Instantiate(EffectDesignPortsTests.Height() with { Color = "#18736D" });
        var other = EffectDesignBlocks.Instantiate(EffectDesignPortsTests.Height());
        var branch = new EffectDesignNode
        {
            Kind = "if",
            Text = "if clip.hasKaraoke",
            Children = [inner],
            HasElse = true,
            Alternative = [other]
        };
        var block = new EffectBlock
        {
            Name = "Lift",
            Color = "#6051AB",
            Nodes = [branch],
            Ports = [new() { Name = "Fallback height", NodeId = other.Children[0].Id, Index = 2, DefaultValue = "20" }]
        };

        var first = EffectDesignBlocks.Instantiate(block);
        var second = EffectDesignBlocks.Instantiate(block);
        Assert.Equal(block.Color, first.Color);
        Assert.Equal(inner.Color, first.Children[0].Children[0].Color);
        var targets = first.Children.Walk().Select(n => n.Id).ToHashSet();
        Assert.DoesNotContain(block.Nodes.Walk(), node => targets.Contains(node.Id));
        Assert.DoesNotContain(second.Children.Walk(), node => targets.Contains(node.Id));
        var fallback = Assert.Single(first.Children[0].Alternative);
        Assert.Equal(fallback.Children[0].Id, Assert.Single(first.Ports).NodeId);
        Assert.Equal(fallback.Children[0].Id, Assert.Single(fallback.Ports).NodeId);

        var changed = EffectDesignPorts.Change(first, first.Ports[0], "45");
        Assert.Equal("at 0 position offset(0, 45)", changed.Children[0].Alternative[0].Children[0].Text);
        Assert.Equal("at 0 position offset(0, 20)", changed.Children[0].Children[0].Children[0].Text);
        Assert.Equal("at 0 position offset(0, 20)", second.Children[0].Alternative[0].Children[0].Text);
        Assert.Equal("at 0 position offset(0, 20)", other.Children[0].Text);
    }

    [Fact]
    public void RejectsMissingDuplicateAndOutOfScopeInputBindings()
    {
        var block = EffectDesignPortsTests.Height();
        var port = Assert.Single(block.Ports);
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with { Ports = default }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with { Ports = [port with { Index = 99 }] }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with
        {
            Ports = [port, port with { Name = "Duplicate" }]
        }));
        var nested = EffectDesignBlocks.Instantiate(block) with { Ports = [port] };
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with
        {
            Nodes = [block.Nodes[0], nested]
        }));
    }

    [Fact]
    public void RejectsMalformedOrExcessiveTreesBeforeInsertingThem()
    {
        var block = EffectDesignPortsTests.Height() with { Ports = [] };
        var node = Assert.Single(block.Nodes);
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with { Id = Guid.Empty }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with { Nodes = [] }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with { Nodes = [node, node] }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with
        {
            Nodes = [node with { Text = "at 1 opacity 0\nend" }]
        }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with
        {
            Nodes = [node with { Children = [node with { Id = Guid.NewGuid() }] }]
        }));
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Validate(block with
        {
            Nodes = [new() { Kind = "scope", Text = "scope letters current", Children = [node] }]
        }));
        for (var i = 0; i < 64; i++)
        {
            node = new() { Kind = "group", Text = "Nested", Children = [node] };
        }
        Assert.Throws<InvalidDataException>(() => EffectDesignBlocks.Instantiate(block with { Nodes = [node] }));
    }
}
