// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.Serial.Tests;

public sealed class AuditV2SerialRemediationTests
{
    [Fact]
    public void CreateConfiguredSerialPort_ValidOptions_MapsAllTenSerialOptionsAccurately()
    {
        var options = new SerialPrinterClientOptions
        {
            PortName = "COM7",
            BaudRate = 115200,
            Parity = Parity.Even,
            DataBits = 7,
            StopBits = StopBits.Two,
            Handshake = Handshake.RequestToSend,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeoutMs = 4321,
            ReadTimeoutMs = 1234
        };

        using var port = SerialPrinterClient.CreateConfiguredSerialPort(options);

        port.PortName.Should().Be("COM7");
        port.BaudRate.Should().Be(115200);
        port.Parity.Should().Be(Parity.Even);
        port.DataBits.Should().Be(7);
        port.StopBits.Should().Be(StopBits.Two);
        port.Handshake.Should().Be(Handshake.RequestToSend);
        port.DtrEnable.Should().BeTrue();
        port.RtsEnable.Should().BeTrue();
        port.WriteTimeout.Should().Be(4321);
        port.ReadTimeout.Should().Be(1234);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-2)]
    public async Task PrintAsync_InvalidWriteTimeoutMs_ReturnsInvalidOptionsValidationError(int invalidTimeout)
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions
        {
            PortName = "COM1",
            WriteTimeoutMs = invalidTimeout
        });

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "BadTimeout"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
    }

    [Fact]
    public async Task PrintAsync_InfiniteWriteTimeoutMs_SucceedsViaStreamFactory()
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions
        {
            PortName = "COM1",
            WriteTimeoutMs = Timeout.Infinite
        });
        client.StreamFactory = _ => new MemoryStream();

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InfiniteTimeoutDoc"));

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task PrintAsync_WhenPreCanceledBeforeGateAcquisition_ReturnsCanceledResultWithoutThrowing()
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "PreCanceledSerial"), cts.Token);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
    }

    [Fact]
    public async Task PrintAsync_WhenAsyncStreamWriteExceedsWriteTimeoutMs_ReturnsTimeoutResult()
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions
        {
            PortName = "COM1",
            WriteTimeoutMs = 40
        });

        client.StreamFactory = _ => new HangingWriteStream();

        var result = await client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "SerialHangDoc"));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Timeout);
    }

    [Fact]
    public async Task Dispose_WhilePrintAsyncIsInFlight_IsIdempotentAndDoesNotThrowObjectDisposedExceptionFromGateRelease()
    {
        var enteredWrite = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" });
        client.StreamFactory = _ => new GatedWriteStream(enteredWrite, allowFinish);

        var printTask = Task.Run(() => client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InFlightSerial")));
        await enteredWrite.Task;

        var disposeTask = Task.Run(() => client.Dispose());
        await Task.Delay(25);
        allowFinish.SetResult(true);

        var result = await printTask;
        await disposeTask;
        client.Dispose(); // Second Dispose is a safe no-op

        result.IsSuccess.Should().BeTrue();
        var actPostDispose = () => client.PrintAsync(new RawPrintDocument([0x01]));
        await actPostDispose.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task AddSerialPrinter_And_AddKeyedSerialPrinter_SnapshotOptionsDefensively()
    {
        SerialPrinterClientOptions? leaked1 = null;
        SerialPrinterClientOptions? leaked2 = null;
        var descriptors = new System.Collections.Generic.List<ServiceDescriptor>();

        var services = Substitute.For<IServiceCollection>();
        services.When(s => s.Add(Arg.Any<ServiceDescriptor>()))
            .Do(ci => descriptors.Add(ci.Arg<ServiceDescriptor>()));

        services.AddSerialPrinter(o =>
        {
            o.PortName = "COM8";
            o.BaudRate = 38400;
            o.Parity = Parity.Odd;
            o.DataBits = 7;
            o.StopBits = StopBits.Two;
            o.Handshake = Handshake.XOnXOff;
            o.DtrEnable = true;
            o.RtsEnable = true;
            o.WriteTimeoutMs = 2500;
            o.ReadTimeoutMs = 1500;
            leaked1 = o;
        });

        services.AddKeyedSerialPrinter("kitchen", o =>
        {
            o.PortName = "COM9";
            o.WriteTimeoutMs = 3500;
            leaked2 = o;
        });

        leaked1!.PortName = "MUTATED";
        leaked1.WriteTimeoutMs = -5;
        leaked2!.PortName = "MUTATED";
        leaked2.WriteTimeoutMs = -5;

        var sp = Substitute.For<IServiceProvider>();
        using var c1 = (SerialPrinterClient)descriptors[0].ImplementationFactory!(sp);
        using var c2 = (SerialPrinterClient)descriptors[1].KeyedImplementationFactory!(sp, "kitchen");

        SerialPrinterClientOptions? captured1 = null;
        c1.StreamFactory = opts => { captured1 = opts; return new MemoryStream(); };
        (await c1.PrintAsync(new RawPrintDocument([0x01]))).IsSuccess.Should().BeTrue();
        captured1!.PortName.Should().Be("COM8");
        captured1.BaudRate.Should().Be(38400);
        captured1.DtrEnable.Should().BeTrue();
        captured1.RtsEnable.Should().BeTrue();
        captured1.WriteTimeoutMs.Should().Be(2500);

        SerialPrinterClientOptions? captured2 = null;
        c2.StreamFactory = opts => { captured2 = opts; return new MemoryStream(); };
        (await c2.PrintAsync(new RawPrintDocument([0x01]))).IsSuccess.Should().BeTrue();
        captured2!.PortName.Should().Be("COM9");
        captured2.WriteTimeoutMs.Should().Be(3500);

        // Exercise diagnostic logger branches on empty doc, invalid WriteTimeoutMs, access denied, watchdog timeout, and ArgumentException
        var logger = Substitute.For<Microsoft.Extensions.Logging.ILogger<SerialPrinterClient>>();
        logger.IsEnabled(Arg.Any<Microsoft.Extensions.Logging.LogLevel>()).Returns(true);
        using var loggedEmpty = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" }, logger);
        (await loggedEmpty.PrintAsync(new RawPrintDocument([]))).IsSuccess.Should().BeTrue();

        using var loggedBadTimeout = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1", WriteTimeoutMs = 0 }, logger);
        (await loggedBadTimeout.PrintAsync(new RawPrintDocument([0x01]))).Error.Code.Should().Be(PrintingErrorCodes.InvalidOptions);
        logger.Received(1).Log(
            Microsoft.Extensions.Logging.LogLevel.Error,
            Arg.Any<Microsoft.Extensions.Logging.EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Invalid WriteTimeoutMs")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        using var loggedDenied = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" }, logger)
        {
            StreamFactory = _ => throw new UnauthorizedAccessException("locked")
        };
        (await loggedDenied.PrintAsync(new RawPrintDocument([0x01]))).Error.Code.Should().Be(PrintingErrorCodes.SerialAccessDenied);

        using var loggedHang = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1", WriteTimeoutMs = 40 }, logger)
        {
            StreamFactory = _ => new HangingWriteStream()
        };
        (await loggedHang.PrintAsync(new RawPrintDocument([0x01]))).Error.Code.Should().Be(PrintingErrorCodes.Timeout);
        logger.Received(1).Log(
            Microsoft.Extensions.Logging.LogLevel.Warning,
            Arg.Any<Microsoft.Extensions.Logging.EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("after 40ms")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());

        using var loggedArg = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "" }, logger)
        {
            StreamFactory = _ => throw new ArgumentException("bad port")
        };
        (await loggedArg.PrintAsync(new RawPrintDocument([0x01]))).Error.Code.Should().Be(PrintingErrorCodes.InvalidPortName);
    }

    [Fact]
    public async Task PrintAsync_DisposedClientWithEmptyDocument_ThrowsObjectDisposedExceptionImmediately()
    {
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" });
        client.Dispose();

        var act = () => client.PrintAsync(new RawPrintDocument(Array.Empty<byte>(), "EmptyAfterDispose"));

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task PrintAsync_WithPositiveWriteTimeout_WhenCallerCancelsMidWrite_ReturnsCanceledNotTimeout()
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions
        {
            PortName = "COM1",
            WriteTimeoutMs = 5000
        });
        using var cts = new CancellationTokenSource();
        var enteredWrite = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        client.StreamFactory = _ => new SignalingHangingWriteStream(enteredWrite);

        var printTask = client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "CancelMidWrite"), cts.Token);
        await enteredWrite.Task;
        cts.Cancel();

        var result = await printTask;

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
    }

    [Fact]
    public async Task PrintAsync_QueuedBehindInFlightWhenDisposeStarts_ThrowsObjectDisposedExceptionAfterGateAcquired()
    {
        var enteredWrite = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" });
        var callCount = 0;
        client.StreamFactory = _ =>
        {
            callCount++;
            return callCount == 1
                ? new GatedWriteStream(enteredWrite, allowFinish)
                : new MemoryStream();
        };

        var inFlightTask = Task.Run(() => client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InFlight")));
        await enteredWrite.Task;

        var queuedTask = Task.Run(() => client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "Queued")));
        await Task.Delay(30);

        var disposeTask = Task.Run(() => client.Dispose());
        await Task.Delay(30);

        allowFinish.SetResult(true);

        var inFlightResult = await inFlightTask;
        inFlightResult.IsSuccess.Should().BeTrue();

        var queuedAct = async () => await queuedTask;
        await queuedAct.Should().ThrowAsync<ObjectDisposedException>();
        await disposeTask;
    }

    [Fact]
    public async Task PrintAsync_WhenInFlightDisposeOccursAndStreamThrowsObjectDisposed_RethrowsObjectDisposedException()
    {
        var enteredWrite = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowFinish = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1" });
        client.StreamFactory = _ => new ThrowingOnFinishWriteStream(enteredWrite, allowFinish);

        var inFlightTask = Task.Run(() => client.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InFlightDisposed")));
        await enteredWrite.Task;

        var disposeTask = Task.Run(() => client.Dispose());
        await Task.Delay(30);

        allowFinish.SetResult(true);

        var act = async () => await inFlightTask;
        await act.Should().ThrowAsync<ObjectDisposedException>();
        await disposeTask;
    }

    private sealed class SignalingHangingWriteStream(TaskCompletionSource<bool> entered) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            entered.TrySetResult(true);
            await Task.Delay(5000, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class ThrowingOnFinishWriteStream(TaskCompletionSource<bool> entered, TaskCompletionSource<bool> finish) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            entered.TrySetResult(true);
            await finish.Task.ConfigureAwait(false);
            throw new ObjectDisposedException("UnderlyingPortStream");
        }
    }

    private sealed class HangingWriteStream : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class GatedWriteStream(TaskCompletionSource<bool> entered, TaskCompletionSource<bool> finish) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) { }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            entered.TrySetResult(true);
            await finish.Task.ConfigureAwait(false);
        }
    }
}
