// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.Tests;

public sealed class TcpPrinterClientTests
{
    [Fact]
    public void Constructor_NullOptions_ThrowsArgumentNullException()
    {
        var act = () => new TcpPrinterClient(null!);
        act.Should().Throw<ArgumentNullException>().WithParameterName("options");
    }

    [Fact]
    public async Task PrintAsync_EmptyDocument_ReturnsSuccessImmediately()
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions());
        var doc = new RawPrintDocument(Array.Empty<byte>());

        var result = await client.PrintAsync(doc);

        result.IsSuccess.Should().BeTrue();
        result.Value.Should().BeTrue();
    }

    [Fact]
    public async Task PrintAsync_NullDocument_ThrowsArgumentNullException()
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions());
        var act = () => client.PrintAsync(null!);
        await act.Should().ThrowAsync<ArgumentNullException>();
    }

    [Fact]
    public async Task PrintAsync_ValidTcpServer_SendsExactPayloadAndReturnsSuccess()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var serverTask = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                using var stream = serverClient.GetStream();
                var buffer = new byte[100];
                var bytesRead = await stream.ReadAsync(buffer);
                return buffer[..bytesRead];
            });

            var logger = Substitute.For<ILogger<TcpPrinterClient>>();
            logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 3000
            }, logger);

            byte[] payload = [0x1B, 0x40, 0x54, 0x45, 0x53, 0x54]; // ESC @ TEST
            var doc = new RawPrintDocument(payload, "TestJob");

            var result = await client.PrintAsync(doc);
            var receivedBytes = await serverTask;

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeTrue();
            receivedBytes.Should().BeEquivalentTo(payload);

            logger.Received(1).Log(
                LogLevel.Information,
                Arg.Any<EventId>(),
                Arg.Is<object>(o => o.ToString()!.Contains("Initiating print job")),
                Arg.Any<Exception?>(),
                Arg.Any<Func<object, Exception?, string>>());

            logger.Received(1).Log(
                LogLevel.Information,
                Arg.Any<EventId>(),
                Arg.Is<object>(o => o.ToString()!.Contains("Successfully completed print job")),
                Arg.Any<Exception?>(),
                Arg.Any<Func<object, Exception?, string>>());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task PrintAsync_UnreachableHost_ReturnsSocketErrorWithSpecificCode()
    {
        var logger = Substitute.For<ILogger<TcpPrinterClient>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "invalid_host_that_does_not_exist",
            Port = 9100,
            TimeoutMs = 5000
        }, logger);

        var doc = new RawPrintDocument(Encoding.UTF8.GetBytes("Test"));

        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("Printer.SocketError");
        result.Error.Description.Should().StartWith("Failed to connect to printer at 'invalid_host_that_does_not_exist:9100':");

        logger.Received(1).Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Socket error connecting to TCP printer")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task PrintAsync_WithLogger_EmptyDocument_LogsDebugMessage()
    {
        var logger = Substitute.For<ILogger<TcpPrinterClient>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "192.168.1.10",
            Port = 9100
        }, logger);
        var doc = new RawPrintDocument(Array.Empty<byte>(), "EmptyDoc");

        var result = await client.PrintAsync(doc);

        result.IsSuccess.Should().BeTrue();
        logger.Received(1).Log(
            LogLevel.Debug,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("Empty print document")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task PrintAsync_WhenConnectingTimesOut_ReturnsTimeoutError()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start(1);
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var backlogFiller1 = new TcpClient();
        using var backlogFiller2 = new TcpClient();

        try
        {
            await backlogFiller1.ConnectAsync(IPAddress.Loopback, port);
            _ = backlogFiller2.ConnectAsync(IPAddress.Loopback, port);

            var logger = Substitute.For<ILogger<TcpPrinterClient>>();
            logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 25
            }, logger);

            var doc = new RawPrintDocument([0x1B, 0x40], "TimeoutDoc");

            var result = await client.PrintAsync(doc);

            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().BeOneOf("Printer.Timeout", "Printer.SocketError");

            if (result.Error.Code == "Printer.Timeout")
            {
                logger.Received(1).Log(
                    LogLevel.Warning,
                    Arg.Any<EventId>(),
                    Arg.Is<object>(o => o.ToString()!.Contains("Timed out after")),
                    Arg.Any<Exception?>(),
                    Arg.Any<Func<object, Exception?, string>>());
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void CreateTcpClient_SocketOptions_ConfiguredCorrectly()
    {
        var clientLingerZero = new TcpPrinterClient(new TcpPrinterClientOptions { LingerSeconds = 0, NoDelay = true });
        using var tcpClientZero = clientLingerZero.CreateTcpClient();
        tcpClientZero.NoDelay.Should().BeTrue();
        tcpClientZero.LingerState.Should().NotBeNull();
        tcpClientZero.LingerState!.Enabled.Should().BeTrue();
        tcpClientZero.LingerState.LingerTime.Should().Be(0);

        var clientLingerPos = new TcpPrinterClient(new TcpPrinterClientOptions { LingerSeconds = 5, NoDelay = false });
        using var tcpClientPos = clientLingerPos.CreateTcpClient();
        tcpClientPos.NoDelay.Should().BeFalse();
        tcpClientPos.LingerState.Should().NotBeNull();
        tcpClientPos.LingerState!.Enabled.Should().BeTrue();
        tcpClientPos.LingerState.LingerTime.Should().Be(5);

        var clientLingerNeg = new TcpPrinterClient(new TcpPrinterClientOptions { LingerSeconds = -1 });
        using var tcpClientNeg = clientLingerNeg.CreateTcpClient();
        (tcpClientNeg.LingerState == null || !tcpClientNeg.LingerState.Enabled).Should().BeTrue();
    }

    [Fact]
    public async Task PrintAsync_TransmissionError_ReturnsTransmissionErrorCode()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            _ = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                using var stream = serverClient.GetStream();
                var buffer = new byte[10];
                _ = await stream.ReadAsync(buffer);
            });

            var logger = Substitute.For<ILogger<TcpPrinterClient>>();
            logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 3000
            }, logger);

            var throwingDoc = new ThrowingPrintDocument();

            var result = await client.PrintAsync(throwingDoc);

            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().Be("Printer.TransmissionError");
            result.Error.Description.Should().Contain("Simulated network stream broken");

            logger.Received(1).Log(
                LogLevel.Error,
                Arg.Any<EventId>(),
                Arg.Is<object>(o => o.ToString()!.Contains("Network I/O transmission error")),
                Arg.Any<Exception?>(),
                Arg.Any<Func<object, Exception?, string>>());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task PrintAsync_WhenCallerCancellationTokenIsCanceled_ReturnsCanceledErrorCode()
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = 9100,
            TimeoutMs = 5000
        });

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var doc = new RawPrintDocument([0x1B, 0x40], "CanceledDoc");
        var result = await client.PrintAsync(doc, cts.Token);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
        result.Error.Description.Should().Be("Print operation was canceled by the caller.");
    }

    [Fact]
    public async Task PrintAsync_WithSynchronizationContext_FlushesStreamAndUsesConfigureAwaitFalse()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var serverTask = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                using var stream = serverClient.GetStream();
                var buffer = new byte[100];
                _ = await stream.ReadAsync(buffer);
            });

            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 3000
            });

            var flushCount = 0;
            var syncContext = new DisallowingSynchronizationContext();
            client.StreamFactory = c => new FlushTrackingStream(c.GetStream(), () => flushCount++, syncContextToSet: syncContext);

            var result = await Task.Run(async () =>
            {
                SynchronizationContext.SetSynchronizationContext(syncContext);
                try
                {
                    var doc = new YieldingPrintDocument([0x1B, 0x40], "YieldingDoc", syncContextToSet: syncContext);
                    return await client.PrintAsync(doc).ConfigureAwait(false);
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(null);
                }
            });

            result.IsSuccess.Should().BeTrue();
            result.Value.Should().BeTrue();
            flushCount.Should().Be(1);
            syncContext.WasViolated.Should().BeFalse();

            await serverTask;
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task PrintAsync_WhenOperationExceedsTimeoutMs_ReturnsTimeoutError()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            _ = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                var b = new byte[100];
                while (await serverClient.GetStream().ReadAsync(b) > 0) { }
            });

            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 50
            });

            var result = await client.PrintAsync(new HangingPrintDocument());
            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().Be(PrintingErrorCodes.Timeout);
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class ThrowingPrintDocument : IPrintDocument
    {
        public string DocumentName => "ThrowingDoc";
        public bool IsEmpty => false;
        public byte[] GetBytes() => [0x1B, 0x40];
        public ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken = default)
            => ValueTask.FromException(new IOException("Simulated network stream broken"));
    }
}
