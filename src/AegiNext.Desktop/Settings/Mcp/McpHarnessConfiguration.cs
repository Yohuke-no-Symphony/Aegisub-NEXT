using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AegiNext.Mcp.Protocol;
using Tomlyn;
using Tomlyn.Model;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace AegiNext.Desktop.Settings.Mcp;

internal static partial class McpHarnessConfiguration
{
    private const string SERVER_NAME = "aeginext";
    private const string BEGIN = "# BEGIN AegiNext MCP";
    private const string END = "# END AegiNext MCP";
    private const int MAXIMUM_CONFIG_BYTES = 8 * 1024 * 1024;
    private static readonly UTF8Encoding utf8 = new(false, true);

    internal static async Task<byte[]?> ReadBytesAsync(string path, CancellationToken token)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        if (new FileInfo(path).Length > MAXIMUM_CONFIG_BYTES)
        {
            throw new McpOperationException("config_invalid", "The MCP client configuration is too large.");
        }
        return await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
    }

    internal static byte[] Change(McpHarnessInstallation installation, byte[]? previous, string? endpoint, string? token)
    {
        var original = previous is null ? string.Empty : utf8.GetString(previous);
        var bom = original.StartsWith('\uFEFF');
        var source = bom ? original[1..] : original;
        string result;
        try
        {
            result = installation.Kind switch
            {
                McpHarnessKind.CODEX => ChangeCodex(source, installation.Id, endpoint, token),
                McpHarnessKind.CLAUDE_CODE => ChangeJson(source, installation.Id, endpoint, token, "url", "http"),
                McpHarnessKind.DEEPSEEK_DESKTOP or McpHarnessKind.DEEPSEEK_WEB => ChangeDeepSeek(source, endpoint, token),
                McpHarnessKind.ANTIGRAVITY => ChangeJson(source, installation.Id, endpoint, token, "serverUrl", transport: null),
                McpHarnessKind.WORKBUDDY => ChangeJson(source, installation.Id, endpoint, token, "url", "streamableHttp"),
                _ => throw new ArgumentOutOfRangeException(nameof(installation))
            };
        }
        catch (Exception error) when (error is JsonException or YamlException or ArgumentException or InvalidOperationException)
        {
            throw new McpOperationException("config_invalid", "The existing MCP client configuration is invalid or unsupported.");
        }
        return utf8.GetBytes(bom ? "\uFEFF" + result : result);
    }

    private static string ChangeCodex(string source, string id, string? endpoint, string? token)
    {
        var remaining = RemoveManagedBlock(source);
        var model = Toml.ToModel(remaining);
        if (model.TryGetValue("mcp_servers", out var value) && (value is not TomlTable servers || servers.ContainsKey(SERVER_NAME)))
        {
            throw Conflict();
        }
        if (endpoint is null)
        {
            return remaining;
        }
        var next = Append(remaining, $"[mcp_servers.{SERVER_NAME}]\nurl = {Quoted(endpoint)}\n" +
            $"http_headers = {{ Authorization = {Quoted("Bearer " + token)} }}");
        var updated = Toml.ToModel(next);
        if (updated["mcp_servers"] is not TomlTable mapped || !mapped.ContainsKey(SERVER_NAME) || token is null || !token.StartsWith(id + '.', StringComparison.Ordinal))
        {
            throw new McpOperationException("config_invalid", "The new Codex MCP configuration could not be validated.");
        }
        return next;
    }

    private static string ChangeJson(string source, string clientId, string? endpoint, string? token,
        string urlProperty, string? transport)
    {
        var root = string.IsNullOrWhiteSpace(source) ? new JsonObject() : JsonNode.Parse(source)?.AsObject()
            ?? throw new JsonException();
        var servers = root["mcpServers"]?.AsObject();
        if (servers is not null && servers.TryGetPropertyValue(SERVER_NAME, out var existing))
        {
            if (existing is not JsonObject value || value["headers"] is not JsonObject headers ||
                headers["Authorization"]?.GetValue<string>().StartsWith("Bearer " + clientId + '.', StringComparison.Ordinal) != true)
            {
                throw Conflict();
            }
            servers.Remove(SERVER_NAME);
        }
        else if (endpoint is null)
        {
            return source;
        }
        if (endpoint is not null)
        {
            if (servers is null)
            {
                servers = new JsonObject();
                root["mcpServers"] = servers;
            }
            var server = new JsonObject
            {
                [urlProperty] = endpoint,
                ["headers"] = new JsonObject { ["Authorization"] = "Bearer " + token }
            };
            if (transport is not null)
            {
                server["type"] = transport;
            }
            servers[SERVER_NAME] = server;
        }
        return root.ToJsonString(new JsonSerializerOptions(McpJson.Options) { WriteIndented = true }) + "\n";
    }

    internal static void CheckDeepSeekConflict(string yaml)
    {
        var document = ReadYaml(yaml);
        if (document is null)
        {
            return;
        }
        var visited = new HashSet<YamlNode>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<YamlNode>();
        pending.Push(document);
        while (pending.TryPop(out var node))
        {
            if (!visited.Add(node))
            {
                continue;
            }
            if (node is YamlMappingNode mapping)
            {
                if (IsScalar(mapping, "id", "aeginext-mcp") || IsScalar(mapping, "serverName", SERVER_NAME) ||
                    mapping.Children.TryGetValue(new YamlScalarNode("servers"), out var servers) &&
                    servers is YamlMappingNode entries && entries.Children.ContainsKey(new YamlScalarNode(SERVER_NAME)))
                {
                    throw Conflict();
                }
                foreach (var value in mapping.Children.Values)
                {
                    pending.Push(value);
                }
            }
            else if (node is YamlSequenceNode sequence)
            {
                foreach (var child in sequence.Children)
                {
                    pending.Push(child);
                }
            }
        }
    }

    private static string ChangeDeepSeek(string source, string? endpoint, string? token)
    {
        var remaining = RemoveManagedBlock(source);
        CheckDeepSeekConflict(remaining);
        if (endpoint is null)
        {
            return remaining;
        }
        if (ReadYaml(remaining) is { } document)
        {
            if (document is not YamlSequenceNode sequence)
            {
                throw new McpOperationException("config_invalid", "The selected DeepSeek Harness profile patch must be a YAML sequence.");
            }
            if (sequence.Style == SequenceStyle.Flow)
            {
                if (sequence.Children.Count > 0)
                {
                    throw new McpOperationException("config_invalid", "The selected DeepSeek Harness profile uses a flow-style patch sequence.");
                }
                using var reader = new StringReader(remaining);
                var parser = new Parser(reader);
                parser.Consume<StreamStart>();
                parser.Consume<DocumentStart>();
                var start = parser.Consume<SequenceStart>().Start.Index;
                var end = checked(parser.Consume<SequenceEnd>().Start.Index + 1);
                remaining = remaining.Remove(checked((int)start), checked((int)(end - start)));
            }
        }
        var endMarker = YamlDocumentEnd().Match(remaining);
        var body = $"- insert:\n    - id: aeginext-mcp\n      name: '@deepseek-ai/dsh-mcp-client'\n      config:\n" +
            $"        serverName: {SERVER_NAME}\n        transport: streamable-http\n        url: {Quoted(endpoint)}\n" +
            $"        headers:\n          Authorization: {Quoted("Bearer " + token)}";
        var next = endMarker.Success ? Append(remaining[..endMarker.Index], body) + remaining[endMarker.Index..] : Append(remaining, body);
        _ = ReadYaml(next);
        return next;
    }

    private static YamlNode? ReadYaml(string yaml)
    {
        var stream = new YamlStream();
        using var reader = new StringReader(yaml);
        stream.Load(reader);
        if (stream.Documents.Count > 1)
        {
            throw new McpOperationException("config_invalid", "The selected DeepSeek Harness profile patch contains multiple YAML documents.");
        }
        var root = stream.Documents.FirstOrDefault()?.RootNode;
        return root is YamlScalarNode { Value: null or "" } ? null : root;
    }

    private static bool IsScalar(YamlMappingNode mapping, string key, string expected) =>
        mapping.Children.TryGetValue(new YamlScalarNode(key), out var value) && value is YamlScalarNode scalar && scalar.Value == expected;

    private static string Quoted(string value) => JsonSerializer.Serialize(value);

    private static string Append(string source, string value)
    {
        var newline = source.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var separator = source.Length == 0 || source.EndsWith('\n') ? string.Empty : newline;
        return source + separator + BEGIN + newline + value.Replace("\n", newline, StringComparison.Ordinal) + newline + END + newline;
    }

    private static string RemoveManagedBlock(string source)
    {
        var matches = ManagedBlocks().Matches(source);
        if (matches.Count > 1 || matches.Count == 0 && (source.Contains(BEGIN, StringComparison.Ordinal) || source.Contains(END, StringComparison.Ordinal)))
        {
            throw Conflict();
        }
        return matches.Count == 0 ? source : source.Remove(matches[0].Index, matches[0].Length);
    }

    private static McpOperationException Conflict() => new("config_conflict", "The client already has an MCP entry named aeginext.");

    [GeneratedRegex("(?m)^# BEGIN AegiNext MCP\\r?\\n[\\s\\S]*?^# END AegiNext MCP(?:\\r?\\n|$)", RegexOptions.CultureInvariant)]
    private static partial Regex ManagedBlocks();

    [GeneratedRegex("(?m)^\\.\\.\\.(?:[ \\t]*(?:#[^\\r\\n]*)?)?\\r?$", RegexOptions.CultureInvariant)]
    private static partial Regex YamlDocumentEnd();
}
