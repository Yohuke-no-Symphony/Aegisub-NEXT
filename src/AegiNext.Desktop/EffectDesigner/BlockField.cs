namespace AegiNext.Desktop.EffectDesigner;

internal sealed record BlockField(
    string Key,
    string Label,
    string Value,
    string[] Options,
    Func<string, string> Display,
    Func<string, string> Replace)
{
    public string? Component { get; init; }
    public bool HasCustomOption => Options is [.., ""];
}
