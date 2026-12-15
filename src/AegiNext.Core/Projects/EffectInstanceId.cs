namespace AegiNext.Core.Projects;

/// <summary>Identify an adjustable effect by its associated clip and instance stable identifier.</summary>
public sealed record EffectInstanceId(Guid LayerId, Guid InstanceId);
