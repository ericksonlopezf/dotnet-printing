// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Result;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.Tests;

public sealed class AuditV2CoreRemediationTests
{
    [Fact]
    public void RawPrintDocument_CopyFrom_IsolatesPayloadFromCallerArrayMutation()
    {
        byte[] source = [0x1B, 0x40, 0x41];
        var doc = RawPrintDocument.CopyFrom(source, "IsolatedDoc", "IDEM-1", isIdempotent: true);

        source[2] = 0xFF;

        doc.DocumentName.Should().Be("IsolatedDoc");
        doc.IdempotencyKey.Should().Be("IDEM-1");
        doc.IsIdempotent.Should().BeTrue();
        doc.GetBytes().Should().Equal([0x1B, 0x40, 0x41]);
        doc.GetMemory().ToArray().Should().Equal([0x1B, 0x40, 0x41]);

        var actNullName = () => RawPrintDocument.CopyFrom([0x01], null!);
        actNullName.Should().Throw<ArgumentNullException>().WithParameterName("documentName");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task TcpPrinterClient_BlankOrNullHost_ReturnsInvalidOptionsValidationError(string? invalidHost)
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = invalidHost!,
            Port = 9100,
            TimeoutMs = 1000
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "HostCheck"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public async Task TcpPrinterClient_OutOfRangePort_ReturnsInvalidOptionsValidationError(int invalidPort)
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = invalidPort,
            TimeoutMs = 1000
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "PortCheck"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task TcpPrinterClient_NonPositiveTimeoutMs_ReturnsInvalidOptionsValidationError(int invalidTimeout)
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = 9100,
            TimeoutMs = invalidTimeout
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "TimeoutCheck"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task PooledTcpPrinterClient_BlankOrNullHost_ReturnsInvalidOptionsValidationError(string? invalidHost)
    {
        await using var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = invalidHost!,
            Port = 9100,
            TimeoutMs = 1000
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "PooledHostCheck"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(65536, 1000)]
    [InlineData(9100, 0)]
    [InlineData(9100, -5)]
    public async Task PooledTcpPrinterClient_InvalidPortOrTimeout_ReturnsValidationAndRejectsWarmup(int port, int timeoutMs)
    {
        await using var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = port,
            TimeoutMs = timeoutMs
        });

        var printResult = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "BadOpt"));
        printResult.IsFailure.Should().BeTrue();
        printResult.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);

        var tryWarmup = await client.TryWarmupAsync();
        tryWarmup.IsFailure.Should().BeTrue();
        tryWarmup.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);

        var actWarmup = () => client.WarmupAsync();
        await actWarmup.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task PooledTcpPrinterClient_TryWarmupAsync_CoversSuccessRefusedCanceledTimeoutAndDisposed()
    {
        var emptyHostClient = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = " " });
        (await emptyHostClient.TryWarmupAsync()).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        emptyHostClient.Dispose();

        var actDisposed = () => emptyHostClient.TryWarmupAsync();
        await actDisposed.Should().ThrowAsync<ObjectDisposedException>();

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var acceptTask = Task.Run(async () =>
            {
                using var accepted = await listener.AcceptTcpClientAsync();
                await Task.Delay(100);
            });

            await using var okClient = new PooledTcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 1000
            });

            var ok = await okClient.TryWarmupAsync();
            ok.IsSuccess.Should().BeTrue();
            await acceptTask;

            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var canceled = await okClient.TryWarmupAsync(cts.Token);
            canceled.IsFailure.Should().BeTrue();
            canceled.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        }
        finally
        {
            listener.Stop();
        }

        // Port is now closed -> SocketError without throwing
        await using var closedClient = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = port,
            TimeoutMs = 500
        });
        var refused = await closedClient.TryWarmupAsync();
        refused.IsFailure.Should().BeTrue();
        refused.Error.Code.Should().Be(PrintingErrorCodes.SocketError);
    }

    [Fact]
    public async Task PooledTcpPrinterClient_ConcurrentDisposeAsync_And_ContendedDispose_NeverThrowsUnexpectedly()
    {
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());
        await Task.WhenAll(
            client.DisposeAsync().AsTask(),
            client.DisposeAsync().AsTask(),
            client.DisposeAsync().AsTask(),
            Task.Run(client.Dispose));

        var act = () => client.PrintAsync(new RawPrintDocument([0x01]));
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Theory]
    [InlineData(-1, 100, 1000, 2.0)]
    [InlineData(2, -50, 1000, 2.0)]
    [InlineData(2, 100, -10, 2.0)]
    [InlineData(2, 100, 1000, 0.0)]
    [InlineData(2, 100, 1000, -1.5)]
    [InlineData(2, 100, 1000, double.NaN)]
    [InlineData(2, 100, 1000, double.PositiveInfinity)]
    public async Task ResilientPrinterClient_InvalidOptions_ReturnsInvalidOptionsValidationError(
        int maxRetries,
        int initialDelayMs,
        int maxDelayMs,
        double multiplier)
    {
        var inner = Substitute.For<IPrinterClient>();
        var client = new ResilientPrinterClient(inner, new ResilientPrinterOptions
        {
            MaxRetries = maxRetries,
            InitialDelay = TimeSpan.FromMilliseconds(initialDelayMs),
            MaxDelay = TimeSpan.FromMilliseconds(maxDelayMs),
            BackoffMultiplier = multiplier
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "BadRetryOpts"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        result.Error.Type.Should().Be(ErrorType.Validation);
        await inner.DidNotReceiveWithAnyArgs().PrintAsync(default!);
    }

    [Theory]
    [InlineData(ErrorType.Unauthorized)]
    [InlineData(ErrorType.Forbidden)]
    [InlineData(ErrorType.NotFound)]
    [InlineData(ErrorType.Conflict)]
    public async Task ResilientPrinterClient_NonRetryableErrorTypes_DoNotRetry(ErrorType errorType)
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x1B, 0x40], "NonRetryableDoc");
        var error = errorType switch
        {
            ErrorType.Unauthorized => Error.Unauthorized("Printer.Unauth", "Unauth"),
            ErrorType.Forbidden => Error.Forbidden("Printer.Forbidden", "Denied"),
            ErrorType.NotFound => Error.NotFound("Printer.Missing", "Not found"),
            _ => Error.Conflict("Printer.BusyConflict", "Conflict")
        };

        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<bool>.Failure(error)));

        var client = inner.WithRetry(o =>
        {
            o.MaxRetries = 3;
            o.InitialDelay = TimeSpan.FromMilliseconds(1);
        });

        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ResilientPrinterClient_InitialDelayExceedingMaxDelay_And_Jitter_AreBoundedCorrectly()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x1B, 0x40], "IdemDoc", isIdempotent: true);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Result<bool>.Failure(Error.Unavailable(PrintingErrorCodes.TransmissionError, "Drop"))));

        var recordedDelays = new System.Collections.Generic.List<TimeSpan>();
        var recordingTime = new CallbackTimeProvider(d => recordedDelays.Add(d));

        var cappedClient = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 2,
                InitialDelay = TimeSpan.FromMilliseconds(500),
                MaxDelay = TimeSpan.FromMilliseconds(100),
                BackoffMultiplier = 1e308,
                UseJitter = true
            },
            timeProvider: recordingTime);

        var result = await cappedClient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        await inner.Received(3).PrintAsync(doc, Arg.Any<CancellationToken>());
        recordedDelays.Should().HaveCount(2);
        foreach (var d in recordedDelays)
        {
            d.TotalMilliseconds.Should().BeInRange(50.0, 100.0);
        }

        // Zero delay with jitter enabled short-circuits synchronously without allocating a TimeProvider timer
        recordedDelays.Clear();
        var zeroDelayClient = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 1,
                InitialDelay = TimeSpan.Zero,
                MaxDelay = TimeSpan.Zero,
                UseJitter = true
            },
            timeProvider: recordingTime);
        (await zeroDelayClient.PrintAsync(doc)).IsFailure.Should().BeTrue();
        recordedDelays.Should().BeEmpty();
        await inner.Received(5).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void ServiceCollectionExtensions_AllFourRegistrations_SnapshotOptionsDefensively()
    {
        TcpPrinterClientOptions? leaked1 = null;
        TcpPrinterClientOptions? leaked2 = null;
        TcpPrinterClientOptions? leaked3 = null;
        TcpPrinterClientOptions? leaked4 = null;
        var descriptors = new System.Collections.Generic.List<ServiceDescriptor>();

        var services = Substitute.For<IServiceCollection>();
        services.When(s => s.Add(Arg.Any<ServiceDescriptor>()))
            .Do(ci => descriptors.Add(ci.Arg<ServiceDescriptor>()));

        services.AddTcpPrinter(o => { o.Host = "127.0.0.1"; o.Port = 9101; o.TimeoutMs = 1111; o.NoDelay = false; o.LingerSeconds = 3; leaked1 = o; });
        services.AddKeyedTcpPrinter("k1", o => { o.Host = "127.0.0.2"; o.Port = 9102; o.TimeoutMs = 2222; o.NoDelay = false; o.LingerSeconds = 4; leaked2 = o; });
        services.AddPooledTcpPrinter(o => { o.Host = "127.0.0.3"; o.Port = 9103; o.TimeoutMs = 3333; o.NoDelay = false; o.LingerSeconds = 5; leaked3 = o; });
        services.AddKeyedPooledTcpPrinter("k2", o => { o.Host = "127.0.0.4"; o.Port = 9104; o.TimeoutMs = 4444; o.NoDelay = false; o.LingerSeconds = 6; leaked4 = o; });

        leaked1!.Host = "mutated"; leaked1.Port = 1; leaked1.TimeoutMs = 1; leaked1.NoDelay = true; leaked1.LingerSeconds = 99;
        leaked2!.Host = "mutated"; leaked2.Port = 1; leaked2.TimeoutMs = 1; leaked2.NoDelay = true; leaked2.LingerSeconds = 99;
        leaked3!.Host = "mutated"; leaked3.Port = 1; leaked3.TimeoutMs = 1; leaked3.NoDelay = true; leaked3.LingerSeconds = 99;
        leaked4!.Host = "mutated"; leaked4.Port = 1; leaked4.TimeoutMs = 1; leaked4.NoDelay = true; leaked4.LingerSeconds = 99;

        var sp = Substitute.For<IServiceProvider>();
        var c1 = (TcpPrinterClient)descriptors[0].ImplementationFactory!(sp);
        var c2 = (TcpPrinterClient)descriptors[1].KeyedImplementationFactory!(sp, "k1");
        using var c3 = (PooledTcpPrinterClient)descriptors[2].ImplementationFactory!(sp);
        using var c4 = (PooledTcpPrinterClient)descriptors[3].KeyedImplementationFactory!(sp, "k2");

        c1.Options.Host.Should().Be("127.0.0.1"); c1.Options.Port.Should().Be(9101); c1.Options.TimeoutMs.Should().Be(1111); c1.Options.NoDelay.Should().BeFalse(); c1.Options.LingerSeconds.Should().Be(3);
        c2.Options.Host.Should().Be("127.0.0.2"); c2.Options.Port.Should().Be(9102); c2.Options.TimeoutMs.Should().Be(2222); c2.Options.NoDelay.Should().BeFalse(); c2.Options.LingerSeconds.Should().Be(4);
        c3.Options.Host.Should().Be("127.0.0.3"); c3.Options.Port.Should().Be(9103); c3.Options.TimeoutMs.Should().Be(3333); c3.Options.NoDelay.Should().BeFalse(); c3.Options.LingerSeconds.Should().Be(5);
        c4.Options.Host.Should().Be("127.0.0.4"); c4.Options.Port.Should().Be(9104); c4.Options.TimeoutMs.Should().Be(4444); c4.Options.NoDelay.Should().BeFalse(); c4.Options.LingerSeconds.Should().Be(6);
    }

    [Fact]
    public async Task CoreTransportAndResilience_LoggerAndEdgeBranches_AreFullyExercised()
    {
        var doc = new RawPrintDocument([0x1B, 0x40], "BranchProbe");
        var tcpLogger = Substitute.For<Microsoft.Extensions.Logging.ILogger<TcpPrinterClient>>();
        tcpLogger.IsEnabled(Arg.Any<Microsoft.Extensions.Logging.LogLevel>()).Returns(true);
        var poolLogger = Substitute.For<Microsoft.Extensions.Logging.ILogger<PooledTcpPrinterClient>>();
        poolLogger.IsEnabled(Arg.Any<Microsoft.Extensions.Logging.LogLevel>()).Returns(true);
        var resLogger = Substitute.For<Microsoft.Extensions.Logging.ILogger<ResilientPrinterClient>>();
        resLogger.IsEnabled(Arg.Any<Microsoft.Extensions.Logging.LogLevel>()).Returns(true);

        // Invalid Host, Port, TimeoutMs, and out-of-range LingerSeconds (>65535) with active ILogger
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = " " }, tcpLogger).PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 0 }, tcpLogger).PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, TimeoutMs = 0 }, tcpLogger).PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, LingerSeconds = 100_000 }, tcpLogger).PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);

        // Closed ephemeral port for SocketException with logger + TryWarmupAsync SocketException & Canceled
        int closedPort;
        using (var tmp = new TcpListener(IPAddress.Loopback, 0))
        {
            tmp.Start();
            closedPort = ((IPEndPoint)tmp.LocalEndpoint).Port;
            tmp.Stop();
        }

        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = closedPort, TimeoutMs = 500 }, tcpLogger).PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.SocketError);

        await using (var pHost = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "" }, poolLogger))
        {
            (await pHost.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
            (await pHost.TryWarmupAsync()).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        }

        await using (var pPort = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 70_000 }, poolLogger))
        {
            (await pPort.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
            (await pPort.TryWarmupAsync()).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        }

        await using (var pTimeout = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, TimeoutMs = 0 }, poolLogger))
        {
            (await pTimeout.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
            (await pTimeout.TryWarmupAsync()).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        }

        await using (var pLinger = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, LingerSeconds = 100_000 }, poolLogger))
        {
            (await pLinger.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        }

        await using (var pClosed = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = closedPort, TimeoutMs = 500 }, poolLogger))
        {
            (await pClosed.TryWarmupAsync()).Error.Code.Should().Be(PrintingErrorCodes.SocketError);
            using var canceledCts = new CancellationTokenSource();
            await canceledCts.CancelAsync();
            (await pClosed.TryWarmupAsync(canceledCts.Token)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        }

        // Connected PooledTcpPrinterClient synchronous Dispose() & async DisposeAsync() with active socket/stream
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var livePort = ((IPEndPoint)listener.LocalEndpoint).Port;
        var acceptTask = Task.Run(async () =>
        {
            using var s1 = await listener.AcceptTcpClientAsync();
            using var s2 = await listener.AcceptTcpClientAsync();
            await Task.Delay(50);
        });

        using (var pSyncDispose = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = livePort }, poolLogger))
        {
            (await pSyncDispose.TryWarmupAsync()).IsSuccess.Should().BeTrue();
            pSyncDispose.Dispose();
        }

        var pAsyncDispose = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = livePort }, poolLogger);
        (await pAsyncDispose.TryWarmupAsync()).IsSuccess.Should().BeTrue();
        await pAsyncDispose.DisposeAsync();
        await acceptTask;
        listener.Stop();

        // ResilientPrinterClient catching OperationCanceledException + logging RetryExhausted and non-idempotent skip
        var throwingInner = Substitute.For<IPrinterClient>();
        throwingInner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns<Task<Result<bool>>>(_ => throw new OperationCanceledException());
        var resCancel = new ResilientPrinterClient(throwingInner, new ResilientPrinterOptions { MaxRetries = 1 }, resLogger);
        (await resCancel.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);

        var failingInner = Substitute.For<IPrinterClient>();
        failingInner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<bool>>(Error.Unavailable(PrintingErrorCodes.SocketError, "down")));
        var resExhaust = new ResilientPrinterClient(failingInner, new ResilientPrinterOptions { MaxRetries = 0 }, resLogger);
        (await resExhaust.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.SocketError);

        var txFailInner = Substitute.For<IPrinterClient>();
        txFailInner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<bool>>(Error.Unavailable(PrintingErrorCodes.TransmissionError, "mid-stream")));
        var resSkip = new ResilientPrinterClient(txFailInner, new ResilientPrinterOptions { MaxRetries = 2 }, resLogger);
        (await resSkip.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);
    }

    [Fact]
    public async Task CoreTransportAndResilience_ExactBoundaries_LoggerMessages_And_DisposedGuards_KillMutants()
    {
        var actNullName = () => RawPrintDocument.CopyFrom([0x01], null!);
        actNullName.Should().Throw<ArgumentNullException>();

        var tcpLog = new CapturingLogger<TcpPrinterClient>();
        var poolLog = new CapturingLogger<PooledTcpPrinterClient>();
        var doc = new RawPrintDocument([0x1B, 0x40], "MutantProbe");

        // Invalid options log non-empty error messages
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "" }, tcpLog).PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 0 }, tcpLog).PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, TimeoutMs = 0 }, tcpLog).PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, LingerSeconds = 65536 }, tcpLog).PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        tcpLog.Messages.Count.Should().BeGreaterThanOrEqualTo(8);
        tcpLog.Messages.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m));

        // Exact valid boundaries Port = 1, Port = 65535, LingerSeconds = 65535 MUST NOT fail as InvalidOptions!
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 1, LingerSeconds = 65535 }).PrintAsync(doc, canceled.Token))
            .Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 65535, LingerSeconds = 65535 }).PrintAsync(doc, canceled.Token))
            .Error.Code.Should().Be(PrintingErrorCodes.Canceled);

        await using (var p1 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 1, LingerSeconds = 65535 }, poolLog))
        {
            (await p1.PrintAsync(doc, canceled.Token)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);
            (await p1.TryWarmupAsync(canceled.Token)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        }

        await using (var p65535 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 65535, LingerSeconds = 65535 }, poolLog))
        {
            (await p65535.PrintAsync(doc, canceled.Token)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);
            (await p65535.TryWarmupAsync(canceled.Token)).Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        }

        // Pooled invalid options log non-empty messages + WarmupAsync invalid options message + WarmupAsync after Dispose
        poolLog.Messages.Clear();
        await using (var pBad1 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "" }, poolLog))
        {
            (await pBad1.PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
            await pBad1.Invoking(p => p.WarmupAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Invalid pooled*");
        }

        await using (var pBad2 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 0 }, poolLog))
        {
            (await pBad2.PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        }

        await using (var pBad3 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 1, LingerSeconds = 65535, TimeoutMs = 0 }, poolLog))
        {
            (await pBad3.PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
        }

        await using (var pBad4 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 1, LingerSeconds = 65536 }, poolLog))
        {
            (await pBad4.PrintAsync(doc)).Error.Description.Should().NotBeEmpty();
            (await pBad4.TryWarmupAsync()).Error.Description.Should().NotBeEmpty();
            await pBad4.Invoking(p => p.WarmupAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Invalid pooled*");
        }

        poolLog.Messages.Should().OnlyContain(m => !string.IsNullOrWhiteSpace(m));
        poolLog.Messages.Count.Should().BeGreaterThanOrEqualTo(8);

        // WarmupAsync boundary Port=1, Port=65535, LingerSeconds=65535 with pre-canceled token throws OperationCanceledException (NOT InvalidOperationException!)
        await using (var pWarmBound1 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 1, LingerSeconds = 65535 }))
        {
            await pWarmBound1.Invoking(p => p.WarmupAsync(canceled.Token)).Should().ThrowAsync<OperationCanceledException>();
        }

        await using (var pWarmBound2 = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 65535, LingerSeconds = 65535 }))
        {
            await pWarmBound2.Invoking(p => p.WarmupAsync(canceled.Token)).Should().ThrowAsync<OperationCanceledException>();
        }

        // TryWarmupAsync Value == true & live connection + WarmupAsync after Dispose throws ObjectDisposedException
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var serverTask = Task.Run(async () =>
        {
            using var s = await listener.AcceptTcpClientAsync();
            await Task.Delay(30);
        });

        var pLive = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = port });
        var warmOk = await pLive.TryWarmupAsync();
        warmOk.IsSuccess.Should().BeTrue();
        warmOk.Value.Should().BeTrue();
        pLive.Client.Should().NotBeNull();
        await pLive.DisposeAsync();
        await pLive.Invoking(p => p.WarmupAsync()).Should().ThrowAsync<ObjectDisposedException>();
        await serverTask;
        listener.Stop();

        // TryWarmupAsync on closed port (with 3000ms timeout so Windows WSAECONNREFUSED fires before timeout) populates non-empty Error.Description
        await using (var pClosed = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = port, TimeoutMs = 3000 }))
        {
            var closedWarm = await pClosed.TryWarmupAsync();
            closedWarm.IsFailure.Should().BeTrue();
            closedWarm.Error.Description.Should().Contain("Failed to pre-establish");
        }

        // Timeout warning log messages non-empty on TcpPrinterClient & PooledTcpPrinterClient + backoff ceiling clamping
        using var stallListener = new TcpListener(IPAddress.Loopback, 0);
        stallListener.Start(1);
        var stallPort = ((IPEndPoint)stallListener.LocalEndpoint).Port;
        using var blocker1 = new TcpClient();
        using var blocker2 = new TcpClient();
        await blocker1.ConnectAsync("127.0.0.1", stallPort);
        _ = blocker2.ConnectAsync("127.0.0.1", stallPort);

        tcpLog.Messages.Clear();
        poolLog.Messages.Clear();
        (await new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = stallPort, TimeoutMs = 40 }, tcpLog).PrintAsync(doc))
            .Error.Code.Should().Be(PrintingErrorCodes.SocketError);
        tcpLog.Messages.Should().Contain(m => m.Contains("Timed out"));

        await using (var pStall = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = stallPort, TimeoutMs = 40 }, poolLog))
        {
            (await pStall.PrintAsync(doc)).Error.Code.Should().Be(PrintingErrorCodes.SocketError);
            poolLog.Messages.Should().Contain(m => m.Contains("Timed out"));
        }

        stallListener.Stop();

        var delays = new System.Collections.Generic.List<TimeSpan>();
        var inner = Substitute.For<IPrinterClient>();
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Result<bool>>(Error.Unavailable(PrintingErrorCodes.SocketError, "down")));
        var resCap = new ResilientPrinterClient(
            inner,
            new ResilientPrinterOptions
            {
                MaxRetries = 3,
                InitialDelay = TimeSpan.FromMilliseconds(50),
                MaxDelay = TimeSpan.FromMilliseconds(100),
                BackoffMultiplier = 2.0
            },
            timeProvider: new CallbackTimeProvider(delays.Add));
        (await resCap.PrintAsync(doc)).IsFailure.Should().BeTrue();
        delays.Should().Equal([TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(100)]);
    }

    private sealed class CapturingLogger<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public System.Collections.Generic.List<string> Messages { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add(formatter(state, exception));
    }

    private sealed class CallbackTimeProvider(Action<TimeSpan> onTimer) : TimeProvider
    {
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            onTimer(dueTime);
            callback(state);
            return new ImmediateTimer();
        }

        private sealed class ImmediateTimer : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
