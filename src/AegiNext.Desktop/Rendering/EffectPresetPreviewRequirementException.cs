namespace AegiNext.Desktop.Rendering;

internal sealed class EffectPresetPreviewRequirementException : Exception
{
    /// <summary>The semantic dependencies and original script positions that cannot be provided using a uniform set of examples are handed over to the interface layer for localization.</summary>
    public EffectPresetPreviewRequirementException(EffectPresetPreviewRequirement requirement, int line, int column)
        : base("The standard preview sample has no motion path; the effect requires an existing path.")
    {
        Requirement = requirement;
        Line = line;
        Column = column;
    }

    public EffectPresetPreviewRequirement Requirement { get; }
    public int Line { get; }
    public int Column { get; }
}
