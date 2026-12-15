using AegiNext.Core.Effects;
using AegiNext.Core.Projects;

namespace AegiNext.Core.Editing;

/// <summary>Grapheme-based text style operations performed in a unified stack order; each grapheme retains its own upstream rich text style.</summary>
public sealed record EffectStyleOperation(AnimationTrackTarget Target, int Utf16Start, int Utf16Length,
    AnimationValue Multiplier, AnimationValue Offset, Guid? InstanceId, int Line, int Column)
{
    public double NativeToCanvasScale { get; init; } = 1;
    public bool IsNativeAssignment => InstanceId is null;

    /// <summary>Apply the sampled affine values to the current properties at the upstream end, and verify that the final property range is within the desired limits.</summary>
    public AnimationValue Apply(AnimationValue input)
    {
        if (IsNativeAssignment)
        {
            return Offset;
        }
        var nativeInput = SubtitleStyleScaling.ScaleDimensions(Target.Property, input, 1 / NativeToCanvasScale);
        var nativeOffset = SubtitleStyleScaling.ScaleDimensions(Target.Property, Offset, 1 / NativeToCanvasScale);
        var result = EffectValueEvaluation.Apply(nativeInput, Multiplier, nativeOffset, Target.Property, InstanceId!.Value, Line, Column);
        return SubtitleStyleScaling.ScaleDimensions(Target.Property, result, NativeToCanvasScale);
    }
}
