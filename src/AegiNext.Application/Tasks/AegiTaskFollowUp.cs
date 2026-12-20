namespace AegiNext.Application.Tasks;

internal sealed record AegiTaskFollowUp(AegiTask Task, AegiTaskDefinition Definition, AegiTaskScopeState? Scope,
    Action<AegiTaskHandle?>? Submitted);
