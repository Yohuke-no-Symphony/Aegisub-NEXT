using AegiNext.Desktop.Settings.Transfer;
using AegiNext.Mcp.Protocol;
using Xunit;

namespace AegiNext.Desktop.Tests.Settings.Transfer;

public sealed class UserSettingsBundleMcpTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PortableMcpPreferencesRoundTripWithNoClientRegistry(bool enabled)
    {
        var mcp = new McpPreferences(17871, "保留停顿。\nInterpret timing in the project time base.") { Enabled = enabled };
        var bytes = UserSettingsBundleStore.Serialize(UserSettingsTransferTestData.CreateBundle() with { Mcp = mcp });
        var archived = UserSettingsTransferTestData.ReadArchive(bytes);
        Assert.DoesNotContain("clients.json", archived.Keys);
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, UserSettingsBundleStore.Deserialize(bytes).SourceVersion);
        Assert.Equal(mcp, UserSettingsBundleStore.Deserialize(bytes).Mcp);
        Assert.Equal(mcp, UserSettingsBundleStore.DeserializeForRestore(bytes).Settings.Mcp);
    }

    [Fact]
    public void McpPreferencesWithoutEnabledFieldKeepSupportEnabled()
    {
        var preferences = McpSettingsFile.Deserialize("""{"port":17871,"timingRequirements":"Keep pauses."}"""u8);

        Assert.True(preferences.Enabled);
        Assert.Equal(17871, preferences.Port);
        Assert.Equal("Keep pauses.", preferences.TimingRequirements);
    }

    [Fact]
    public void PackageWithoutMcpSettingsDoesNotReplaceLocalMcpPreferences()
    {
        var bytes = UserSettingsBundleStore.Serialize(UserSettingsTransferTestData.CreateBundle());
        var restored = UserSettingsBundleStore.DeserializeForRestore(bytes);
        Assert.Equal(UserSettingsBundleStore.CURRENT_VERSION, restored.Settings.SourceVersion);
        Assert.Null(restored.Settings.Mcp);
        Assert.DoesNotContain(restored.Files, file => file.Name == "mcp-settings.json");
    }
}
