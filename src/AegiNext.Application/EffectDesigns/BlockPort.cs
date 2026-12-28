namespace AegiNext.Application.EffectDesigns;

public sealed record BlockPort
{
    public string Name { get; init; } = "";

    public string DefaultValue { get; init; } = "";

    public Guid NodeId { get; init; }

    public int Index { get; init; }
}
