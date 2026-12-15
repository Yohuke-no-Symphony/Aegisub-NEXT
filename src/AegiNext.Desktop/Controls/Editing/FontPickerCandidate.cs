namespace AegiNext.Desktop.Controls;

/// <summary>Font candidates and family aliases provided by the host. The control does not read platform fonts or global services.</summary>
public sealed record FontPickerCandidate
{
    /// <summary>Copy the candidate alias to avoid the host refreshing the collection and changing the current search snapshot.</summary>
    public FontPickerCandidate(FontSelection selection, IEnumerable<string>? aliases = null)
    {
        Selection = selection;
        Aliases = Array.AsReadOnly((aliases ?? []).Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public FontSelection Selection { get; }
    public IReadOnlyList<string> Aliases { get; }
    public string DisplayName => Selection.DisplayName;

    /// <inheritdoc />
    public override string ToString() => DisplayName;
}
