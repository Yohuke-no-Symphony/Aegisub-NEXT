using AegiNext.Desktop.Startup;

namespace AegiNext.Desktop.Tests;

public sealed class EffectDesignerPathsTests
{
    [Fact]
    public void ExportRejectsTheSharedLibraryAndNestedFilesButAllowsSimilarlyNamedSiblings()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var paths = new PersonalLibraryPaths(root.FullName);
            var designs = paths.EffectLibraryDirectory;
            Assert.Equal(Path.Combine(root.FullName, "effect-library"), designs);
            Assert.Throws<InvalidDataException>(() => paths.RequireExternalExportPath(designs));
            Assert.Throws<InvalidDataException>(() =>
                paths.RequireExternalExportPath(Path.Combine(designs, "blocks", "sample.aegiblock")));
            paths.RequireExternalExportPath(Path.Combine(root.FullName, "effect-library-copy", "sample.aegiblock"));
            if (!OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(designs);
                var alias = Directory.CreateSymbolicLink(Path.Combine(root.FullName, "alias"), designs);
                Assert.Throws<InvalidDataException>(() =>
                    paths.RequireExternalExportPath(Path.Combine(alias.FullName, "sample.aegiblock")));
            }
        }
        finally
        {
            root.Delete(true);
        }
    }
}
