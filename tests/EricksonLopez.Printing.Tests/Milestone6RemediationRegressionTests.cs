// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing;
using EricksonLopez.Result;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.Tests;

public sealed class Milestone6RemediationRegressionTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(-500)]
    [InlineData(int.MinValue)]
    public async Task TcpPrinterClient_NegativeTimeoutMs_ReturnsInvalidOptionsFailure_WithoutThrowing(int invalidTimeout)
    {
        // Issue: TcpPrinterClient did not validate TimeoutMs, throwing unhandled ArgumentOutOfRangeException.
        // Remediated: Returns Result.Failure with PrintingErrorCodes.InvalidOptions.
        var options = new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = 9100,
            TimeoutMs = invalidTimeout
        };
        var client = new TcpPrinterClient(options);
        var doc = new RawPrintDocument([0x1B, 0x40], "DocNegativeTimeout");

        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-500)]
    [InlineData(int.MinValue)]
    public async Task PooledTcpPrinterClient_NegativeTimeoutMs_ReturnsInvalidOptionsFailure_WithoutThrowing(int invalidTimeout)
    {
        // Issue: PooledTcpPrinterClient did not validate TimeoutMs, throwing unhandled ArgumentOutOfRangeException.
        // Remediated: Returns Result.Failure with PrintingErrorCodes.InvalidOptions.
        var options = new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = 9100,
            TimeoutMs = invalidTimeout
        };
        var client = new PooledTcpPrinterClient(options);
        var doc = new RawPrintDocument([0x1B, 0x40], "PooledDocNegativeTimeout");

        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Fact]
    public void PooledTcpPrinterClient_Dispose_DisposesSemaphoreSlimGate()
    {
        // Issue CONC-03 / BUG-MEM-01: SemaphoreSlim _gate was never disposed, leaking OS handles.
        // Remediated: Dispose() now disposes _gate.
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());
        var gateField = typeof(PooledTcpPrinterClient).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance);
        gateField.Should().NotBeNull();

        var gate = (SemaphoreSlim)gateField!.GetValue(client)!;
        gate.Should().NotBeNull();

        client.Dispose();

        // Attempting to wait on a disposed SemaphoreSlim throws ObjectDisposedException
        var act = () => gate.Wait(0);
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public async Task PooledTcpPrinterClient_DisposeAsync_DisposesSemaphoreSlimGate()
    {
        // Issue CONC-03: SemaphoreSlim _gate was not disposed during DisposeAsync().
        // Remediated: DisposeAsync() acquires and disposes _gate.
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());
        var gateField = typeof(PooledTcpPrinterClient).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance);
        var gate = (SemaphoreSlim)gateField!.GetValue(client)!;

        await client.DisposeAsync();

        var act = () => gate.Wait(0);
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public async Task PooledTcpPrinterClient_DisposeAsync_SynchronizesWithConcurrentActivePrint()
    {
        // Issue CONC-01: DisposeAsync destroyed _stream without acquiring _gate, causing race conditions.
        // Remediated: DisposeAsync acquires _gate before closing stream.
        var listener = new TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            _ = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                var buf = new byte[64];
                try
                {
                    using var s = serverClient.GetStream();
                    while (await s.ReadAsync(buf.AsMemory()) > 0) { }
                }
                catch { }
            });

            var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 5000
            });

            var streamBlocked = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseStream = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            var blockingStream = new DelegatingAsyncStream(async (buf, ct) =>
            {
                streamBlocked.TrySetResult(true);
                await releaseStream.Task.WaitAsync(ct);
            });

            client.StreamFactory = _ => blockingStream;

            var printTask = Task.Run(async () =>
            {
                var doc = new RawPrintDocument([0x01, 0x02], "ConcurrentDoc");
                return await client.PrintAsync(doc);
            });

            await streamBlocked.Task;

            // Initiate DisposeAsync while write is actively in-flight
            var disposeTask = Task.Run(async () =>
            {
                await client.DisposeAsync();
            });

            // Let the print operation complete cleanly
            releaseStream.TrySetResult(true);

            var printResult = await printTask;
            await disposeTask;

            printResult.IsSuccess.Should().BeTrue();
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task ResilientPrinterClient_NonIdempotentJob_DoesNotRetryOnTransmissionError()
    {
        // Critical FIND-IDEM-01: When an inner client fails with TransmissionError,
        // ResilientPrinterClient must respect physical idempotency (ADR-0020) and not retry non-idempotent documents.
        var innerClient = Substitute.For<IPrinterClient>();
        var nonIdempotentDoc = new RawPrintDocument([0x1B, 0x40, 0x41], "FiscalReceipt", isIdempotent: false);

        innerClient.PrintAsync(nonIdempotentDoc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<bool>.Failure(Error.Unavailable(PrintingErrorCodes.TransmissionError, "Socket drop mid-packet"))));

        var resilientOptions = new ResilientPrinterOptions
        {
            MaxRetries = 3,
            InitialDelay = TimeSpan.FromMilliseconds(5),
            BackoffMultiplier = 1.5,
            RetryOnTransmissionError = false // Enforce physical idempotency guard
        };

        var resilientClient = new ResilientPrinterClient(innerClient, resilientOptions);

        var result = await resilientClient.PrintAsync(nonIdempotentDoc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);
        // CRITICAL INVARIANT: Exact 1 attempt! No retries were performed!
        await innerClient.Received(1).PrintAsync(nonIdempotentDoc, Arg.Any<CancellationToken>());
    }

    private sealed class DelegatingAsyncStream : Stream
    {
        private readonly Func<byte[], CancellationToken, Task> _writeAsyncHandler;

        public DelegatingAsyncStream(Func<byte[], CancellationToken, Task> writeAsyncHandler)
        {
            _writeAsyncHandler = writeAsyncHandler;
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await _writeAsyncHandler(buffer.ToArray(), cancellationToken);
        }
    }
}
