using System.Net;
using System.Security.Claims;
using System.Text.Json;
using AegiNext.Mcp.Protocol;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

namespace AegiNext.Mcp;

internal static class McpHttpEndpoint
{
    internal static async Task<WebApplication> StartAsync(McpBroker broker, McpClientStore clients, int port,
        CancellationToken cancellationToken)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrel(options =>
        {
            options.AddServerHeader = false;
            options.Listen(IPAddress.Loopback, port);
            options.Limits.MaxRequestBodySize = 2 * 1024 * 1024;
        });
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddMcpServer(options =>
        {
            options.ServerInfo = new() { Name = "AegiNext", Version = typeof(McpHttpEndpoint).Assembly.GetName().Version!.ToString() };
            options.ServerInstructions = "Use list_projects to select an AegiNext project. Send its projectId with project tools and its latest revision with edits. " +
                "Follow each tool's time schema. Media excerpts and timing analysis use integer microseconds. Read get_timing_requirements before working on subtitle timing.";
        }).WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.StatefulForInitializeClients)
            .WithListToolsHandler((_, _) => ValueTask.FromResult(new ListToolsResult { Tools = broker.GetToolCatalog() }))
            .WithCallToolHandler(async (request, token) =>
            {
                try
                {
                    var client = request.Services?.GetService<IHttpContextAccessor>()?.HttpContext?.User.Identity?.Name;
                    if (client is null)
                    {
                        throw new McpOperationException("unauthorized", "The MCP client is not registered.");
                    }
                    if (request.Params is not { } parameters)
                    {
                        throw new McpOperationException("invalid_arguments", "A tool name is required.");
                    }
                    var arguments = JsonSerializer.SerializeToElement(parameters.Arguments ?? new Dictionary<string, JsonElement>(), McpJson.Options);
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(token,
                        request.Services!.GetRequiredService<IHttpContextAccessor>().HttpContext!.RequestAborted);
                    var result = await broker.CallToolAsync(new(client, parameters.Name, arguments), linked.Token).ConfigureAwait(false);
                    var content = new List<ContentBlock> { new TextContentBlock { Text = result.Data.GetRawText() } };
                    if (result.Images is { Length: > 0 } images)
                    {
                        content.AddRange(images.Select(image => new ImageContentBlock
                        {
                            Data = image.Data,
                            MimeType = image.MimeType
                        }));
                    }
                    if (result.Audio is { } audio)
                    {
                        content.Add(AudioContentBlock.FromBytes(audio.Data, audio.MimeType));
                    }
                    return new() { Content = content, StructuredContent = result.Images is { Length: > 0 } ? null : result.Data };
                }
                catch (McpOperationException error)
                {
                    return ToolError(error.Code, error.Message);
                }
                catch (IOException)
                {
                    return ToolError("instance_disconnected", "The target AegiNext instance disconnected.");
                }
            });
        var application = builder.Build();
        var authority = $"127.0.0.1:{port}";
        application.Use(async (context, next) =>
        {
            var origin = context.Request.Headers.Origin;
            if (context.Connection.RemoteIpAddress is not { } remote || !IPAddress.IsLoopback(remote) ||
                context.Request.Host.Value != authority || (origin.Count > 0 && (origin.Count != 1 || origin[0] != "http://" + authority)))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            var authorization = context.Request.Headers.Authorization;
            if (authorization.Count != 1 || clients.Authorize(authorization[0]!) is not { } clientId)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            if (!broker.IsHttpEnabled(port))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            context.User = new(new ClaimsIdentity(
                [new Claim(ClaimTypes.Name, clientId), new Claim(ClaimTypes.NameIdentifier, clientId)], "AegiNextMcp"));
            await next(context).ConfigureAwait(false);
        });
        application.MapMcp("/mcp");
        try
        {
            await application.StartAsync(cancellationToken).ConfigureAwait(false);
            return application;
        }
        catch
        {
            await application.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static CallToolResult ToolError(string code, string message)
    {
        var error = JsonSerializer.SerializeToElement(new McpError(code, message), McpJson.Options);
        return new() { IsError = true, StructuredContent = error, Content = [new TextContentBlock { Text = error.GetRawText() }] };
    }
}
