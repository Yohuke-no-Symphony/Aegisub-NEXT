using System.Text;
using System.Text.Json.Nodes;
using AegiNext.Desktop.Settings.Mcp;
using AegiNext.Mcp.Protocol;
using Xunit;

namespace AegiNext.Desktop.Tests.Settings;

public sealed class McpHarnessConfigurationTests
{
    [Fact]
    public void CodexChangesOnlyItsOwnEntryAndPreservesTheOriginalToml()
    {
        var installation = new McpHarnessInstallation(McpHarnessKind.CODEX, "codex", "Codex", "config.toml", "skills", true);
        var original = "# User settings\r\nmodel = 'example'\r\n\r\n[mcp_servers.other]\r\nurl = 'http://127.0.0.1:7000/mcp'\r\n"u8.ToArray();
        var registered = McpHarnessConfiguration.Change(installation, original, "http://127.0.0.1:17865/mcp", "codex.secret");
        Assert.StartsWith(Encoding.UTF8.GetString(original), Encoding.UTF8.GetString(registered));
        var updated = McpHarnessConfiguration.Change(installation, registered, "http://127.0.0.1:17866/mcp", "codex.second");
        Assert.DoesNotContain("17865", Encoding.UTF8.GetString(updated));
        Assert.Equal(original, McpHarnessConfiguration.Change(installation, updated, null, null));
    }

    [Fact]
    public void ClaudeUserRegistrationPreservesOtherServersAndAccountProperties()
    {
        var installation = new McpHarnessInstallation(McpHarnessKind.CLAUDE_CODE, "claude", "Claude Code", ".claude.json", "skills", true);
        var original = """{"mcpServers":{"other":{"type":"http","url":"http://127.0.0.1:7000/mcp"}},"unrelated":{"setting":4}}"""u8.ToArray();
        var next = McpHarnessConfiguration.Change(installation, original, "http://127.0.0.1:17865/mcp", "claude.secret");
        var config = JsonNode.Parse(next)!;
        Assert.Equal("Bearer claude.secret", config["mcpServers"]!["aeginext"]!["headers"]!["Authorization"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original), JsonNode.Parse(McpHarnessConfiguration.Change(installation, next, null, null))));
    }

    [Fact]
    public void DeepSeekRegistersAnIndependentClientWithoutReplacingOtherRows()
    {
        var installation = new McpHarnessInstallation(McpHarnessKind.DEEPSEEK_DESKTOP, "dsh-desktop", "DeepSeek Harness", "cordis.patch.yml", "skills", true);
        var original = "# Other plugin\n- id: logging\n  config:\n    format: text\n"u8.ToArray();
        var next = McpHarnessConfiguration.Change(installation, original, "http://127.0.0.1:17865/mcp", "dsh-desktop.secret");
        Assert.Contains("name: '@deepseek-ai/dsh-mcp-client'", Encoding.UTF8.GetString(next));
        Assert.Contains("transport: streamable-http", Encoding.UTF8.GetString(next));
        Assert.Equal(original, McpHarnessConfiguration.Change(installation, next, null, null));
        Assert.NotEmpty(McpHarnessConfiguration.Change(installation, "[]\n"u8.ToArray(), "http://127.0.0.1:17865/mcp", "dsh-desktop.secret"));
    }

    [Theory]
    [InlineData("codex", "[mcp_servers.aeginext]\nurl='http://127.0.0.1:1234/mcp'\n")]
    [InlineData("claude", "{\"mcpServers\":{\"aeginext\":{\"type\":\"http\"}}}")]
    [InlineData("dsh-web", "- id: mcp\n  config:\n    servers:\n      aeginext: {}\n")]
    public void ExistingUserManagedEntryIsRejected(string clientId, string source)
    {
        var kind = clientId switch
        {
            "codex" => McpHarnessKind.CODEX,
            "claude" => McpHarnessKind.CLAUDE_CODE,
            _ => McpHarnessKind.DEEPSEEK_WEB
        };
        var installation = new McpHarnessInstallation(kind, clientId, clientId, "configuration", "skills", true);
        var error = Assert.Throws<McpOperationException>(() =>
            McpHarnessConfiguration.Change(installation, Encoding.UTF8.GetBytes(source), "http://127.0.0.1:17865/mcp", clientId + ".secret"));
        Assert.Equal("config_conflict", error.Code);
    }
}
