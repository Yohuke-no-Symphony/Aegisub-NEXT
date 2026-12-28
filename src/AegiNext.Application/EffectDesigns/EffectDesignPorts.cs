using AegiNext.Core.Effects;

namespace AegiNext.Application.EffectDesigns;

public static class EffectDesignPorts
{
    public static EffectDesignNode Change(EffectDesignNode group, BlockPort port, string value)
    {
        if (!group.Ports.Contains(port) || !group.Children.Walk().Any(n => n.Id == port.NodeId))
        {
            throw new InvalidOperationException("This block input is no longer connected.");
        }
        var children = group.Children.Update(port.NodeId, n =>
        {
            var slots = EffectDesignScript.GetExpressions(n.Text);
            if ((uint)port.Index >= (uint)slots.Length)
            {
                throw new InvalidOperationException("The input expression has been removed.");
            }
            var text = slots[port.Index].Replace(n.Text, value);
            var changed = EffectDesignScript.GetExpressions(text);
            if (changed.Length != slots.Length || changed[port.Index].Text != value.Trim())
            {
                throw new EffectScriptException("Expected a single expression.");
            }
            return n with { Text = text };
        });
        return group with { Children = children };
    }

    public static EffectDesignNode Defaults(EffectDesignNode group)
    {
        foreach (var port in group.Ports)
        {
            group = Change(group, port, port.DefaultValue);
        }
        return group;
    }
}
