// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing;
using EricksonLopez.Printing.Serial;
using EricksonLopez.Result;
using Xunit;

namespace EricksonLopez.Printing.Serial.Tests;

public sealed class Milestone6SerialRemediationRegressionTests
{
    [Fact]
    public async Task SerialPrinterClient_IOException_MapsToPrintingErrorCodesTransmissionError()
    {
        // Issue FIND-IDEM-01: SerialPrinterClient used "Printer.SerialIoError", causing
        // ResilientPrinterClient to retry non-idempotent documents upon transmission failure.
        // Remediated: Maps directly to PrintingErrorCodes.TransmissionError.
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM8" });
        client.StreamFactory = _ => throw new IOException("Serial port read/write timeout or broken connection");

        var doc = new RawPrintDocument([0x1B, 0x40], "SerialTestDoc");
        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);
    }

    [Fact]
    public async Task SerialPrinterClient_TimeoutException_MapsToPrintingErrorCodesTimeout()
    {
        // Issue: SerialPrinterClient used "Printer.SerialTimeout" instead of standard PrintingErrorCodes.Timeout.
        // Remediated: Maps directly to PrintingErrorCodes.Timeout.
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM8" });
        client.StreamFactory = _ => throw new TimeoutException("Serial buffer timeout");

        var doc = new RawPrintDocument([0x1B, 0x40], "SerialTimeoutDoc");
        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Timeout);
    }

    [Fact]
    public async Task SerialPrinterClient_OperationCanceledException_MapsToPrintingErrorCodesCanceled()
    {
        // Issue FIND-IDEM-05: SerialPrinterClient did not catch OperationCanceledException in stream writing.
        // Remediated: Catches OperationCanceledException and returns Result.Failure with PrintingErrorCodes.Canceled.
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM8" });
        client.StreamFactory = _ => throw new OperationCanceledException("Operation was canceled");

        var doc = new RawPrintDocument([0x1B, 0x40], "CanceledDoc");
        var result = await client.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
    }

    [Fact]
    public void SerialPrinterClient_Dispose_DisposesGateSemaphore()
    {
        // Issue CONC-03 / BUG-MEM-02: SemaphoreSlim _gate was never disposed, leaking native OS synchronization handles.
        // Remediated: Dispose() now disposes _gate.
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM8" });
        var gateField = typeof(SerialPrinterClient).GetField("_gate", BindingFlags.NonPublic | BindingFlags.Instance);
        gateField.Should().NotBeNull();

        var gate = (SemaphoreSlim)gateField!.GetValue(client)!;
        gate.Should().NotBeNull();

        client.Dispose();

        // Attempting to wait on a disposed SemaphoreSlim throws ObjectDisposedException
        var act = () => gate.Wait(0);
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void SerialPrinterClient_DoubleDispose_IsSafeAndIdempotent()
    {
        var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM8" });
        var act = () =>
        {
            client.Dispose();
            client.Dispose();
        };

        act.Should().NotThrow();
    }

    [Fact]
    public async Task ResilientPrinterClient_SerialClient_NonIdempotentJob_DoesNotRetryOnTransmissionError()
    {
        // Critical FIND-IDEM-01: SerialPrinterClient used "Printer.SerialIoError" instead of
        // PrintingErrorCodes.TransmissionError, bypassing ShouldSkipNonIdempotentRetry.
        // Remediated: IOException maps to PrintingErrorCodes.TransmissionError, preventing duplicate printing.
        var serialClient = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM7" });
        var invocationCount = 0;
        serialClient.StreamFactory = _ =>
        {
            invocationCount++;
            throw new IOException("Simulated serial bus drop mid-transmission");
        };

        var resilientOptions = new ResilientPrinterOptions
        {
            MaxRetries = 3,
            InitialDelay = TimeSpan.FromMilliseconds(5),
            BackoffMultiplier = 1.5,
            RetryOnTransmissionError = false // Enforce physical idempotency guard
        };

        var resilientClient = new ResilientPrinterClient(serialClient, resilientOptions);
        var nonIdempotentDoc = new RawPrintDocument([0x1B, 0x40, 0x41], "FiscalReceipt", isIdempotent: false);

        var result = await resilientClient.PrintAsync(nonIdempotentDoc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);
        // CRITICAL INVARIANT: Exact 1 attempt! No retries were performed!
        invocationCount.Should().Be(1);
    }
}
