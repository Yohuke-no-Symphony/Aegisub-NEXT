using System.Reflection;
using AegiNext.Mcp.Protocol;

namespace AegiNext.Mcp;

internal static class Program
{
    internal static async Task<int> Main(string[] arguments)
    {
        if (arguments is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion);
            return 0;
        }
        if (arguments is not ["--preferences-directory", var directory] || !Path.IsPathFullyQualified(directory))
        {
            return 2;
        }
        var profile = new McpProfile(directory);
        profile.EnsurePrivateDirectory();
        FileStream lease;
        try
        {
            lease = new(profile.BrokerLockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return 0;
        }
        await using (lease)
        using (var lifetime = new CancellationTokenSource())
        {
            Console.CancelKeyPress += (_, args) =>
            {
                args.Cancel = true;
                lifetime.Cancel();
            };
            try
            {
                await new McpBroker(profile).RunAsync(lifetime.Token).ConfigureAwait(false);
                return 0;
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
            {
                return 0;
            }
        }
    }
}
