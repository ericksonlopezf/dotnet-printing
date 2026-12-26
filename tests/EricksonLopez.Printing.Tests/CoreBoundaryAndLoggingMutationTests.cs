// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Result;
using Microsoft.Extensions.Logging;
using Xunit;

namespace EricksonLopez.Printing.Tests;

public sealed class CoreBoundaryAndLoggingMutationTests
{
    [Fact]
    public async Task WarmupAsync_DisposedClientWithInvalidHost_ThrowsObjectDisposedExceptionBeforeOptionValidation()
    {
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = string.Empty,
            Port = 9100,
        });
        client.Dispose();

        var act = () => client.WarmupAsync();

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task WarmupAsync_ValidLoopbackEndpointWithLogger_EmitsWarmupDiagnosticLog()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = listener.AcceptTcpClientAsync();
        var logger = new CapturingLogger<PooledTcpPrinterClient>();

        await using var client = new PooledTcpPrinterClient(
            new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 3000,
            },
            logger);

        await client.WarmupAsync();
        using var accepted = await acceptTask;

        logger.Entries.Should().Contain(entry =>
            entry.Message.Contains("127.0.0.1", StringComparison.Ordinal) &&
            entry.Message.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrintAsync_DisposedClientWithEmptyDocument_ThrowsObjectDisposedExceptionBeforeEmptyShortCircuit()
    {
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());
        client.Dispose();
        var emptyDoc = new RawPrintDocument(Array.Empty<byte>());

        var act = () => client.PrintAsync(emptyDoc);

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task PrintAsync_LingerSecondsAboveMaximumWithLogger_EmitsInvalidLingerLogAndReturnsValidationError()
    {
        var logger = new CapturingLogger<PooledTcpPrinterClient>();
        using var client = new PooledTcpPrinterClient(
            new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = 9100,
                TimeoutMs = 1000,
                LingerSeconds = 70000,
            },
            logger);
        var doc = new RawPrintDocument(new byte[] { 0x1B, 0x40 }, "Receipt-01");

        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        logger.Entries.Should().Contain(entry =>
            entry.Message.Contains("70000", StringComparison.Ordinal));
    }

    [Fact]
    public void Dispose_InvokedMultipleTimes_RemainsIdempotentWithoutThrowingObjectDisposedException()
    {
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());

        client.Dispose();
        var act = () => client.Dispose();

        act.Should().NotThrow();
    }

    [Fact]
    public async Task DisposeAsync_InvokedMultipleTimesAfterConnectedWarmup_RemainsIdempotentWithoutThrowing()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = listener.AcceptTcpClientAsync();

        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = port,
            TimeoutMs = 3000,
        });

        await client.WarmupAsync();
        using var accepted = await acceptTask;

        await client.DisposeAsync();
        var secondDispose = async () => await client.DisposeAsync();

        await secondDispose.Should().NotThrowAsync();
    }

    [Fact]
    public async Task PrintAsync_RetriesExhaustedWithLogger_EmitsErrorLogWithExhaustedDetails()
    {
        var logger = new CapturingLogger<ResilientPrinterClient>();
        var inner = new StubFailurePrinterClient(
            Error.Unavailable(PrintingErrorCodes.SocketError, "Connection refused"));
        var resilient = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 1,
                InitialDelay = TimeSpan.Zero,
                MaxDelay = TimeSpan.Zero,
                UseJitter = false,
            },
            logger);
        var doc = new RawPrintDocument(new byte[] { 0x41 }, "Invoice-42", isIdempotent: true);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        logger.Entries.Should().Contain(entry =>
            entry.Level == LogLevel.Error &&
            entry.EventId == PrintingEventIds.RetryExhausted &&
            entry.Message.Contains("Invoice-42", StringComparison.Ordinal) &&
            entry.Message.Contains(PrintingErrorCodes.SocketError, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrintAsync_NonIdempotentTransmissionFailureWithLogger_EmitsWarningLogAndSkipsRetry()
    {
        var logger = new CapturingLogger<ResilientPrinterClient>();
        var inner = new StubFailurePrinterClient(
            Error.Unavailable(PrintingErrorCodes.TransmissionError, "Broken pipe after partial write"));
        var resilient = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 3,
                InitialDelay = TimeSpan.Zero,
                MaxDelay = TimeSpan.Zero,
                RetryOnTransmissionError = false,
            },
            logger);
        var doc = new RawPrintDocument(new byte[] { 0x41 }, "FiscalTicket-99", isIdempotent: false);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        inner.CallCount.Should().Be(1);
        logger.Entries.Should().Contain(entry =>
            entry.Level == LogLevel.Warning &&
            entry.EventId == PrintingEventIds.RetryExhausted &&
            entry.Message.Contains("FiscalTicket-99", StringComparison.Ordinal) &&
            entry.Message.Contains(PrintingErrorCodes.TransmissionError, StringComparison.Ordinal));
    }

    [Fact]
    public async Task PrintAsync_UseJitterEnabledWithPositiveInitialDelay_AppliesBoundedFractionalJitterBelowBaseDelay()
    {
        var timeProvider = new ImmediateRecordingTimeProvider();
        var inner = new StubFailurePrinterClient(
            Error.Unavailable(PrintingErrorCodes.SocketError, "Socket busy"));
        var baseDelay = TimeSpan.FromMilliseconds(200);
        var resilient = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 16,
                InitialDelay = baseDelay,
                MaxDelay = baseDelay,
                BackoffMultiplier = 1.0,
                UseJitter = true,
            },
            logger: null,
            timeProvider: timeProvider);
        var doc = new RawPrintDocument(new byte[] { 0x41 }, "BatchJob", isIdempotent: true);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        timeProvider.RecordedDueTimes.Should().HaveCount(16);
        timeProvider.RecordedDueTimes.Should().OnlyContain(d =>
            d >= TimeSpan.FromMilliseconds(100) && d <= baseDelay);
        timeProvider.RecordedDueTimes.Should().Contain(d => d < baseDelay);
    }

    private sealed record CapturedLogEntry(LogLevel Level, EventId EventId, string Message);

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        private readonly ConcurrentQueue<CapturedLogEntry> _entries = new();

        public IReadOnlyCollection<CapturedLogEntry> Entries => _entries;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            _entries.Enqueue(new CapturedLogEntry(logLevel, eventId, formatter(state, exception)));
        }
    }

    private sealed class StubFailurePrinterClient : IPrinterClient
    {
        private readonly Error _error;
        private int _callCount;

        public StubFailurePrinterClient(Error error) => _error = error;

        public int CallCount => Volatile.Read(ref _callCount);

        public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _callCount);
            return Task.FromResult<Result<bool>>(_error);
        }
    }

    private sealed class ImmediateRecordingTimeProvider : TimeProvider
    {
        private readonly ConcurrentQueue<TimeSpan> _recordedDueTimes = new();

        public IReadOnlyCollection<TimeSpan> RecordedDueTimes => _recordedDueTimes;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _recordedDueTimes.Enqueue(dueTime);
            callback(state);
            return NoOpTimer.Instance;
        }

        private sealed class NoOpTimer : ITimer
        {
            public static readonly NoOpTimer Instance = new();

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
