namespace AegiNext.Desktop.Controls;

/// <summary>Text-based completion items; the replacement range is relative to the editor's source file.</summary>
public sealed record EffectScriptCompletion(int Start, int Length, string Insertion, string Label, string Hint);
