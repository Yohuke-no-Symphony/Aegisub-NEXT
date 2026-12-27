using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;
using AegiNext.Core.Effects;
using AegiNext.Desktop.I18n;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AegiNext.Desktop.EffectDesigner;

internal sealed class EffectDesignerSession : ObservableObject
{
    private EffectDesignHistory history;
    private readonly SemaphoreSlim writing = new(1, 1);
    private long revision;
    private long saved;
    private string? error;
    private string? commandStatus;
    private bool saving;
    private Guid? problem;

    internal EffectDesignerSession(EffectDesignStore store, EffectDesignDocument document)
    {
        Store = store;
        history = new(document);
        Validate();
    }

    internal static EffectDesignDocument NewWork(string? source = null, string? name = null)
    {
        var nodes = source == null ? BlockPalette.Blank() : EffectDesignScript.Import(source);
        return new()
        {
            Name = name ?? Localization.Get("EffectDesigner.Untitled"),
            Nodes = nodes,
            SelectedId = source == null ? nodes[2].Children[^1].Id : nodes.FirstOrDefault(x => x.Kind is "scope" or "if" or "for")?.Id
        };
    }

    public EffectDesignStore Store { get; }
    public EffectDesignDocument Document => history.Current;
    public EffectDesignNode? Selected => Document.Nodes.Walk().FirstOrDefault(x => x.Id == Document.SelectedId);
    public bool CanUndo => history.CanUndo;
    public bool CanRedo => history.CanRedo;
    public bool CanRun => error == null;
    public bool HasIssue => problem.HasValue;
    public Guid? Problem => problem;
    public bool Dirty => saved != revision;
    public string SaveStatus => Localization.Get(saving ? "EffectDesigner.Saving" : Dirty
        ? "EffectDesigner.Modified" : Document.Revision == Guid.Empty ? "EffectDesigner.Unsaved" : "EffectDesigner.Saved");
    public string Status => commandStatus ?? error ?? Localization.Get("EffectDesigner.Valid");
    public string? ValidSource { get; private set; }
    public event Action? Changed;
    public event Action? Validated;

    internal void RefreshLabels() => OnPropertyChanged(string.Empty);

    public void Notify(string? message)
    {
        commandStatus = message;
        OnPropertyChanged(nameof(Status));
    }

    public void Open(EffectDesignDocument document)
    {
        history = new(document);
        saved = revision = 0;
        ValidSource = null;
        Refresh(false);
    }

    public void Select(Guid? id, ImmutableArray<Guid>? collapsed = null)
    {
        history.EndInput();
        history.SetView(id, collapsed ?? Document.Collapsed);
        commandStatus = null;
        OnPropertyChanged(nameof(Status));
        if ((Document.Revision != Guid.Empty || Dirty) && collapsed.HasValue)
        {
            revision++;
            Changed?.Invoke();
        }
    }

    public void Edit(EffectDesignDocument document, string? field = null)
    {
        if (document == Document)
        {
            return;
        }
        if (document.Drafts.Count != 0 && document.Nodes != Document.Nodes)
        {
            var live = document.Nodes.Walk().Select(n => n.Id).ToHashSet();
            document = document with { Drafts = document.Drafts.RemoveRange(document.Drafts.Keys.Where(id => !live.Contains(id))) };
        }
        history.Edit(document, field);
        Refresh(true);
    }

    public void EndInput() => history.EndInput();

    public void ChangeNode(EffectDesignNode node, string? field = null)
    {
        var nodes = Document.Nodes.Update(node.Id, _ => node);
        Edit(Document with { Nodes = nodes, Drafts = Document.Drafts.Remove(node.Id) }, field);
    }

    public void Delete()
    {
        if (Selected is not { } selected || selected.Kind is "effect" or "short-clip")
        {
            return;
        }
        var nodes = Document.Nodes.Remove(selected.Id);
        var live = nodes.Walk().Select(n => n.Id).ToHashSet();
        Edit(Document with
        {
            Nodes = nodes, SelectedId = Document.Nodes.Locate(selected.Id)?.Parent,
            Drafts = Document.Drafts.RemoveRange(Document.Drafts.Keys.Where(id => !live.Contains(id))),
            Collapsed = [.. Document.Collapsed.Where(live.Contains)]
        });
    }

    public bool Drop(EffectDesignNode node, DesignSlot? target = null, Guid? root = null)
    {
        var nodes = Document.Nodes;
        target ??= FindSlot(node, root);
        if (target == null || !nodes.Fits(target.Value, node))
        {
            Notify(Localization.Get("EffectDesigner.BadSlot"));
            return false;
        }
        var result = nodes.Place(target.Value, node);
        if (result == nodes)
        {
            return false;
        }
        Edit(Document with
        {
            Nodes = result, SelectedId = node.Id,
            Collapsed = Document.Collapsed.Where(id => id != target.Value.Parent).ToImmutableArray()
        });
        return true;
    }

    public DesignSlot? FindSlot(EffectDesignNode node, Guid? root = null)
    {
        var nodes = Document.Nodes;
        var parent = Selected;
        while (parent != null)
        {
            var slot = new DesignSlot(parent.Id, false, parent.Children.Length);
            if (node.IsField())
            {
                slot = slot with { Index = parent.Children.TakeWhile(n => n.IsField()).Count() };
            }
            var preferSibling = parent.Kind == "group" && node.Kind == "group" && root != parent.Id;
            if (!preferSibling && nodes.Fits(slot, node))
            {
                return slot;
            }
            if (parent.Id == root)
            {
                return null;
            }
            var before = nodes.Locate(parent.Id)!.Value;
            var next = before with { Index = before.Index + 1 };
            parent = nodes.Walk().FirstOrDefault(n => n.Id == before.Parent);
            if (node.Kind == "group" && parent?.Kind == "group" && parent.Id != root)
            {
                continue;
            }
            if (nodes.Fits(next, node))
            {
                return next;
            }
        }
        var top = new DesignSlot(null, false, node.Kind == "var" ?
            nodes.TakeWhile(n => n.Kind is "effect" or "short-clip" or "var").Count() : nodes.Length);
        return nodes.Fits(top, node) ? top : null;
    }

    public bool NavigateHistory(bool redo)
    {
        if (!(redo ? history.Redo() : history.Undo()))
        {
            return false;
        }
        Refresh(true);
        return true;
    }

    private void Refresh(bool changed)
    {
        commandStatus = null;
        if (changed)
        {
            revision++;
        }
        OnPropertyChanged(string.Empty);
        Changed?.Invoke();
        Validate();
    }

    private void Validate()
    {
        var sourceMap = ImmutableDictionary<int, Guid>.Empty;
        try
        {
            if (Document.Drafts.Count != 0)
            {
                problem = Document.Drafts.Keys.First();
                error = Localization.Get("EffectDesigner.DraftIssue");
            }
            else
            {
                _ = EffectDesignBlocks.RequiredVersions(Document);
                var source = EffectDesignScript.Export(Document.Nodes, out sourceMap);
                if (Document.Nodes.Walk().Any(n => n.Kind == "segment") && !Document.Nodes.Walk().Any(n => n.Kind == "at"))
                {
                    ValidSource = null;
                    error = Localization.Get("EffectDesigner.AddAction");
                }
                else
                {
                    ValidSource = source;
                    error = null;
                }
                problem = null;
            }
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidOperationException or OverflowException or InvalidDataException)
        {
            problem = ex is EffectScriptException script && sourceMap.TryGetValue(script.Line, out var id)
                ? id : Document.SelectedId;
            error = ex.Message;
        }
        OnPropertyChanged(nameof(CanRun));
        OnPropertyChanged(nameof(HasIssue));
        OnPropertyChanged(nameof(Status));
        Validated?.Invoke();
    }

    internal void AcceptReceipt(EffectDesignDocument document)
    {
        history.Saved(document);
        OnPropertyChanged(string.Empty);
    }

    public async Task<bool> FlushAsync(bool force = false)
    {
        await writing.WaitAsync();
        try
        {
            while (Dirty || (force && Document.Revision == Guid.Empty))
            {
                saving = true;
                OnPropertyChanged(nameof(SaveStatus));
                var pending = revision;
                var receipt = await Store.SaveAsync(Document);
                history.Saved(receipt);
                saved = pending;
            }
            return true;
        }
        catch (Exception ex)
        {
            Notify(Localization.Format("EffectDesigner.SaveFailed", ex.Message));
            return false;
        }
        finally
        {
            saving = false;
            OnPropertyChanged(nameof(SaveStatus));
            writing.Release();
        }
    }
}
