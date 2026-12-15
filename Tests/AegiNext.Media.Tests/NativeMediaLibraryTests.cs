using AegiNext.Media.Runtime;

namespace AegiNext.Media.Tests;

/// <summary>The loading entry for native modules allows only the fixed modules that the application owns.</summary>
public sealed class NativeMediaLibraryTests
{
    /// <summary>External paths, traversal paths, and unknown modules are rejected during path resolution and native loading.</summary>
    [Theory]
    [InlineData("../aeginext_export")]
    [InlineData("/tmp/aeginext_export")]
    [InlineData("aeginext_export.dll")]
    [InlineData("unrelated")]
    public void RejectsPathsAndUnknownModules(string moduleName)
    {
        Assert.Throws<ArgumentException>(() => NativeMediaLibrary.GetPath(moduleName));
        Assert.Throws<ArgumentException>(() => NativeMediaLibrary.Load(moduleName));
    }
}
