<!-- Copyright © Erickson Lopez. MIT License. -->
# Production Cookbook — EricksonLopez.Printing

This cookbook contains complete, compilable `.NET 10 LTS` (`net10.0`) recipes for thermal receipt and industrial label printing, derived exclusively from the verified public API in [docs/showcase/api-inventory.md](showcase/api-inventory.md).

---

## Recipe Index

1. [Recipe 1: High-Volume POS Printing with Persistent Socket Pooling](#recipe-1-high-volume-pos-printing-with-persistent-socket-pooling)
2. [Recipe 2: Complete Retail Fiscal Receipt with Taxes, Drawer Kick, and Cutting](#recipe-2-complete-retail-fiscal-receipt-with-taxes-drawer-kick-and-cutting)
3. [Recipe 3: Industrial Logistics Pallet Label in ZPL II with GS1-128 and QR](#recipe-3-industrial-logistics-pallet-label-in-zpl-ii-with-gs1-128-and-qr)
4. [Recipe 4: Monochrome BMP Logo Printing with Floyd-Steinberg Dithering](#recipe-4-monochrome-bmp-logo-printing-with-floyd-steinberg-dithering)
5. [Recipe 5: RS-232 / Virtual COM Port Serial Printing with Concurrency Safety](#recipe-5-rs-232--virtual-com-port-serial-printing-with-concurrency-safety)
6. [Recipe 6: Resilience Retries with Physical Idempotency Protection](#recipe-6-resilience-retries-with-physical-idempotency-protection)
7. [Recipe 7: Distributed Multi-Tenant Cloud-to-Edge Dispatch with ASP.NET Core SignalR](#recipe-7-distributed-multi-tenant-cloud-to-edge-dispatch-with-aspnet-core-signalr)
8. [Recipe 8: Real-Time Hardware Readiness Auditing with DLE EOT Telemetry](#recipe-8-real-time-hardware-readiness-auditing-with-dle-eot-telemetry)
9. [Recipe 9: Multi-Printer Dependency Injection with Keyed Services](#recipe-9-multi-printer-dependency-injection-with-keyed-services)
10. [Recipe 10: Preventing ZPL Command Injection in Dynamic Untrusted Input](#recipe-10-preventing-zpl-command-injection-in-dynamic-untrusted-input)
11. [Recipe 11: Native AOT Configuration and Telemetry Serialization with JsonSerializerContext](#recipe-11-native-aot-configuration-and-telemetry-serialization-with-jsonserializercontext)
12. [Recipe 12: Multilingual Code-Page Synchronization and Function-B Feed-and-Cut](#recipe-12-multilingual-code-page-synchronization-and-function-b-feed-and-cut)

---

## Recipe 1: High-Volume POS Printing with Persistent Socket Pooling

### Problem
In high-throughput retail checkout environments, opening and closing raw TCP sockets (`new TcpClient()`) for every receipt introduces TCP handshake latency and exhausts ephemeral OS ports (`TIME_WAIT` buildup), while concurrent threads can collide on single-socket printer firmware.

### Solution
Use `PooledTcpPrinterClient` with `TryWarmupAsync()` at startup. It maintains a persistent socket across print jobs, serializes transmission via `SemaphoreSlim(1, 1)`, and reconnects transparently if the socket drops.

### Complete Code
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;

public sealed class HighVolumePrintingService : IAsyncDisposable
{
    private readonly PooledTcpPrinterClient _client;

    public HighVolumePrintingService(string printerIp, int port = 9100)
    {
        var options = new TcpPrinterClientOptions
        {
            Host = printerIp,
            Port = port,
            TimeoutMs = 3000,
            NoDelay = true,
            LingerSeconds = 0
        };

        _client = new PooledTcpPrinterClient(options);
    }

    public async Task<bool> WarmupAsync(CancellationToken ct)
    {
        var result = await _client.TryWarmupAsync(ct);
        return result.IsSuccess;
    }

    public async Task PrintFastTicketAsync(string orderId, decimal total, CancellationToken ct)
    {
        using var builder = new EscPosBuilder();
        builder.Initialize()
               .Align(EscPosAlignment.Center)
               .Bold(true)
               .Line("EXPRESS CHECKOUT")
               .Bold(false)
               .TableRow($"Order #{orderId}", $"${total:F2}", 32)
               .Feed(2)
               .Cut();

        var document = builder.Build($"Ticket-{orderId}", idempotencyKey: orderId);
        var result = await _client.PrintAsync(document, ct);

        if (result.IsFailure)
        {
            Console.WriteLine($"[Error] Print failed for {orderId}: [{result.Error.Code}] {result.Error.Description}");
        }
    }

    public ValueTask DisposeAsync() => _client.DisposeAsync();
}
```

### Explanation
1. `NoDelay = true` disables Nagle buffering so small ESC/POS frames transmit immediately.
2. `TryWarmupAsync` pre-establishes the TCP connection using non-throwing `Result<bool>` semantics.
3. `PrintAsync` acquires an internal `SemaphoreSlim(1, 1)` gate, verifies socket health, streams `IPrintDocument.WriteToAsync`, and releases the gate deterministically.

### Best Practices
- Register `PooledTcpPrinterClient` as a `Singleton` in DI (`AddPooledTcpPrinter` or `AddKeyedPooledTcpPrinter`) so socket pooling spans the entire application lifetime.
- Dispose the client cleanly via `await using` or DI container shutdown; late calls after disposal deterministically throw `ObjectDisposedException`.

### Common Pitfalls
- Creating a `new PooledTcpPrinterClient` per HTTP request defeats connection pooling and leaks sockets until disposed.
- Ignoring `result.IsFailure` hides `Printer.SocketError` and `Printer.InvalidOptions` diagnostics.

---

## Recipe 2: Complete Retail Fiscal Receipt with Taxes, Drawer Kick, and Cutting

### Problem
Point-of-sale checkout receipts require centered headers, aligned itemized columns, double-underlined totals, verification QR codes, cash drawer solenoid triggers, and clean paper cuts.

### Solution
Compose the receipt fluently with `EscPosBuilder` chaining `.Align()`, `.FontSize()`, `.TableRow()`, `.Underline()`, `.QrCode()`, `.OpenCashDrawer()`, `.Feed()`, and `.Cut()`.

### Complete Code
```csharp
using System;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;

public static class FiscalReceiptFactory
{
    public static IPrintDocument CreateReceipt(string invoiceNumber, (string Item, decimal Price)[] items, decimal taxRate)
    {
        using var builder = new EscPosBuilder();

        builder.Initialize()
               .Align(EscPosAlignment.Center)
               .Bold(true)
               .FontSize(widthMultiplier: 2, heightMultiplier: 2)
               .Line("NEAPOLITAN PIZZERIA")
               .FontSize(widthMultiplier: 1, heightMultiplier: 1)
               .Bold(false)
               .Line("VAT ID: US-12345678")
               .Line("123 Main Street, Suite 4B")
               .Divider(42, '=')
               .Align(EscPosAlignment.Left);

        decimal subtotal = 0;
        foreach (var (item, price) in items)
        {
            builder.TableRow(item, $"${price:F2}", 42, fillChar: '.');
            subtotal += price;
        }

        var tax = subtotal * taxRate;
        var total = subtotal + tax;

        builder.Divider(42, '-')
               .TableRow("Subtotal", $"${subtotal:F2}", 42)
               .TableRow($"Sales Tax ({taxRate * 100:F0}%)", $"${tax:F2}", 42)
               .Divider(42, '=')
               .Bold(true)
               .Underline(EscPosUnderline.DoubleDot)
               .TableRow("TOTAL DUE", $"${total:F2}", 42)
               .Underline(EscPosUnderline.None)
               .Bold(false)
               .Feed(1)
               .Align(EscPosAlignment.Center)
               .Line("Scan to verify receipt:")
               .QrCode($"https://billing.example.com/verify?num={invoiceNumber}", moduleSize: 5, errorCorrection: EscPosQrErrorCorrection.M)
               .Feed(1)
               .Line("Thank you for your business!")
               .OpenCashDrawer()
               .Feed(3)
               .Cut(partial: false);

        return builder.Build($"Invoice-{invoiceNumber}", idempotencyKey: invoiceNumber);
    }
}
```

### Explanation
1. `using var builder = new EscPosBuilder()` rents pooled memory blocks from `RecyclableMemoryStreamManager` and returns them on disposal.
2. `TableRow(..., fillChar: '.')` calculates padding dynamically between left and right columns.
3. `OpenCashDrawer()` emits `ESC p 0 25 250` on RJ11 pin 2; `Feed(3)` advances paper past the physical cutter blade before `Cut()`.

### Best Practices
- Always wrap `EscPosBuilder` in `using` and return the immutable `IPrintDocument` produced by `Build(...)`.
- Leave `isIdempotent` at its default `false` for cash-drawer/fiscal receipts so mid-stream failures do not trigger duplicate drawer kicks or paper tickets.

### Common Pitfalls
- Calling `Cut()` without `Feed(2..3)` slices the final printed lines because the thermal cutter sits above the printhead.
- Sharing a single `EscPosBuilder` instance across concurrent threads corrupts bytecode ordering.

---

## Recipe 3: Industrial Logistics Pallet Label in ZPL II with GS1-128 and QR

### Problem
Warehouse fulfillment centers need deterministic Zebra ZPL II pallet labels specifying explicit label dimensions, geometric borders, typed fonts, Code 128 tracking barcodes, EAN-13 item codes, and digital QR manifests.

### Solution
Use `ZplBuilder` with `LabelDimensions()`, `Box()`, `Circle()`, `Text()`, `BarcodeCode128()`, `BarcodeEan13()`, and `QrCode()`.

### Complete Code
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.Zpl;

public static class PalletLabelGenerator
{
    public static IPrintDocument GenerateSsccLabel(string sscc18, string destinationHub, string gtin12)
    {
        var zpl = new ZplBuilder(safeMode: true);

        zpl.LabelDimensions(width: 800, length: 1200)
           .Box(x: 20, y: 20, width: 760, height: 1160, borderThickness: 4)
           .Box(x: 20, y: 160, width: 760, height: 4, borderThickness: 4)
           .Box(x: 20, y: 500, width: 760, height: 4, borderThickness: 4)
           .Text(40, 40, "ORIGIN: CENTRAL LOGISTICS HUB", ZplFont.Font0, height: 25, width: 25)
           .Text(40, 75, "CARRIER: TRANS-EXPRESS FREIGHT", ZplFont.Font0, height: 25, width: 25)
           .Text(40, 180, "FINAL DESTINATION:", ZplFont.Font0, height: 25, width: 25)
           .Text(40, 220, destinationHub, ZplFont.Font0, height: 45, width: 45)
           .Circle(x: 640, y: 220, diameter: 100, borderThickness: 3)
           .Text(660, 255, "QC OK", ZplFont.Font0, height: 25, width: 25)
           .Text(40, 520, "SSCC (00):", ZplFont.Font0, height: 22, width: 22)
           .BarcodeCode128(x: 40, y: 560, data: sscc18, height: 120, showText: true)
           .Text(40, 740, "MASTER GTIN-13:", ZplFont.Font0, height: 22, width: 22)
           .BarcodeEan13(x: 40, y: 775, data: gtin12, height: 75, showText: true)
           .QrCode(x: 520, y: 780, data: $"https://wms.example.com/sscc/{sscc18}", magnification: 6, ZplOrientation.Normal, 'Q');

        return zpl.Build($"Pallet-{sscc18}", idempotencyKey: sscc18, isIdempotent: true);
    }
}
```

### Explanation
1. `ZplBuilder` starts with `^XA` and appends `^XZ` during `Build(...)`, returning a thread-safe `ZplPrintDocument` with lock-free UTF-8 byte caching.
2. `LabelDimensions(800, 1200)` emits `^PW800^LL1200` for 4x6-inch 203 DPI label stock.
3. `Text()` automatically escapes `^`, `~`, and control bytes using `ZplSanitizer.EscapeForFieldHex`.

### Best Practices
- Enable `safeMode: true` whenever label strings originate from external orders or user inputs.
- Pass `isIdempotent: true` for barcoded shipping labels only when reprint duplicates are acceptable or deduplicated downstream.

### Common Pitfalls
- Passing `^` or `~` inside `BarcodeCode128`/`BarcodeCode39` throws `ArgumentException`; sanitize external barcode strings first with `ZplSanitizer.SanitizeBarcodeData`.
- Supplying a 13-digit EAN-13 with an invalid check digit throws `ArgumentException`.

---

## Recipe 4: Monochrome BMP Logo Printing with Floyd-Steinberg Dithering

### Problem
Thermal receipt printers require 1-bit monochrome `GS v 0` raster graphics, while standard image libraries (`SkiaSharp`, `System.Drawing`) pull native C++ binaries that break Alpine Linux containers and Native AOT trimming.

### Solution
Use `EricksonLopez.Printing.EscPos.Imaging` (`Image` or `RasterImage`). In `v2.0.0`, image extensions route validated raster commands via an internal channel, remaining compatible with the default `safeMode: true`.

### Complete Code
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;

public static class BrandedReceiptPrinter
{
    public static IPrintDocument CreateBrandedReceipt(byte[] logoBmpBytes, string storeName)
    {
        // Default safeMode: true permits validated .Image() and .RasterImage() calls
        using var builder = new EscPosBuilder(safeMode: true);

        builder.Initialize()
               .Align(EscPosAlignment.Center)
               .Image(logoBmpBytes, EscPosDitherAlgorithm.FloydSteinberg, scale: 0)
               .Feed(1)
               .Bold(true)
               .Line(storeName)
               .Bold(false)
               .Divider(32, '-')
               .Line("Thank you for shopping with us!")
               .Feed(2)
               .Cut();

        return builder.Build("BrandedReceipt");
    }
}
```

### Explanation
1. `MonochromeBitmapConverter.ConvertBmpToPacked1Bit` validates the 24-bit/32-bit `BI_RGB` BMP header (`<= 8192` px) and runs a 2-line sliding-window Floyd-Steinberg pass using `ArrayPool<int>.Shared`.
2. `EscPosImageBuilderExtensions.Image` builds the `GS v 0` frame and appends it through `EscPosBuilder`'s trusted raster channel without disabling `safeMode` for text inputs.

### Best Practices
- Pre-convert static store logos once at startup via `MonochromeBitmapConverter.ConvertBmpToPacked1Bit` and embed them on receipts with `.RasterImage(...)` to avoid re-dithering on every checkout.
- Use `EscPosDitherAlgorithm.Threshold` for crisp vector logos and `FloydSteinberg` for photographic shading.

### Common Pitfalls
- Supplying PNG/JPEG/compressed BMP bytes directly to `.Image(byte[])` throws `ArgumentException` or `NotSupportedException`; decode to raw RGB/RGBA pixels first and call the pixel-span overload or `ConvertRgbaToPacked1Bit`.
- Passing images exceeding `MonochromeBitmapConverter.MaxDimension` (`8192`) throws `InvalidDataException`.

---

## Recipe 5: RS-232 / Virtual COM Port Serial Printing with Concurrency Safety

### Problem
Physical RS-232 and USB-CDC virtual COM ports are exclusive OS resources; concurrent writes from multiple threads interleave bytes or throw `UnauthorizedAccessException`.

### Solution
Use `SerialPrinterClient` from `EricksonLopez.Printing.Serial`, which serializes all transmissions with `SemaphoreSlim(1, 1)` and converts all OS/serial exceptions into `Result<bool>` failures.

### Complete Code
```csharp
using System;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.Serial;

public sealed class SerialPosPrinterService : IDisposable
{
    private readonly SerialPrinterClient _serialClient;

    public SerialPosPrinterService(string comPort = "COM1", int baudRate = 115200)
    {
        var options = new SerialPrinterClientOptions
        {
            PortName = comPort,
            BaudRate = baudRate,
            Parity = Parity.None,
            DataBits = 8,
            StopBits = StopBits.One,
            Handshake = Handshake.RequestToSend,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeoutMs = 3000,
            ReadTimeoutMs = 1500
        };

        _serialClient = new SerialPrinterClient(options);
    }

    public async Task<bool> PrintDocumentAsync(IPrintDocument document, CancellationToken ct)
    {
        var result = await _serialClient.PrintAsync(document, ct);
        if (result.IsFailure)
        {
            Console.WriteLine($"[Serial Error] [{result.Error.Code}] {result.Error.Description}");
            return false;
        }

        return true;
    }

    public void Dispose() => _serialClient.Dispose();
}
```

### Explanation
1. `SerialPrinterClient` opens the configured `SerialPort`, enforces `WriteTimeoutMs` via a linked `CancellationTokenSource` watchdog, writes the payload, and closes the port deterministically.
2. OS exceptions (`UnauthorizedAccessException`, `IOException`, `TimeoutException`, `ArgumentException`, `InvalidOperationException`) are mapped to `PrintingErrorCodes.SerialAccessDenied`, `TransmissionError`, `Timeout`, `InvalidPortName`, and `SerialInvalidState`.

### Best Practices
- Register `SerialPrinterClient` as a `Singleton` (`AddSerialPrinter` / `AddKeyedSerialPrinter`) so only one instance manages a given COM port.
- Enable `DtrEnable = true` when targeting USB-CDC virtual COM thermal printers that require DTR assertion before accepting bytes.

### Common Pitfalls
- Configuring `WriteTimeoutMs = 0` fails upfront validation with `PrintingErrorCodes.InvalidOptions` (use positive milliseconds or `Timeout.Infinite`).
- Leaving a serial monitor tool open on the same COM port triggers `PrintingErrorCodes.SerialAccessDenied`.

---

## Recipe 6: Resilience Retries with Physical Idempotency Protection

### Problem
Wireless thermal printers experience transient connection drops, yet blindly retrying after bytes have started streaming over a TCP socket prints duplicate physical receipts.

### Solution
Wrap any `IPrinterClient` with `.WithRetry(...)` (`ResilientPrinterClient`), keeping `RetryOnTransmissionError = false` so connection failures retry with bounded exponential backoff + jitter while mid-stream transmission drops abort immediately for non-idempotent documents.

### Complete Code
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using Microsoft.Extensions.Logging;

public static class PrintingPipelineFactory
{
    public static IPrinterClient CreateResilientPrinter(
        string printerIp,
        ILogger<ResilientPrinterClient>? logger = null)
    {
        var tcpOptions = new TcpPrinterClientOptions
        {
            Host = printerIp,
            Port = 9100,
            TimeoutMs = 4000
        };

        var baseClient = new PooledTcpPrinterClient(tcpOptions);

        return baseClient.WithRetry(
            retryOptions =>
            {
                retryOptions.MaxRetries = 3;
                retryOptions.InitialDelay = TimeSpan.FromMilliseconds(200);
                retryOptions.MaxDelay = TimeSpan.FromSeconds(2);
                retryOptions.BackoffMultiplier = 2.0;
                retryOptions.RetryOnTransmissionError = false;
                retryOptions.UseJitter = true;
            },
            logger: logger,
            timeProvider: TimeProvider.System);
    }

    public static async Task ExecutePrintJobAsync(IPrinterClient client, IPrintDocument document, CancellationToken ct)
    {
        var result = await client.PrintAsync(document, ct);
        if (result.IsSuccess)
        {
            Console.WriteLine($"Printed '{document.DocumentName}' successfully.");
        }
        else
        {
            Console.WriteLine($"Print failed: [{result.Error.Code}] {result.Error.Description}");
        }
    }
}
```

### Explanation
1. `ResilientPrinterClient` validates `MaxRetries`, delays, and `BackoffMultiplier` before invoking the inner client.
2. Transient `Printer.SocketError` errors are retried with equal jitter (`[0.5 * delay, 1.0 * delay]`).
3. `ErrorType.Validation` and mid-stream `Printer.TransmissionError`/`Printer.Timeout` on non-idempotent documents (`IsIdempotent == false`) short-circuit without retrying.

### Best Practices
- Enable `UseJitter = true` in multi-terminal retail stores to avoid thundering-herd reconnect spikes against shared network printers.
- Inject a fake `TimeProvider` in unit tests for instant, deterministic retry verification.

### Common Pitfalls
- Setting `RetryOnTransmissionError = true` on customer receipts causes double-printed tickets when Wi-Fi drops near the end of a write.
- Setting `BackoffMultiplier <= 0` returns `Printer.InvalidOptions` immediately without printing.

---

## Recipe 7: Distributed Multi-Tenant Cloud-to-Edge Dispatch with ASP.NET Core SignalR

### Problem
A cloud SaaS backend cannot open outbound TCP connections to branch printers behind corporate NAT firewalls and must enforce strict multi-tenant isolation so one tenant can never print to another tenant's devices.

### Solution
Use `EricksonLopez.Printing.SignalR` with 4D routing (`TenantId`, `CompanyId`, `BranchId`, `PrinterId`), `ScopedPrintJobRequest`, `IHubPrinterDispatcher`, `PrinterHub`, and edge deduplication on `PrintJobMessage.IdempotencyKey`.

### Complete Code
```csharp
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Result;

public sealed class CloudCheckoutService(IHubPrinterDispatcher dispatcher)
{
    public Task<Result<bool>> DispatchOrderToBranchAsync(
        string tenantId,
        string companyId,
        string branchId,
        string printerId,
        IPrintDocument receipt,
        string orderId,
        CancellationToken ct)
    {
        var request = new ScopedPrintJobRequest(
            TenantId: tenantId,
            CompanyId: companyId,
            BranchId: branchId,
            PrinterId: printerId,
            Document: receipt,
            IdempotencyKey: orderId);

        return dispatcher.DispatchAsync(request, ct);
    }
}

public sealed class EdgePrintingDaemon(IPrinterClient localHardwarePrinter) : IPrinterHubClient
{
    private readonly HashSet<string> _seenKeys = new(StringComparer.Ordinal);

    public async Task OnPrintJobReceived(PrintJobMessage job)
    {
        if (!string.IsNullOrWhiteSpace(job.IdempotencyKey) && !_seenKeys.Add(job.IdempotencyKey))
        {
            return;
        }

        byte[] rawCommands = Convert.FromBase64String(job.PayloadBase64);
        var document = new RawPrintDocument(rawCommands, job.DocumentName, job.IdempotencyKey, isIdempotent: false);

        var result = await localHardwarePrinter.PrintAsync(document);
        if (result.IsFailure)
        {
            Console.WriteLine($"[Edge Error] [{result.Error.Code}] {result.Error.Description}");
        }
    }
}
```

### Explanation
1. `HubPrinterDispatcher` validates the 4D `PrintAgentScope`, checks `MaxPayloadBytes`, encodes the document bytes in Base64, stamps a UUIDv7 `JobId`, and targets `tenant:{t}:company:{c}:branch:{b}:printer:{PRINTER}`.
2. On the edge daemon, `IPrinterHubClient.OnPrintJobReceived` deduplicates replayed deliveries via `IdempotencyKey` before forwarding to `IPrinterClient`.

### Best Practices
- Configure `PrinterHubOptions.RequiredPermissions` and keep `AllowCompanyWideBranchAccess = false` for strict branch-level RBAC isolation.
- Reference `EricksonLopez.Printing.SignalR` only on the ASP.NET Core server; compile Native AOT edge workers with `EricksonLopez.Printing` + `Microsoft.AspNetCore.SignalR.Client`.

### Common Pitfalls
- Passing `:` or control characters in tenant/company/branch/printer IDs fails `PrintAgentScope.Create` validation (`Printer.InvalidName` / `PrinterScope.*`).
- Returning `Result.Success(true)` from `DispatchAsync` confirms SignalR hub group publication, not physical edge printer paper confirmation.

---

## Recipe 8: Real-Time Hardware Readiness Auditing with DLE EOT Telemetry

### Problem
Sending fiscal receipts to an offline printer, open cover, or empty paper roll wastes transactions or stalls checkout queues.

### Solution
Transmit `EscPosStatusCommands` (`DLE EOT 1..4`) over a bidirectional stream and decode with `EscPosStatusParser.TryParse`, which enforces Epson `(b & 0x93) == 0x12` framing to reject zero-filled EOF reads.

### Complete Code
```csharp
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing.EscPos.Status;

public static class PrinterHealthChecker
{
    public static async Task<EscPosPrinterStatus?> QueryStatusAsync(Stream bidirectionalStream, CancellationToken ct)
    {
        await bidirectionalStream.WriteAsync(EscPosStatusCommands.QueryPrinterStatus, ct);
        await bidirectionalStream.WriteAsync(EscPosStatusCommands.QueryOfflineCause, ct);
        await bidirectionalStream.WriteAsync(EscPosStatusCommands.QueryErrorStatus, ct);
        await bidirectionalStream.WriteAsync(EscPosStatusCommands.QueryPaperSensor, ct);
        await bidirectionalStream.FlushAsync(ct);

        var responseBuffer = new byte[4];
        await bidirectionalStream.ReadExactlyAsync(responseBuffer, ct);

        if (!EscPosStatusParser.TryParse(responseBuffer, out var status))
        {
            Console.WriteLine("Printer returned invalid or unframed DLE EOT status bytes.");
            return null;
        }

        if (status.IsPaperOut || status.IsCoverOpen || status.HasError)
        {
            Console.WriteLine($"Printer not ready: PaperOut={status.IsPaperOut}, CoverOpen={status.IsCoverOpen}, CutterErr={status.HasCutterError}");
        }

        return status;
    }
}
```

### Explanation
1. `EscPosStatusCommands` provides pre-allocated zero-allocation `ReadOnlyMemory<byte>` slices for `DLE EOT 1..4`.
2. `EscPosStatusParser.TryParse(ReadOnlySpan<byte>, out EscPosPrinterStatus?)` validates all 4 bytes against `(b & 0x93) == 0x12` and populates all 10 flags, including `HasRecoverableError` and `HasAutoRecoverableError`.

### Best Practices
- Prefer `TryParse` over `Parse` for untrusted network/serial reads so disconnected sockets returning `0x00` are rejected fail-closed.
- Use `ReadExactlyAsync` to avoid partial 1-byte TCP reads corrupting sensor alignment.

### Common Pitfalls
- Treating `0x00, 0x00, 0x00, 0x00` with `Parse(...)` produces a deceptive all-false `IsOnline = true` record because `Parse` skips protocol framing validation.
- Querying status over `TcpPrinterClient` does not expose a read stream; use `SerialPort.BaseStream` or a dedicated bidirectional `NetworkStream`.

---

## Recipe 9: Multi-Printer Dependency Injection with Keyed Services

### Problem
A store terminal or kitchen routing microservice must print simultaneously to distinct receipt, kitchen, and serial fiscal printers registered cleanly in Microsoft DI.

### Solution
Register each physical endpoint with `.NET` keyed services via `AddKeyedPooledTcpPrinter`, `AddKeyedTcpPrinter`, and `AddKeyedSerialPrinter`, and resolve using `[FromKeyedServices(...)]`.

### Complete Code
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using Microsoft.Extensions.DependencyInjection;

public static class MultiPrinterConfiguration
{
    public static void Configure(IServiceCollection services)
    {
        services.AddKeyedPooledTcpPrinter("CashRegister", opt =>
        {
            opt.Host = "192.168.1.101";
            opt.Port = 9100;
            opt.NoDelay = true;
        });

        services.AddKeyedTcpPrinter("Kitchen", opt =>
        {
            opt.Host = "192.168.1.102";
            opt.Port = 9100;
        });

        services.AddKeyedSerialPrinter("Fiscal", opt =>
        {
            opt.PortName = "COM2";
            opt.BaudRate = 115200;
        });
    }
}

public sealed class MultiPrinterOrderService(
    [FromKeyedServices("CashRegister")] IPrinterClient receiptPrinter,
    [FromKeyedServices("Kitchen")] IPrinterClient kitchenPrinter)
{
    public Task ProcessOrderAsync(IPrintDocument receiptDoc, IPrintDocument kitchenDoc, CancellationToken ct) =>
        Task.WhenAll(
            receiptPrinter.PrintAsync(receiptDoc, ct),
            kitchenPrinter.PrintAsync(kitchenDoc, ct));
}
```

### Explanation
1. Each `AddKeyed*` extension snapshots its configured options object at registration time and registers a `Singleton` `IPrinterClient` under `serviceKey`.
2. Dependent services inject `[FromKeyedServices("...")] IPrinterClient` without coupling to concrete transport classes.

### Best Practices
- Use `AddKeyedPooledTcpPrinter` for high-traffic checkout counters and `AddKeyedSerialPrinter` for exclusive RS-232 ports.
- Propagate request `CancellationToken` to all concurrent `PrintAsync` tasks.

### Common Pitfalls
- Passing `null` as `serviceKey` throws `ArgumentNullException`.
- Resolving unkeyed `IPrinterClient` when only keyed registrations exist throws `InvalidOperationException`.

---

## Recipe 10: Preventing ZPL Command Injection in Dynamic Untrusted Input

### Problem
Concatenating untrusted user names, shipping remarks, or barcode values containing `^`, `~`, or `ESC` directly into ZPL commands allows attackers to inject `^XZ^XA~JR` printer resets or alter label calibration.

### Solution
Use `ZplBuilder(safeMode: true)` together with `ZplSanitizer` (`ContainsHostCommandAttempt`, `StripControlInjectionSequences`, `EscapeForFieldHex`, and `SanitizeBarcodeData`).

### Complete Code
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.Zpl;

public static class SecureZplLabelFactory
{
    public static IPrintDocument BuildCustomerBadge(string untrustedName, string rawTrackingCode)
    {
        if (ZplSanitizer.ContainsHostCommandAttempt(untrustedName))
        {
            untrustedName = ZplSanitizer.StripControlInjectionSequences(untrustedName, maxLength: 64);
        }

        var safeBarcode = ZplSanitizer.SanitizeBarcodeData(rawTrackingCode, maxLength: 32);

        var zpl = new ZplBuilder(safeMode: true);
        zpl.Box(30, 30, 600, 400, borderThickness: 3)
           .Text(50, 60, "VISITOR BADGE", ZplFont.Font0, height: 35, width: 35)
           .Text(50, 130, untrustedName, ZplFont.Font0, height: 30, width: 30)
           .BarcodeCode128(50, 220, safeBarcode, height: 70, showText: true);

        return zpl.Build("VisitorBadge");
    }
}
```

### Explanation
1. `ContainsHostCommandAttempt` detects `NUL`, `ESC`, and `^`/`~` command prefixes in `O(n)` zero-allocation span scan.
2. `StripControlInjectionSequences` strips known directives (`^XA`, `^XZ`, `~JR`, `^DF`, etc.) and control bytes without splitting UTF-16 surrogate pairs.
3. `SanitizeBarcodeData` preserves printable ASCII (`0x20..0x7E`) excluding `^` and `~`, preventing `BarcodeCode128` delimiter exceptions.

### Best Practices
- Use `EscapeForFieldHex` in custom `^FH_^FD...^FS` templates when literal `^`, `~`, `_`, or `\` characters must print visually without acting as ZPL delimiters.
- Keep `safeMode: true` on `ZplBuilder` whenever untrusted tenant data is rendered.

### Common Pitfalls
- Calling `ZplBuilder.Raw(...)` with `safeMode: true` throws `NotSupportedException`.
- Stripping characters after `BarcodeCode128` validation throws `ArgumentException` instead of cleanly sanitizing beforehand.

---

## Recipe 11: Native AOT Configuration and Telemetry Serialization with JsonSerializerContext

### Problem
Edge printing daemons published with `<PublishAot>true</PublishAot>` fail at runtime or emit `IL2026`/`IL3050` warnings if `System.Text.Json.JsonSerializer` relies on runtime reflection.

### Solution
Define a source-generated `JsonSerializerContext` listing `TcpPrinterClientOptions`, `ResilientPrinterOptions`, `EscPosPrinterStatus`, and `PrintJobMessage`, and serialize strictly through its generated `JsonTypeInfo<T>` metadata.

### Complete Code
```csharp
using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.SignalR;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TcpPrinterClientOptions))]
[JsonSerializable(typeof(EscPosPrinterStatus))]
[JsonSerializable(typeof(PrintJobMessage))]
internal sealed partial class EdgePrintingJsonContext : JsonSerializerContext
{
}

public static class AotTelemetrySerializer
{
    public static string SerializeStatus(EscPosPrinterStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return JsonSerializer.Serialize(status, EdgePrintingJsonContext.Default.EscPosPrinterStatus);
    }

    public static TcpPrinterClientOptions? DeserializeOptions(string json) =>
        JsonSerializer.Deserialize(json, EdgePrintingJsonContext.Default.TcpPrinterClientOptions);
}
```

### Explanation
1. `[JsonSerializable(...)]` generates compile-time serialization converters with zero runtime reflection.
2. Passing `EdgePrintingJsonContext.Default.<Type>` satisfies `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>` and `<IsAotCompatible>true</IsAotCompatible>`.

### Best Practices
- Place `JsonSerializerContext` declarations in a dedicated partial class with `<ImplicitUsings>disable</ImplicitUsings>` and explicit `System.Text.Json.Serialization` imports.
- Round-trip configuration DTOs in Native AOT smoke tests to guarantee trimmer safety.

### Common Pitfalls
- Calling `JsonSerializer.Serialize(status)` without the `JsonTypeInfo<T>` overload triggers `IL2026`/`IL3050` warnings and fails under Native AOT reflection-disabled builds.
- Marking the `JsonSerializerContext` class non-`partial` prevents the Roslyn STJ source generator from emitting metadata.

---

## Recipe 12: Multilingual Code-Page Synchronization and Function-B Feed-and-Cut

### Problem
Thermal receipt printers boot with hardware single-byte code pages (e.g., PC437 or WPC1252) that misrender accented characters if UTF-8 bytes are sent raw without switching the firmware table, and high-speed kiosks prefer a single `GS V 66 n` feed-and-cut opcode.

### Solution
Construct `EscPosBuilder` with the matching `.NET` `Encoding`, emit `SelectCodePage(byte)` (`ESC t n`), and finalize with `CutWithFeed(byte feedDots, bool partial)`.

### Complete Code
```csharp
using System.Text;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;

public static class MultilingualReceiptBuilder
{
    public static IPrintDocument BuildEuropeanReceipt(string customerName)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cp1252 = Encoding.GetEncoding(1252);

        using var builder = new EscPosBuilder(encoding: cp1252, safeMode: true);
        builder.Initialize()
               .SelectCodePage(16) // WPC1252 hardware character table
               .Align(EscPosAlignment.Center)
               .Bold()
               .Line("CAFE EUROPE")
               .Bold(false)
               .Align(EscPosAlignment.Left)
               .Text("Guest: ")
               .Line(customerName)
               .TableRow("Espresso", "3.50 EUR", totalWidth: 32, fillChar: '.')
               .CutWithFeed(feedDots: 24, partial: true);

        return builder.Build("EuroReceipt", isIdempotent: false);
    }
}
```

### Explanation
1. `SelectCodePage(16)` emits `ESC t 16` (`0x1B 0x74 0x10`) so printer firmware interprets `0x80..0xFF` bytes using WPC1252.
2. `CutWithFeed(24, partial: true)` emits `GS V 66 24`, combining paper advance and partial cut in one command.

### Best Practices
- Match the `EscPosBuilder` `Encoding` argument with the hardware code-page number passed to `SelectCodePage(byte)`.
- Call `Encoding.RegisterProvider(CodePagesEncodingProvider.Instance)` once at application startup when targeting non-UTF-8 Windows-1252 or IBM850 code pages.

### Common Pitfalls
- Calling `Encoding.GetEncoding(1252)` without registering `CodePagesEncodingProvider` throws `NotSupportedException` on `.NET 10`.
- Selecting a code page in `SelectCodePage` while leaving `EscPosBuilder` on default `Encoding.UTF8` causes multi-byte UTF-8 glyphs to print as two garbage characters.
