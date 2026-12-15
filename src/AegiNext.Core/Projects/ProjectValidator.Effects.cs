using AegiNext.Core.Effects;

namespace AegiNext.Core.Projects;

public static partial class ProjectValidator
{
    private static void Effects(ProjectLayer layer, SubtitleLine? subtitle, HashSet<Guid> identities)
    {
        Require(!layer.Effects.IsDefault && layer.Effects.Length <= 128, "The collection of clip effects is invalid or contains more than 128 elements.");
        var (minimum, maximum) = Editing.LayerAnimationTiming.GetRange(layer);
        foreach (var instance in layer.Effects)
        {
            NotNull(instance, "The effect instance cannot be null.");
            Require(instance.Id != Guid.Empty && identities.Add(instance.Id) &&
                identities.Count <= 10000, "The effect identifiers are empty, duplicate, or the total number exceeds 10,000.");
            Require(!string.IsNullOrWhiteSpace(instance.Name) && instance.Name.Length <= 128 &&
                !instance.Name.Any(char.IsControl), "The name of the effect instance must be a valid text that does not exceed 128 characters.");
            ValidateText(instance.Name);
            NotNull(instance.Source, "The effect instance lacks a script.");
            NotNull(instance.Parameters, "The effect instance is missing parameters.");
            ValidateText(instance.Source);
            Require(instance.Start < instance.End && instance.Start >= minimum && instance.End <= maximum,
                "The effect instance interval must lie within the clip content time range.");
            if (instance.TargetContext is { } context)
            {
                SubtitleAnimationTargetValidation.ValidateIdentity(context);
                Require(!context.NodeId.HasValue, "An effect instance context cannot store a mask node target.");
                Require(context.TextRangeId is null && context.State == SubtitleAnimationState.NORMAL || subtitle is not null,
                    "The text range and visual state effects require a subtitle clip.");
                Require(context.TextRangeId is null || subtitle!.AnimationRanges.Any(range => range.Id == context.TextRangeId),
                    "The text range referenced by the effect instance does not exist.");
            }
            try
            {
                var script = EffectScriptParser.Parse(instance.Source);
                _ = EffectScriptParameterBinder.Bind(script, instance.Parameters);
            }
            catch (EffectScriptException error)
            {
                throw new InvalidDataException("The script or parameters for the effect is invalid.", error);
            }
        }
    }
}
