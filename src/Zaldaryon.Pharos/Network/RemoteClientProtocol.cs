using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace Zaldaryon.Pharos.Network;

internal static class RemoteClientProtocol
{
    internal const int Version = 1;
    internal const int MaximumMessageBytes = 16 * 1024 * 1024;
    private const int MaximumPayloadBytes = MaximumMessageBytes - (64 * 1024);
    internal const int MaximumFrameRgbaBytes = 11 * 1024 * 1024;
    internal const int MaximumScriptCommands = 128;
    internal const int MaximumWaitFrames = 36_000;
    internal const int MaximumTextLength = 16_384;
    private static readonly TimeSpan s_cancelledWriteCompletionGrace = TimeSpan.FromMilliseconds(500);

    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = 24,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        NumberHandling = JsonNumberHandling.Strict,
    };

    internal static JsonElement ToElement<T>(T value)
    {
        using LimitedBufferWriter buffer = new(MaximumPayloadBytes);
        using (Utf8JsonWriter writer = new(buffer))
        {
            JsonSerializer.Serialize(writer, value, s_json);
        }

        using JsonDocument document = JsonDocument.Parse(buffer.WrittenMemory, new JsonDocumentOptions { MaxDepth = 24 });
        return document.RootElement.Clone();
    }

    internal static T Deserialize<T>(JsonElement? element)
    {
        if (element is not { } payload)
        {
            throw new InvalidDataException("The remote-client request omitted its payload.");
        }

        return payload.Deserialize<T>(s_json)
            ?? throw new InvalidDataException("The remote-client request payload was empty.");
    }

    internal static T DeserializeElement<T>(JsonElement element) =>
        element.Deserialize<T>(s_json)
        ?? throw new InvalidDataException("The remote-client response result was empty.");

    internal static async Task WriteAsync(
        Stream stream,
        RemoteRpcEnvelope envelope,
        SemaphoreSlim gate,
        CancellationToken ct,
        Func<Task, Task>? testWriteCancellationObserver = null)
    {
        using LimitedBufferWriter buffer = new(MaximumMessageBytes);
        using (Utf8JsonWriter writer = new(buffer))
        {
            JsonSerializer.Serialize(writer, envelope, s_json);
        }

        ReadOnlyMemory<byte> payload = buffer.WrittenMemory;
        if (payload.Length <= 0)
        {
            throw new InvalidDataException($"Remote-client message size {payload.Length} is outside the supported range.");
        }

        byte[] header = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Once the header is written, cancellation must not leave a partial frame in the
            // stream. If the peer stops reading, abort the connection to interrupt the write.
            Task writeTask = WriteFrameAsync(stream, header, payload);
            try
            {
                await writeTask.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // A named-pipe reader can consume the last payload bytes before Windows reports
                // completion of the corresponding write. Let that completion settle briefly so
                // cancellation after a complete frame does not close an otherwise healthy peer.
                if (testWriteCancellationObserver is not null)
                {
                    // The regression test releases its delayed stream and waits for this frame.
                    await testWriteCancellationObserver(writeTask).ConfigureAwait(false);
                }

                bool writeCompleted = false;
                try
                {
                    await writeTask.WaitAsync(s_cancelledWriteCompletionGrace).ConfigureAwait(false);
                    writeCompleted = true;
                }
                catch (Exception) { }

                if (!writeCompleted)
                {
                    await AbortStreamAsync(stream).ConfigureAwait(false);
                    try { await writeTask.ConfigureAwait(false); }
                    catch (Exception) { }
                }

                throw;
            }
            catch
            {
                await AbortStreamAsync(stream).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            gate.Release();
        }
    }

    private static async Task WriteFrameAsync(Stream stream, byte[] header, ReadOnlyMemory<byte> payload)
    {
        await stream.WriteAsync(header, CancellationToken.None).ConfigureAwait(false);
        await stream.WriteAsync(payload, CancellationToken.None).ConfigureAwait(false);
    }

    private static async ValueTask AbortStreamAsync(Stream stream)
    {
        try { await stream.DisposeAsync().ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
    }

    internal static async Task<RemoteRpcEnvelope> ReadAsync(Stream stream, CancellationToken ct)
    {
        byte[] header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is <= 0 or > MaximumMessageBytes)
        {
            throw new InvalidDataException($"Remote-client message size {length} is outside the supported range.");
        }

        byte[] payload = GC.AllocateUninitializedArray<byte>(length);
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        RemoteRpcEnvelope envelope = JsonSerializer.Deserialize<RemoteRpcEnvelope>(payload, s_json)
            ?? throw new InvalidDataException("The remote-client message was empty.");
        if (envelope.Version != Version)
        {
            throw new InvalidDataException($"Remote-client protocol version {envelope.Version} is not supported.");
        }

        return envelope;
    }

    internal static async Task<NamedPipeClientStream> ConnectPipeAsync(string pipeName, CancellationToken ct)
    {
        NamedPipeClientStream pipe = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(ct).ConfigureAwait(false);
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private sealed class LimitedBufferWriter(int maximumBytes) : IBufferWriter<byte>, IDisposable
    {
        private byte[] _buffer = new byte[Math.Min(256, maximumBytes)];
        private int _written;

        public ReadOnlyMemory<byte> WrittenMemory => _buffer.AsMemory(0, _written);

        public void Advance(int count)
        {
            if (count < 0 || count > _buffer.Length - _written)
                throw new ArgumentOutOfRangeException(nameof(count));
            _written += count;
        }

        public Memory<byte> GetMemory(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsMemory(_written);
        }

        public Span<byte> GetSpan(int sizeHint = 0)
        {
            EnsureCapacity(sizeHint);
            return _buffer.AsSpan(_written);
        }

        public void Dispose() { }

        private void EnsureCapacity(int sizeHint)
        {
            if (sizeHint < 0) throw new ArgumentOutOfRangeException(nameof(sizeHint));
            if (sizeHint == 0) sizeHint = 1;

            int required;
            try { required = checked(_written + sizeHint); }
            catch (OverflowException) { throw PayloadTooLarge(); }
            if (required > maximumBytes) throw PayloadTooLarge();
            if (required <= _buffer.Length) return;

            int doubled = _buffer.Length > maximumBytes / 2 ? maximumBytes : _buffer.Length * 2;
            int capacity = Math.Min(maximumBytes, Math.Max(required, doubled));
            byte[] replacement = GC.AllocateUninitializedArray<byte>(capacity);
            _buffer.AsSpan(0, _written).CopyTo(replacement);
            _buffer = replacement;
        }

        private static InvalidDataException PayloadTooLarge() =>
            new($"Remote-client JSON payload exceeds {MaximumPayloadBytes:N0} bytes.");
    }
}

internal sealed class RemoteRpcPeer : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly Func<Task, Task>? _testWriteCancellationObserver;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly CancellationTokenSource _shutdown = new();
    private readonly ConcurrentDictionary<long, TaskCompletionSource<RemoteRpcEnvelope>> _pending = new();
    private readonly Channel<RemoteRpcEnvelope> _events = Channel.CreateBounded<RemoteRpcEnvelope>(new BoundedChannelOptions(128)
    {
        SingleReader = false,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.DropOldest,
    });
    private readonly Task _readTask;
    private long _nextId;
    private Exception? _closedError;

    internal RemoteRpcPeer(Stream stream, Func<Task, Task>? testWriteCancellationObserver = null)
    {
        _stream = stream;
        _testWriteCancellationObserver = testWriteCancellationObserver;
        _readTask = ReadLoopAsync();
    }

    internal ChannelReader<RemoteRpcEnvelope> Events => _events.Reader;

    internal async Task<TResponse> RequestAsync<TRequest, TResponse>(string method, TRequest payload, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_shutdown.IsCancellationRequested, this);
        Exception? closed = Volatile.Read(ref _closedError);
        if (closed != null) throw new IOException("The remote client host is no longer connected.", closed);

        long id = Interlocked.Increment(ref _nextId);
        TaskCompletionSource<RemoteRpcEnvelope> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, completion)) throw new InvalidOperationException("Remote-client request id collision.");

        try
        {
            await RemoteClientProtocol.WriteAsync(_stream, new RemoteRpcEnvelope
            {
                Type = "request",
                Id = id,
                Method = method,
                Payload = RemoteClientProtocol.ToElement(payload),
            }, _writeGate, ct, _testWriteCancellationObserver).ConfigureAwait(false);

            RemoteRpcEnvelope response = await completion.Task.WaitAsync(ct).ConfigureAwait(false);
            if (response.Type != "response" || response.Id != id)
            {
                throw new InvalidDataException("The remote client returned a mismatched response.");
            }

            if (response.Error is { Length: > 0 } error)
            {
                throw new RemoteClientException(method, error);
            }

            return response.Result is { } result
                ? RemoteClientProtocol.DeserializeElement<TResponse>(result)
                : throw new InvalidDataException($"Remote client response '{method}' omitted its result.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (!completion.Task.IsCompleted)
            {
                using CancellationTokenSource cancelTimeout = new(TimeSpan.FromSeconds(1));
                try
                {
                    await RemoteClientProtocol.WriteAsync(_stream, new RemoteRpcEnvelope
                    {
                        Type = "cancel",
                        Id = Interlocked.Increment(ref _nextId),
                        Method = id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    }, _writeGate, cancelTimeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException) { }
            }

            throw;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_shutdown.IsCancellationRequested)
            {
                RemoteRpcEnvelope envelope = await RemoteClientProtocol.ReadAsync(_stream, _shutdown.Token).ConfigureAwait(false);
                if (envelope.Type == "response")
                {
                    if (_pending.TryGetValue(envelope.Id, out TaskCompletionSource<RemoteRpcEnvelope>? completion))
                    {
                        completion.TrySetResult(envelope);
                    }
                    else if (envelope.Id <= 0 || envelope.Id > Interlocked.Read(ref _nextId))
                    {
                        throw new InvalidDataException($"The remote client sent an unexpected response id '{envelope.Id}'.");
                    }
                    else
                    {
                        // A cancelled request may still complete in the child, and duplicate replies
                        // cannot satisfy another request because ids are never reused. Discard any
                        // response for an already-issued id that no caller is waiting on.
                    }
                }
                else if (envelope.Type == "event")
                {
                    await _events.Writer.WriteAsync(envelope, _shutdown.Token).ConfigureAwait(false);
                }
                else
                {
                    throw new InvalidDataException($"The remote client sent unexpected message type '{envelope.Type}'.");
                }
            }
        }
        catch (OperationCanceledException) when (_shutdown.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Volatile.Write(ref _closedError, ex);
            foreach (TaskCompletionSource<RemoteRpcEnvelope> pending in _pending.Values)
            {
                pending.TrySetException(new IOException("The remote client host disconnected.", ex));
            }
        }
        finally
        {
            _events.Writer.TryComplete(_closedError);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_shutdown.IsCancellationRequested) return;
        _shutdown.Cancel();
        try { await _readTask.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        await _stream.DisposeAsync().ConfigureAwait(false);
        _writeGate.Dispose();
        _shutdown.Dispose();
    }
}

/// <summary>An error returned by the remote client process.</summary>
public sealed class RemoteClientException(string method, string message) : Exception($"Remote client operation '{method}' failed: {message}")
{
    /// <summary>The RPC operation that failed.</summary>
    public string Method { get; } = method;
}
