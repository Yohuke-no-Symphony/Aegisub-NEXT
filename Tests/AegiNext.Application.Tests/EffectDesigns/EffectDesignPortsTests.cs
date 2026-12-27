using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignPortsTests
{
    [Fact]
    public void ApplyMaterializesAChangedInputAndDefaultsCreateAnIndependentDefinition()
    {
        var original = Height();
        var local = EffectDesignBlocks.Instantiate(original);
        var changed = EffectDesignPorts.Change(local, local.Ports[0], "30");
        Assert.Equal("at 0 position offset(0, 30)", changed.Children[0].Text);
        Assert.Equal("30", changed.Ports[0].Value);
        Assert.Equal("20", changed.Ports[0].DefaultValue);
        Assert.True(EffectDesignPorts.IsModified(changed, original));
        Assert.False(EffectDesignPorts.IsModified(local, original));
        Assert.Equal("at 0 position offset(0, 20)", local.Children[0].Text);

        var defaults = EffectDesignPorts.Defaults(changed with { Ports = [changed.Ports[0] with { DefaultValue = "25" }] });
        var definition = EffectDesignBlocks.CreateVersion(defaults, original, "1.1");
        Assert.Equal("at 0 position offset(0, 25)", definition.Nodes[0].Text);
        Assert.Equal("25", definition.Ports[0].Value);
        Assert.Equal(original.Ports[0].PortId, definition.Ports[0].PortId);
        Assert.Equal("at 0 position offset(0, 30)", changed.Children[0].Text);
        Assert.Equal("at 0 position offset(0, 20)", original.Nodes[0].Text);
    }

    [Fact]
    public void RemovedBindingsOrMultipleExpressionsNeverModifyTheOriginalGroup()
    {
        var group = EffectDesignBlocks.Instantiate(Height());
        Assert.Throws<InvalidOperationException>(() =>
            EffectDesignPorts.Change(group with { Children = [] }, group.Ports[0], "30"));
        Assert.Throws<InvalidOperationException>(() =>
            EffectDesignPorts.Change(group, group.Ports[0] with { Index = 20 }, "30"));
        Assert.Throws<EffectScriptException>(() => EffectDesignPorts.Change(group, group.Ports[0], "30, 40"));
        Assert.Equal("at 0 position offset(0, 20)", group.Children[0].Text);
    }

    internal static BlockVersion Height()
    {
        var node = new EffectDesignNode { Kind = "at", Text = "at 0 position offset(0, 20)" };
        var input = new BlockPort { Name = "Height", NodeId = node.Id, Index = 2, DefaultValue = "20", Value = "20" };
        return new() { Name = "Move", Nodes = [node], Ports = [input] };
    }
}
