using System.IO.Pipes;
using Xunit;
using Vintagestory.API.Common;
using Zaldaryon.Pharos.Core;
using Zaldaryon.Pharos.Network;
using Zaldaryon.Pharos.Reporting;

namespace Zaldaryon.Pharos.Tests.Network;

public sealed class RemoteRpcPeerTests
{
    [Fact]
    public async Task CancellationDuringBlockedFramedWrite_AbortsStreamInsteadOfSendingPartialFrame()
    {
        string pipeName = "pharos-rpc-test-" + Guid.NewGuid().ToString("N");
        await using NamedPipeServerStream server = new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        using CancellationTokenSource testTimeout = new(TimeSpan.FromSeconds(10));
        Task connect = client.ConnectAsync(testTimeout.Token);
        await server.WaitForConnectionAsync(testTimeout.Token);
        await connect;

        await using BlockingWriteStream blockingClient = new(client);
        await using RemoteRpcPeer peer = new(blockingClient);
        using CancellationTokenSource requestCancellation = new();

        Task<RemoteRpcEnvelope> incompleteFrameRead = RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        Task<int> cancelledRequest = peer.RequestAsync<int, int>("slow", 1, requestCancellation.Token);
        await blockingClient.PayloadWriteStarted.WaitAsync(testTimeout.Token);
        requestCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledRequest.WaitAsync(testTimeout.Token));
        await Assert.ThrowsAnyAsync<IOException>(() => incompleteFrameRead);
    }

    [Fact]
    public async Task CancellationAfterRequestWrite_IgnoresLateAndDuplicateRepliesWithoutPoisoningPeer()
    {
        string pipeName = "pharos-rpc-test-" + Guid.NewGuid().ToString("N");
        await using NamedPipeServerStream server = new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        using CancellationTokenSource testTimeout = new(TimeSpan.FromSeconds(10));
        Task connect = client.ConnectAsync(testTimeout.Token);
        await server.WaitForConnectionAsync(testTimeout.Token);
        await connect;

        await using DelayedWriteCompletionStream delayedClient = new(client);
        await using RemoteRpcPeer peer = new(delayedClient, delayedClient.CompletePayloadWriteAndWaitForFrameAsync);
        using SemaphoreSlim writeGate = new(1, 1);
        using CancellationTokenSource requestCancellation = new();

        Task<int> cancelledRequest = peer.RequestAsync<int, int>("slow", 1, requestCancellation.Token);
        RemoteRpcEnvelope original = await RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        await delayedClient.PayloadWritten.WaitAsync(testTimeout.Token);
        Task<RemoteRpcEnvelope> cancelMessage = RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        requestCancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelledRequest.WaitAsync(TimeSpan.FromSeconds(8)));
        await delayedClient.WriteCancellationObserverEntered.WaitAsync(testTimeout.Token);
        await delayedClient.WriteCancellationObserverCompleted.WaitAsync(testTimeout.Token);
        RemoteRpcEnvelope cancel = await cancelMessage;
        Assert.Equal("cancel", cancel.Type);
        Assert.Equal(original.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), cancel.Method);
        Assert.False(delayedClient.IsDisposed);

        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = original.Id,
            Result = RemoteClientProtocol.ToElement(1),
        }, writeGate, testTimeout.Token);

        Task<bool> nextRequest = peer.RequestAsync<object, bool>("snapshot", new { }, testTimeout.Token);
        RemoteRpcEnvelope next = await RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        Assert.Equal("request", next.Type);
        Assert.Equal("snapshot", next.Method);
        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = next.Id,
            Result = RemoteClientProtocol.ToElement(true),
        }, writeGate, testTimeout.Token);

        Assert.True(await nextRequest);

        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = next.Id,
            Result = RemoteClientProtocol.ToElement(true),
        }, writeGate, testTimeout.Token);

        Task<bool> afterDuplicate = peer.RequestAsync<object, bool>("after-duplicate", new { }, testTimeout.Token);
        RemoteRpcEnvelope afterDuplicateRequest = await RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        Assert.Equal("after-duplicate", afterDuplicateRequest.Method);
        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = afterDuplicateRequest.Id,
            Result = RemoteClientProtocol.ToElement(true),
        }, writeGate, testTimeout.Token);
        Assert.True(await afterDuplicate);
    }

    [Fact]
    public async Task ManyCancelledRequests_StillIgnoreOldLateReplies()
    {
        string pipeName = "pharos-rpc-test-" + Guid.NewGuid().ToString("N");
        await using NamedPipeServerStream server = new(
            pipeName,
            PipeDirection.InOut,
            maxNumberOfServerInstances: 1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);

        using CancellationTokenSource testTimeout = new(TimeSpan.FromSeconds(30));
        Task connect = client.ConnectAsync(testTimeout.Token);
        await server.WaitForConnectionAsync(testTimeout.Token);
        await connect;

        await using RemoteRpcPeer peer = new(client);
        using SemaphoreSlim writeGate = new(1, 1);
        long oldestCancelledId = 0;
        for (int i = 0; i < 1025; i++)
        {
            using CancellationTokenSource requestCancellation = new();
            Task<int> request = peer.RequestAsync<int, int>("slow", i, requestCancellation.Token);
            RemoteRpcEnvelope outgoing = await RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
            if (i == 0) oldestCancelledId = outgoing.Id;

            requestCancellation.Cancel();
            Task<RemoteRpcEnvelope> cancelFrameRead = RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(testTimeout.Token));
            Assert.Equal("cancel", (await cancelFrameRead).Type);
        }

        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = oldestCancelledId,
            Result = RemoteClientProtocol.ToElement(1),
        }, writeGate, testTimeout.Token);

        Task<bool> nextRequest = peer.RequestAsync<object, bool>("snapshot", new { }, testTimeout.Token);
        RemoteRpcEnvelope next = await RemoteClientProtocol.ReadAsync(server, testTimeout.Token);
        await RemoteClientProtocol.WriteAsync(server, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = next.Id,
            Result = RemoteClientProtocol.ToElement(true),
        }, writeGate, testTimeout.Token);

        Assert.True(await nextRequest);
    }

    [Fact]
    public async Task BoundedRemoteLogs_FitFrameLimitWithEscapedUnicodeSources()
    {
        string source = new('\u4e00', RemoteClientHostRuntime.MaximumLogMessageLength - 3);
        LogEntry entry = new(EnumAppSide.Client, EnumLogType.Warning, $"[{source}] ");
        LogEntry[] entries = Enumerable.Repeat(entry, RemoteClientHostRuntime.MaximumLoggedEntries).ToArray();
        IReadOnlyList<LogEntry> bounded = RemoteClientHostRuntime.BoundedLogs(entries, RemoteClientHostRuntime.MaximumLoggedEntries);
        Assert.Equal(RemoteClientHostRuntime.MaximumLoggedEntries, bounded.Count);
        Assert.Equal(RemoteClientHostRuntime.MaximumLogMessageLength, bounded[0].Message.Length);
        Assert.Equal(source, bounded[0].Source);

        await using MemoryStream stream = new();
        using SemaphoreSlim gate = new(1, 1);
        await RemoteClientProtocol.WriteAsync(stream, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = 1,
            Result = RemoteClientProtocol.ToElement(bounded),
        }, gate, CancellationToken.None);

        Assert.InRange(stream.Length, 1, RemoteClientProtocol.MaximumMessageBytes);
    }

    [Fact]
    public void RemoteClientCommands_RejectOversizedTextBeforeRpcSerialization()
    {
        string oversized = new('x', RemoteClientProtocol.MaximumTextLength + 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteClientCommand.TypeText(oversized));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteClientCommand.Control(oversized));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteClientCommand.Key(oversized));
    }

    [Fact]
    public void RemoteClientSettings_RejectOversizedAndNonScalarValuesBeforeSerialization()
    {
        string oversized = new('x', RemoteClientProtocol.MaximumTextLength + 1);
        ClientSettingsProfile oversizedText = ClientSettingsProfile.Of("bounded", ("text", oversized));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteClient.ToSettingsData(oversizedText));

        object nestedValue = new { Payload = new string('x', 1_000_000) };
        ClientSettingsProfile nonScalar = ClientSettingsProfile.Of("bounded", ("value", nestedValue));
        Assert.Throws<ArgumentException>(() => RemoteClient.ToSettingsData(nonScalar));

        ClientSettingsProfile outOfRange = ClientSettingsProfile.Of("bounded", ("viewDistance", double.MaxValue));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteClient.ToSettingsData(outOfRange));

        RemoteClientSettingsData forged = new("bounded", new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["viewDistance"] = System.Text.Json.JsonSerializer.SerializeToElement(double.MaxValue),
        });
        Assert.Throws<InvalidDataException>(() => RemoteClientHostRuntime.ReadSettings(forged));
    }

    [Fact]
    public void RemoteClientSettings_PreserveNumericConversionAcrossWire()
    {
        const double fractionalValue = 0.10000000000000002d;
        const decimal decimalValue = 0.1234567890123456789012345678m;
        ClientSettingsProfile profile = ClientSettingsProfile.Of(
            "numeric",
            ("largeInteger", 16_777_217L),
            ("fractional", fractionalValue),
            ("decimal", decimalValue),
            ("unsigned", ulong.MaxValue));

        RemoteClientSettingsData wire = RemoteClient.ToSettingsData(profile)!;
        IReadOnlyDictionary<string, object> parsed = RemoteClientHostRuntime.ReadSettings(wire);

        Assert.Equal(16_777_217, Convert.ToInt32(parsed["largeInteger"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((float)fractionalValue, Convert.ToSingle(parsed["fractional"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal((float)decimalValue, Convert.ToSingle(parsed["decimal"], System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(ulong.MaxValue, Convert.ToUInt64(parsed["unsigned"], System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task ProtocolJsonAndEnvelopeSerialization_StopAtBoundedWriterLimits()
    {
        string oversized = new('\0', RemoteClientProtocol.MaximumMessageBytes / 6);
        Assert.Throws<InvalidDataException>(() => RemoteClientProtocol.ToElement(oversized));

        await using MemoryStream stream = new();
        using SemaphoreSlim gate = new(1, 1);
        await Assert.ThrowsAsync<InvalidDataException>(() => RemoteClientProtocol.WriteAsync(stream, new RemoteRpcEnvelope
        {
            Type = "response",
            Id = 1,
            Error = oversized,
        }, gate, CancellationToken.None));
        Assert.Equal(0, stream.Length);
    }

    private sealed class DelayedWriteCompletionStream(Stream inner) : Stream
    {
        private readonly TaskCompletionSource _payloadWritten = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _writeCancellationObserverEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _writeCancellationObserverCompleted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _allowWriteCompletion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writeCount;
        private int _isDisposed;

        public Task PayloadWritten => _payloadWritten.Task;
        public Task WriteCancellationObserverEntered => _writeCancellationObserverEntered.Task;
        public Task WriteCancellationObserverCompleted => _writeCancellationObserverCompleted.Task;
        public bool IsDisposed => Volatile.Read(ref _isDisposed) != 0;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public void CompletePayloadWrite() => _allowWriteCompletion.TrySetResult();

        public async Task CompletePayloadWriteAndWaitForFrameAsync(Task writeTask)
        {
            _writeCancellationObserverEntered.TrySetResult();
            CompletePayloadWrite();
            await writeTask.ConfigureAwait(false);
            _writeCancellationObserverCompleted.TrySetResult();
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            bool isPayload = Interlocked.Increment(ref _writeCount) == 2;
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (!isPayload) return;

            _payloadWritten.TrySetResult();
            await _allowWriteCompletion.Task.ConfigureAwait(false);
        }

        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
            _allowWriteCompletion.TrySetResult();
            await inner.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class BlockingWriteStream(Stream inner) : Stream
    {
        private readonly TaskCompletionSource _payloadWriteStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly CancellationTokenSource _disposed = new();
        private int _writeCount;
        private int _isDisposed;

        public Task PayloadWriteStarted => _payloadWriteStarted.Task;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _writeCount) == 2)
            {
                _payloadWriteStarted.TrySetResult();
                await Task.Delay(Timeout.Infinite, _disposed.Token);
            }

            await inner.WriteAsync(buffer, cancellationToken);
        }

        public override async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _isDisposed, 1) != 0) return;
            _disposed.Cancel();
            await inner.DisposeAsync();
            _disposed.Dispose();
        }
    }
}
