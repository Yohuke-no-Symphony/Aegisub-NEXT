using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text.Json;

namespace AegiNext.Mcp.Protocol;

/// <summary>Multiplexes requests and replies over one authenticated local pipe.</summary>
public sealed class McpPipeConnection : IAsyncDisposable
{
    private const int MAXIMUM_MESSAGE_BYTES = 16 * 1024 * 1024;
    private const string CANCEL_METHOD = "$cancel";
    private readonly Stream stream;
    private readonly Func<McpPipeConnection, string, JsonElement, CancellationToken, Task<object?>> handler;
    private readonly CancellationTokenSource lifetime = new();
    private readonly SemaphoreSlim writer = new(1, 1);
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<McpPipeMessage>> pending = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> incoming = new();
    private readonly ConcurrentDictionary<Guid, Task> dispatches = new();
    private int disposing;

    public McpPipeConnection(Stream stream,
        Func<McpPipeConnection, string, JsonElement, CancellationToken, Task<object?>> handler)
    {
        this.stream = stream;
        this.handler = handler;
        Completion = Task.Run(ReadAsync);
    }

    public Task Completion { get; }

    public async Task<T> CallAsync<T>(string method, object? value = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        var source = new TaskCompletionSource<McpPipeMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        pending.TryAdd(id, source);
        var sent = false;
        try
        {
            await WriteAsync(new(id, method, JsonSerializer.SerializeToElement(value, McpJson.Options)), cancellationToken)
                .ConfigureAwait(false);
            sent = true;
            var response = await source.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (response.Error is { } error)
            {
                throw new McpOperationException(error.Code, error.Message);
            }
            return response.Data is { } data && data.Deserialize<T>(McpJson.Options) is { } result
                ? result : throw new InvalidDataException("The local MCP reply was empty.");
        }
        finally
        {
            if (pending.TryRemove(new(id, source)) && sent && cancellationToken.IsCancellationRequested)
            {
                _ = SendCancellationAsync(id);
            }
        }
    }

    private async Task SendCancellationAsync(Guid id)
    {
        try
        {
            await WriteAsync(new(id, CANCEL_METHOD), lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private async Task ReadAsync()
    {
        var header = new byte[sizeof(int)];
        try
        {
            while (await stream.ReadAsync(header.AsMemory(0, 1), lifetime.Token).ConfigureAwait(false) != 0)
            {
                await stream.ReadExactlyAsync(header.AsMemory(1), lifetime.Token).ConfigureAwait(false);
                var length = BinaryPrimitives.ReadInt32LittleEndian(header);
                if (length is <= 0 or > MAXIMUM_MESSAGE_BYTES)
                {
                    throw new InvalidDataException("Invalid local MCP frame length.");
                }
                var data = new byte[length];
                await stream.ReadExactlyAsync(data, lifetime.Token).ConfigureAwait(false);
                var message = JsonSerializer.Deserialize<McpPipeMessage>(data, McpJson.Options)
                    ?? throw new InvalidDataException("Invalid local MCP message.");
                if (message.Method is null)
                {
                    if (pending.TryRemove(message.Id, out var reply))
                    {
                        reply.TrySetResult(message);
                    }
                }
                else if (message.Method == CANCEL_METHOD)
                {
                    if (incoming.TryGetValue(message.Id, out var request))
                    {
                        try
                        {
                            request.Cancel();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    }
                }
                else
                {
                    StartDispatch(message);
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            foreach (var reply in pending)
            {
                if (pending.TryRemove(reply.Key, out var removed))
                {
                    removed.TrySetException(new IOException("The local MCP connection closed."));
                }
            }
            await Task.WhenAll(dispatches.Values.ToArray()).ConfigureAwait(false);
        }
    }

    private void StartDispatch(McpPipeMessage message)
    {
        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        if (!incoming.TryAdd(message.Id, cancellation))
        {
            cancellation.Dispose();
            return;
        }

        var task = DispatchAsync(message, cancellation);
        dispatches.TryAdd(message.Id, task);
        _ = RemoveDispatchAsync(message.Id, task);
    }

    private async Task RemoveDispatchAsync(Guid id, Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        finally
        {
            dispatches.TryRemove(id, out _);
        }
    }

    private async Task DispatchAsync(McpPipeMessage message, CancellationTokenSource cancellation)
    {
        McpPipeMessage reply;
        try
        {
            var result = await handler(this, message.Method!, message.Data.GetValueOrDefault(), cancellation.Token)
                .ConfigureAwait(false);
            reply = new(message.Id, null, JsonSerializer.SerializeToElement(result, McpJson.Options));
        }
        catch (McpOperationException error)
        {
            reply = new(message.Id, null, Error: new(error.Code, error.Message));
        }
        catch (OperationCanceledException)
        {
            reply = new(message.Id, null, Error: new("cancelled", "The request was cancelled."));
        }
        catch (Exception error)
        {
            reply = new(message.Id, null, Error: new("operation_failed", error.Message));
        }
        finally
        {
            incoming.TryRemove(message.Id, out _);
            cancellation.Dispose();
        }

        try
        {
            await WriteAsync(reply, lifetime.Token).ConfigureAwait(false);
        }
        catch (InvalidDataException)
        {
            try
            {
                await WriteAsync(new(message.Id, null, Error: new("result_too_large", "The result exceeds the local MCP reply limit.")),
                    lifetime.Token).ConfigureAwait(false);
            }
            catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
        }
        catch (Exception error) when (error is IOException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    private async Task WriteAsync(McpPipeMessage message, CancellationToken cancellationToken)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(message, McpJson.Options);
        if (data.Length > MAXIMUM_MESSAGE_BYTES)
        {
            throw new InvalidDataException("The local MCP message is too large.");
        }
        var header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, data.Length);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
        await writer.WaitAsync(cancellation.Token).ConfigureAwait(false);
        try
        {
            cancellation.Token.ThrowIfCancellationRequested();
            await stream.WriteAsync(header, lifetime.Token).ConfigureAwait(false);
            await stream.WriteAsync(data, lifetime.Token).ConfigureAwait(false);
            await stream.FlushAsync(lifetime.Token).ConfigureAwait(false);
        }
        finally
        {
            writer.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref disposing, 1) == 0)
        {
            await lifetime.CancelAsync().ConfigureAwait(false);
            await stream.DisposeAsync().ConfigureAwait(false);
        }
        await Completion.ConfigureAwait(false);
    }
}
