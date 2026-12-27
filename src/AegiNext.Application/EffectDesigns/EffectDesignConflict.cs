namespace AegiNext.Application.EffectDesigns;

public sealed record EffectDesignConflict(Guid Id, string Original, string Local, string Incoming);
