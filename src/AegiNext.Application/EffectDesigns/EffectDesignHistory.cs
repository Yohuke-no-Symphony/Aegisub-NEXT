namespace AegiNext.Application.EffectDesigns;

public sealed class EffectDesignHistory(EffectDesignDocument document)
{
    private readonly Stack<EffectDesignDocument> past = new();
    private readonly Stack<EffectDesignDocument> future = new();
    private string? typing;

    public EffectDesignDocument Current { get; private set; } = document;
    public bool CanUndo => past.Count != 0;
    public bool CanRedo => future.Count != 0;

    public void EndInput() => typing = null;

    public void Edit(EffectDesignDocument next, string? field = null)
    {
        if (Current == next)
        {
            return;
        }
        if (field == null || field != typing)
        {
            past.Push(Current);
        }
        future.Clear();
        Current = next;
        typing = field;
    }

    public void SetView(Guid? selected, System.Collections.Immutable.ImmutableArray<Guid> collapsed)
    {
        Current = Current with { SelectedId = selected, Collapsed = collapsed };
    }

    public void Saved(EffectDesignDocument saved)
    {
        if (saved.WorkId != Current.WorkId)
        {
            throw new InvalidOperationException("Wrong document receipt.");
        }
        Current = WithReceipt(Current, saved);
    }

    public bool Undo() => Restore(past, future);
    public bool Redo() => Restore(future, past);

    private bool Restore(Stack<EffectDesignDocument> source, Stack<EffectDesignDocument> destination)
    {
        if (!source.TryPop(out var snapshot))
        {
            return false;
        }
        destination.Push(Current);
        typing = null;
        Current = WithReceipt(snapshot, Current) with { Collapsed = Current.Collapsed };
        return true;
    }

    private static EffectDesignDocument WithReceipt(EffectDesignDocument doc, EffectDesignDocument saved) =>
        doc with
        {
            Revision = saved.Revision,
            PresetId = saved.PresetId,
            PublishedSource = saved.PublishedSource,
            PublishedName = saved.PublishedName
        };
}
