// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.SignalR;

namespace EricksonLopez.Printing.Showcase.Levels;

public sealed class Level10EnterpriseArchitecture : ILevel
{
    public int LevelNumber => 10;

    public string Title => "Enterprise Reference Architecture & Telemetry";

    public Task RunAsync() => ExecuteAsync();

    public static Task ExecuteAsync()
    {
        Console.WriteLine("\n================================================================================");
        Console.WriteLine("  LEVEL 10: ENTERPRISE ARCHITECTURE — HARDWARE STATUS & TELEMETRY");
        Console.WriteLine("================================================================================\n");

        // 1. ESC/POS Real-Time Status Query Commands (DLE EOT n)
        Console.WriteLine("[1] Inspecting Predefined DLE EOT Status Commands (EscPosStatusCommands):");
        Console.WriteLine($"    • QueryPrinterStatus (DLE EOT 1): {Convert.ToHexString(EscPosStatusCommands.QueryPrinterStatus.Span)} (Drawer & Online status)");
        Console.WriteLine($"    • QueryOfflineCause (DLE EOT 2):  {Convert.ToHexString(EscPosStatusCommands.QueryOfflineCause.Span)} (Cover, Paper, Error status)");
        Console.WriteLine($"    • QueryErrorStatus  (DLE EOT 3):  {Convert.ToHexString(EscPosStatusCommands.QueryErrorStatus.Span)} (Cutter & Fatal error status)");
        Console.WriteLine($"    • QueryPaperSensor  (DLE EOT 4):  {Convert.ToHexString(EscPosStatusCommands.QueryPaperSensor.Span)} (Roll Near-End & Paper-Out status)\n");

        // 2. Framing Validation via EscPosStatusParser.TryParse (Rejecting Dead-Socket 0x00 Reads)
        Console.WriteLine("[2] Validating Epson DLE EOT Framing ((b & 0x93) == 0x12) via EscPosStatusParser.TryParse():");
        ReadOnlySpan<byte> deadSocketBytes = [0x00, 0x00, 0x00, 0x00];
        var deadValid = EscPosStatusParser.TryParse(deadSocketBytes, out _);
        Console.WriteLine($"    • Dead/EOF socket bytes [00 00 00 00] accepted: {deadValid} (Fail-Closed)");

        ReadOnlySpan<byte> healthyFramedBytes = [0x12, 0x12, 0x12, 0x12];
        if (EscPosStatusParser.TryParse(healthyFramedBytes, out var healthyStatus) && healthyStatus is not null)
        {
            PrintStatusRecord("HEALTHY FRAMED PRINTER", healthyStatus);
        }

        // 3. Simulating and Decoding an Alert Condition (Cover Open + Paper Out + Drawer Open + Autocutter Fault)
        Console.WriteLine("\n[3] Decoding Framed Alert Conditions (Cover Open, Paper Out, Drawer Open, Autocutter Error):");
        const byte b1Alert = 0b00011110;
        const byte b2Alert = 0b01110110;
        const byte b3Alert = 0b00011010;
        const byte b4Alert = 0b01111110;

        if (EscPosStatusParser.TryParse(b1Alert, b2Alert, b3Alert, b4Alert, out var alertStatus) && alertStatus is not null)
        {
            PrintStatusRecord("WARNING/ERROR PRINTER", alertStatus);
        }

        // 4. Testing Individual Byte Parser Methods
        Console.WriteLine("\n[4] Targeted Single-Byte Status Parsing Methods:");
        var (drawerOpen, isOffline) = EscPosStatusParser.ParsePrinterStatusByte(b1Alert);
        var (coverOpen, paperOut, hasErr) = EscPosStatusParser.ParseOfflineCauseByte(b2Alert);
        var (cutterErr, unrecov) = EscPosStatusParser.ParseErrorStatusByte(b3Alert);
        var (paperNearEnd, paperOutSensor) = EscPosStatusParser.ParsePaperSensorByte(b4Alert);

        Console.WriteLine($"    • ParsePrinterStatusByte: DrawerOpen={drawerOpen}, Offline={isOffline}, ValidFrame={EscPosStatusParser.IsValidStatusByte(b1Alert)}");
        Console.WriteLine($"    • ParseOfflineCauseByte:  CoverOpen={coverOpen}, PaperOut={paperOut}, HasError={hasErr}");
        Console.WriteLine($"    • ParseErrorStatusByte:   CutterError={cutterErr}, Unrecoverable={unrecov}");
        Console.WriteLine($"    • ParsePaperSensorByte:   PaperNearEnd={paperNearEnd}, PaperOut={paperOutSensor}\n");

        // 5. Structured Telemetry & Event IDs (Core + SignalR)
        Console.WriteLine("[5] Structured Logging Event ID Architecture (PrintingEventIds & SignalRPrintingEventIds):");
        Console.WriteLine($"    • {PrintingEventIds.TcpPrintStarted.Id}: {PrintingEventIds.TcpPrintStarted.Name}");
        Console.WriteLine($"    • {PrintingEventIds.TcpPrintSuccess.Id}: {PrintingEventIds.TcpPrintSuccess.Name}");
        Console.WriteLine($"    • {PrintingEventIds.TcpPrintFailed.Id}:  {PrintingEventIds.TcpPrintFailed.Name}");
        Console.WriteLine($"    • {PrintingEventIds.SerialPrintStarted.Id}: {PrintingEventIds.SerialPrintStarted.Name}");
        Console.WriteLine($"    • {PrintingEventIds.SerialPrintSuccess.Id}: {PrintingEventIds.SerialPrintSuccess.Name}");
        Console.WriteLine($"    • {PrintingEventIds.SerialPrintFailed.Id}:  {PrintingEventIds.SerialPrintFailed.Name}");
        Console.WriteLine($"    • {PrintingEventIds.RetryAttempt.Id}:   {PrintingEventIds.RetryAttempt.Name}");
        Console.WriteLine($"    • {PrintingEventIds.RetryExhausted.Id}: {PrintingEventIds.RetryExhausted.Name}");
        Console.WriteLine($"    • {SignalRPrintingEventIds.DispatchStarted.Id}: {SignalRPrintingEventIds.DispatchStarted.Name}");
        Console.WriteLine($"    • {SignalRPrintingEventIds.DispatchSuccess.Id}: {SignalRPrintingEventIds.DispatchSuccess.Name}");
        Console.WriteLine($"    • {SignalRPrintingEventIds.DispatchFailed.Id}:  {SignalRPrintingEventIds.DispatchFailed.Name}");
        Console.WriteLine("    ✔ Standardized Event IDs enable zero-allocation high-performance structured telemetry in production.");

        Console.WriteLine("\n✔ Level 10 completed successfully.\n");
        return Task.CompletedTask;
    }

    private static void PrintStatusRecord(string header, EscPosPrinterStatus status)
    {
        Console.WriteLine($"    === {header} ===");
        Console.WriteLine($"    • IsOnline:               {status.IsOnline}");
        Console.WriteLine($"    • IsCoverOpen:            {status.IsCoverOpen}");
        Console.WriteLine($"    • IsPaperOut:             {status.IsPaperOut}");
        Console.WriteLine($"    • IsPaperNearEnd:         {status.IsPaperNearEnd}");
        Console.WriteLine($"    • IsDrawerOpen:           {status.IsDrawerOpen}");
        Console.WriteLine($"    • HasError:               {status.HasError}");
        Console.WriteLine($"    • HasCutterError:         {status.HasCutterError}");
        Console.WriteLine($"    • HasRecoverableError:    {status.HasRecoverableError}");
        Console.WriteLine($"    • HasAutoRecoverableError:{status.HasAutoRecoverableError}");
        Console.WriteLine($"    • HasUnrecoverableError:  {status.HasUnrecoverableError}");
    }
}
