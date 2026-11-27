using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Mcp;

internal sealed class McpClientStore(McpProfile profile)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HashSet<string> connected = new(StringComparer.Ordinal);
    private McpClientEntry[] entries = [];

    internal async Task LoadAsync(CancellationToken cancellationToken)
    {
        if (File.Exists(profile.CredentialsPath))
        {
            if (new FileInfo(profile.CredentialsPath).Length > 64 * 1024)
            {
                throw new InvalidDataException("The registered MCP clients file is too large.");
            }
            var bytes = await File.ReadAllBytesAsync(profile.CredentialsPath, cancellationToken).ConfigureAwait(false);
            entries = JsonSerializer.Deserialize<McpClientEntry[]>(bytes, McpJson.Options)
                      ?? throw new InvalidDataException("The registered MCP clients file is empty.");
            if (entries.Any(entry => entry is null || !IsValidId(entry.ClientId) || entry.TokenHash is not { Length: 64 } ||
                                     !entry.TokenHash.All(char.IsAsciiHexDigit) || entry.Port is < 1 or > 65535) ||
                entries.Select(entry => entry.ClientId).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            {
                entries = [];
                throw new InvalidDataException("The registered MCP clients file is invalid.");
            }
        }
    }

    internal IReadOnlyList<McpRegisteredClient> GetClients()
    {
        lock (connected)
        {
            return Volatile.Read(ref entries).Select(entry => new McpRegisteredClient(entry.ClientId, entry.Port,
                connected.Contains(entry.ClientId))).ToArray();
        }
    }

    internal string? Authorize(string authorization)
    {
        const string prefix = "Bearer ";
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || authorization.Length > 255)
        {
            return null;
        }
        var token = authorization[prefix.Length..];
        var separator = token.IndexOf('.');
        if (separator <= 0)
        {
            return null;
        }
        var clientId = token[..separator];
        var entry = Volatile.Read(ref entries).FirstOrDefault(value => value.ClientId == clientId);
        if (entry is null || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(entry.TokenHash), Hash(token)))
        {
            return null;
        }
        lock (connected)
        {
            connected.Add(clientId);
        }
        return clientId;
    }

    internal Task RegisterAsync(McpClientCredential credential, CancellationToken cancellationToken)
    {
        if (!IsValidId(credential.ClientId) || !credential.Token.StartsWith(credential.ClientId + ".", StringComparison.Ordinal) ||
            credential.Token.Length != credential.ClientId.Length + 44 || credential.Port is < 1 or > 65535)
        {
            throw new McpOperationException("invalid_client", "The local MCP client registration is invalid.");
        }
        var entry = new McpClientEntry(credential.ClientId, Convert.ToHexString(Hash(credential.Token)), credential.Port);
        return UpdateAsync(credential.ClientId, entry, cancellationToken);
    }

    internal Task RevokeAsync(string clientId, CancellationToken cancellationToken) => UpdateAsync(clientId, null, cancellationToken);

    private async Task UpdateAsync(string clientId, McpClientEntry? replacement, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var next = Volatile.Read(ref entries).Where(entry => entry.ClientId != clientId).ToList();
            if (replacement is not null)
            {
                next.Add(replacement);
            }
            await McpSettingsFile.WritePrivateFileAsync(profile.CredentialsPath,
                JsonSerializer.SerializeToUtf8Bytes(next, McpJson.Options), cancellationToken).ConfigureAwait(false);
            lock (connected)
            {
                Volatile.Write(ref entries, next.ToArray());
                connected.Remove(clientId);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private static bool IsValidId(string id) => id is { Length: > 0 and <= 64 } &&
        id.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');
}
