namespace AegiNext.Core.Projects;

public static partial class ProjectValidator
{
    private const int MAXIMUM_EFFECT_ROW_IDENTITIES = 100000;

    private static void EffectRowOrder(ProjectLayer layer)
    {
        Require(!layer.EffectRowOrder.IsDefault && layer.EffectRowOrder.Length <= MAXIMUM_EFFECT_ROW_IDENTITIES,
            "The order of the effect stack is invalid or exceeds the identity budget.");
        if (layer.EffectRowOrder.IsEmpty)
        {
            return;
        }
        var identities = new HashSet<TimelineEffectRowIdentity>();
        foreach (var identity in layer.EffectRowOrder)
        {
            Require(identity is not null && identities.Add(identity), "The order of the effect stack contains empty identities or duplicate identities.");
            identity.Validate();
        }
    }
}
