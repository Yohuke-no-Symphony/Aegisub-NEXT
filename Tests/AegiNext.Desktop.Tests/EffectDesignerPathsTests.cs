using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Tests;

public sealed class EffectDesignerPathsTests
{
    [Fact]
    public void ExportRejectsTheDesignLibraryAndNestedFilesButAllowsSimilarlyNamedSiblings()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var paths = new PersonalLibraryPaths(root.FullName);
            var designs = paths.EffectDesignerDirectory;
            Assert.Equal(Path.Combine(root.FullName, "effect-designs"), designs);
            Assert.Throws<InvalidDataException>(() => paths.RequireExternalExportPath(designs));
            Assert.Throws<InvalidDataException>(() =>
                paths.RequireExternalExportPath(Path.Combine(designs, "works", "draft.json")));
            paths.RequireExternalExportPath(Path.Combine(root.FullName, "effect-designs-copy", "draft.json"));
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(designs);
                var alias = Directory.CreateSymbolicLink(Path.Combine(root.FullName, "alias"), designs);
                Assert.Throws<InvalidDataException>(() =>
                    paths.RequireExternalExportPath(Path.Combine(alias.FullName, "draft.json")));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
