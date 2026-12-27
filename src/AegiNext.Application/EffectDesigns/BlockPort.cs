
namespace AegiNext.Application.EffectDesigns;

public sealed record BlockPort
{
    public Guid PortId { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = "";

    public string DefaultValue { get; init; } = "";

    public string Value { get; init; } = "";

    public Guid NodeId { get; init; }

    public int Index { get; init; }
}
