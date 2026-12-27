namespace AegiNext.Application.EffectDesigns;

public readonly record struct DesignSlot(Guid? Parent, bool Alternative, int Index);
