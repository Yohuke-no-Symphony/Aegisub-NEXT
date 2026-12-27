using System.Collections.Immutable;
using AegiNext.Application.EffectDesigns;

namespace AegiNext.Application.Tests.EffectDesigns;

public sealed class EffectDesignTreeTests
{
    [Fact]
    public void CrossBranchMovePreservesIdentityAndInvalidOrCyclicDropsDoNothing()
    {
        var at = new EffectDesignNode { Kind = "at", Text = "at 0 position base" };
        var condition = new EffectDesignNode { Kind = "if", Children = [at] };
        var segment = new EffectDesignNode { Kind = "segment", Children = [condition] };
        var scope = new EffectDesignNode { Kind = "scope", Children = [segment] };
        ImmutableArray<EffectDesignNode> tree = [scope];
        Assert.Equal(tree, tree.Place(new(scope.Id, false, 0), at));
        Assert.Equal(tree, tree.Place(new(condition.Id, true, 0), segment));
        Assert.Equal(tree, tree.Place(new(condition.Id, true, 0), condition));
        var slot = new DesignSlot(condition.Id, true, 0);
        var moved = tree.Place(slot, at);
        Assert.Equal(slot, moved.Locate(at.Id));
        Assert.Same(at, Assert.Single(moved.Branch(slot)));
        Assert.Single(moved.Walk(), node => node.Id == at.Id);
        Assert.Equal(tree, tree.Place(new(condition.Id, false, 1), at));
    }

    [Fact]
    public void TypingIsOneEditAndUndoDoesNotRestoreAnOldPublicationReceipt()
    {
        var history = new EffectDesignHistory(new() { Name = "A" });
        history.Edit(history.Current with { Name = "AB" }, "name");
        history.Edit(history.Current with { Name = "ABC" }, "name");
        var receipt = history.Current with { Revision = Guid.NewGuid(), PresetId = Guid.NewGuid() };
        history.Saved(receipt);
        history.SetView(null, [Guid.NewGuid()]);
        Assert.True(history.Undo());
        Assert.Equal("A", history.Current.Name);
        Assert.False(history.CanUndo);
        Assert.Equal(receipt.Revision, history.Current.Revision);
        Assert.Equal(receipt.PresetId, history.Current.PresetId);
        Assert.Single(history.Current.Collapsed);
        Assert.True(history.Redo());
        Assert.Equal("ABC", history.Current.Name);
    }
}
