namespace AegiNext.Core.Effects;

/// <summary>The script includes a description of the base contour and the sequence number of each node. When compiled into the target clip, these values are resolved into stable node identifiers.</summary>
public readonly record struct EffectScriptNodeSelector(int ContourNumber, int NodeNumber);
