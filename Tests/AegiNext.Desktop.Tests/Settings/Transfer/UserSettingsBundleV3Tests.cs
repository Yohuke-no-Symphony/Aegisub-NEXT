using System.Text.Json.Nodes;
using AegiNext.Desktop.Settings.Transfer;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

[Collection("Workspace session")]
public sealed class UserSettingsBundleV3Tests
{
    [Fact]
    public void NewExportContainsPortableSettingsAndCurrentManifest()
    {
        var files = UserSettingsTransferTestData.ReadArchive(
            UserSettingsBundleStore.Serialize(UserSettingsTransferTestData.CreateBundle()));

        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, JsonNode.Parse(files["manifest.json"])!["version"]!.GetValue<int>());
        Assert.Equal(["layouts.json", "manifest.json", "preferences.json", "subtitle-color-tags.json"],
            files.Keys.Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void ManualLegacyImportIgnoresMaterialDocumentsAndRestagesAsCurrentVersion(int version)
    {
        var files = UserSettingsTransferTestData.ReadArchive(UserSettingsTransferTestData.CreateLegacyArchive(version));
        files["subtitle-styles.aegistyles"] = "not a style document"u8.ToArray();
        files["effect-scripts.json"] = [0xFF];

        var imported = UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(files));
        var restaged = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(imported));

        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, JsonNode.Parse(restaged["manifest.json"])!["version"]!.GetValue<int>());
        Assert.Equal(version, imported.SourceVersion);
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, UserSettingsBundleStore.Deserialize(UserSettingsBundleStore.Serialize(imported)).SourceVersion);
        Assert.DoesNotContain("subtitle-styles.aegistyles", restaged.Keys);
        Assert.DoesNotContain("effect-scripts.json", restaged.Keys);
        Assert.Equal(version == 2, restaged.ContainsKey("subtitle-color-tags.json"));
        Assert.Equal("zh-CN", imported.Preferences.Language);
        Assert.DoesNotContain("export-presets.aegiexports", restaged.Keys);
        Assert.Single(imported.Layouts.Presets);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void GenuineLegacyStyleJsonIsExcludedFromPendingSettings(int version)
    {
        var bytes = UserSettingsTransferTestData.CreateLegacyArchive(version);
        var files = UserSettingsTransferTestData.ReadArchive(bytes);
        Assert.Equal(7, JsonNode.Parse(files["subtitle-styles.aegistyles"])!["version"]!.GetValue<int>());
        Assert.Equal(version, UserSettingsBundleStore.Deserialize(bytes).SourceVersion);
        Assert.DoesNotContain("subtitle-styles.aegistyles", UserSettingsBundleStore.DeserializeForRestore(bytes).Content.Keys);
    }

    [Fact]
    public void OmittedTagLibraryUsesCurrentVersionAndPreservesItsOmission()
    {
        var bundle = UserSettingsTransferTestData.CreateBundle() with { ColorTags = null };
        var bytes = UserSettingsBundleStore.Serialize(bundle);
        var files = UserSettingsTransferTestData.ReadArchive(bytes);

        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, JsonNode.Parse(files["manifest.json"])!["version"]!.GetValue<int>());
        Assert.Equal(3, files.Count);
        Assert.False(files.ContainsKey("subtitle-color-tags.json"));
        Assert.Null(UserSettingsBundleStore.Deserialize(bytes).ColorTags);
    }

    [Theory]
    [InlineData("preferences.json", false)]
    [InlineData("preferences.json", true)]
    [InlineData("layouts.json", false)]
    [InlineData("layouts.json", true)]
    public void OptionalTagsDoNotMakeAnyOtherSettingOptional(string missingName, bool includeTags)
    {
        var settings = UserSettingsTransferTestData.CreateBundle();
        var bytes = UserSettingsBundleStore.Serialize(includeTags ? settings : settings with { ColorTags = null });
        var files = UserSettingsTransferTestData.ReadArchive(bytes);
        files.Remove(missingName);

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(files)));
    }

    [Fact]
    public void CurrentVersionRejectsLegacyMaterialEntries()
    {
        var files = UserSettingsTransferTestData.ReadArchive(UserSettingsBundleStore.Serialize(new()));
        files.Add("effect-scripts.json", "ignored content"u8.ToArray());

        Assert.Throws<InvalidDataException>(() => UserSettingsBundleStore.Deserialize(UserSettingsTransferTestData.WriteArchive(files)));
    }

    [Theory]
    [InlineData("subtitle-styles.aegistyles")]
    [InlineData("effect-scripts.json")]
    [InlineData("export-presets.aegiexports")]
    public void LegacyPendingReaderAndManualImportBothIgnoreUnsupportedMaterials(string name)
    {
        var files = UserSettingsTransferTestData.ReadArchive(UserSettingsTransferTestData.CreateLegacyArchive(2));
        files[name] = "{}"u8.ToArray();
        var bytes = UserSettingsTransferTestData.WriteArchive(files);

        Assert.Equal(2, UserSettingsBundleStore.Deserialize(bytes).SourceVersion);
        var payload = UserSettingsBundleStore.DeserializeForRestore(bytes);
        Assert.DoesNotContain(name, payload.Content.Keys);
        Assert.DoesNotContain(payload.Files, file => file.Name == name);
    }
}
