using AegiNext.Desktop.EffectLibrary;

namespace AegiNext.Desktop.Tests.EffectLibrary;

public sealed class LibraryListOrderTests
{
    [Fact]
    public void InsertionUsesOriginalBoundaryAndPreservesSourceOrder()
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        Guid[] selected = [ids[3], ids[1]];
        Assert.Equal([ids[1], ids[3], ids[0], ids[2], ids[4]], LibraryListOrder.Insert(ids, selected, 0));
        Assert.Equal([ids[0], ids[2], ids[1], ids[3], ids[4]], LibraryListOrder.Insert(ids, selected, 3));
        Assert.Equal([ids[0], ids[2], ids[4], ids[1], ids[3]], LibraryListOrder.Insert(ids, selected, ids.Length));
        Assert.Equal(ids, LibraryListOrder.Insert(ids, [ids[1], ids[2]], 2));
        Assert.Equal(ids, LibraryListOrder.Insert(ids, [ids[2], Guid.NewGuid()], 0));
    }
}
