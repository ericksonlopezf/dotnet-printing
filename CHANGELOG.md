# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.0] - 2026-12-26
### Breaking Changes

- **BC-001: Standardized Error Code Mapping in `SerialPrinterClient.PrintAsync` (`FIND-IDEM-01`, `FIND-IDEM-05`)**
  - **Component**: `SerialPrinterClient.PrintAsync` (`src/EricksonLopez.Printing.Serial/SerialPrinterClient.cs:235-285`)
  - **Previous State**: `SerialPrinterClient.PrintAsync` caught all exceptions indiscriminately and returned a non-standard error code `"Printer.SerialIoError"` (even on `TimeoutException` or `OperationCanceledException`), which was not recognized by `ResilientPrinterClient` as a non-idempotent transmission failure and caused duplicate physical prints on retry.
  - **Current State**: Maps `IOException` to `PrintingErrorCodes.TransmissionError` (`"Printer.TransmissionError"`), `TimeoutException` to `PrintingErrorCodes.Timeout` (`"Printer.Timeout"`), `UnauthorizedAccessException` / `InvalidOperationException` to `PrintingErrorCodes.Unavailable` (`"Printer.Unavailable"`), and `OperationCanceledException` to `PrintingErrorCodes.Canceled` (`"Printer.Canceled"`).
  - **Impact**: Behavioral breaking change for callers matching on the legacy `"Printer.SerialIoError"` error code string or expecting `ResilientPrinterClient` to retry mid-stream serial `IOException` failures on non-idempotent print jobs.
  - **Migration**: Match against `PrintingErrorCodes.TransmissionError`, `PrintingErrorCodes.Timeout`, `PrintingErrorCodes.Unavailable`, and `PrintingErrorCodes.Canceled`.
    ```csharp
    using System.Threading;
    using EricksonLopez.Printing;
    using EricksonLopez.Printing.Serial;

    // Before: Legacy catch-all error code string returned for all serial exceptions
    var legacyResult = await serialClient.PrintAsync(document, CancellationToken.None);
    // if (legacyResult.IsFailure && legacyResult.Error.Code == "Printer.SerialIoError") { /* legacy handler */ }

    // After: Match against standardized PrintingErrorCodes taxonomy
    var result = await serialClient.PrintAsync(document, CancellationToken.None);
    if (result.IsFailure && result.Error.Code == PrintingErrorCodes.TransmissionError)
    {
        // Do not auto-retry non-idempotent physical print jobs
    }
    ```

- **BC-002: Upfront `TimeoutMs < 0` Validation Returning `PrintingErrorCodes.InvalidOptions` in `TcpPrinterClient` and `PooledTcpPrinterClient` (`SEC-04`)**
  - **Component**: `TcpPrinterClient.PrintAsync`, `PooledTcpPrinterClient.PrintAsync`, `PrintingErrorCodes.InvalidOptions` (`src/EricksonLopez.Printing/TcpPrinterClient.cs:125-175`, `src/EricksonLopez.Printing/PooledTcpPrinterClient.cs:180-205`)
  - **Previous State**: Configuring a negative `TimeoutMs` (such as `-500`) on `TcpPrinterClientOptions` caused `CancellationTokenSource.CancelAfter(int)` to throw an unhandled `ArgumentOutOfRangeException` during `PrintAsync`, violating the library's zero-exception `Result<bool>` contract.
  - **Current State**: Both `TcpPrinterClient` and `PooledTcpPrinterClient` validate host, port, linger, and `TimeoutMs` upfront and return `Result<bool>.Failure(Error.Validation(PrintingErrorCodes.InvalidOptions, ...))` with code `"Printer.InvalidOptions"`.
  - **Impact**: Callers passing negative `TimeoutMs` values now receive a `Result<bool>` failure (`"Printer.InvalidOptions"`) instead of an unhandled `ArgumentOutOfRangeException`.
  - **Migration**: Configure positive `TimeoutMs` values (`> 0` on `PooledTcpPrinterClient` or `>= 0` on `TcpPrinterClient`) and handle `PrintingErrorCodes.InvalidOptions`.
    ```csharp
    using System.Threading;
    using EricksonLopez.Printing;

    // Before: Negative TimeoutMs threw unhandled ArgumentOutOfRangeException inside CancelAfter
    var badOptions = new TcpPrinterClientOptions { Host = "127.0.0.1", TimeoutMs = -500 };

    // After: Configure valid positive TimeoutMs and check PrintingErrorCodes.InvalidOptions
    var options = new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100, TimeoutMs = 3000 };
    var result = await tcpClient.PrintAsync(document, CancellationToken.None);
    if (result.IsFailure && result.Error.Code == PrintingErrorCodes.InvalidOptions)
    {
        // Surface configuration validation error
    }
    ```

- **BC-003: Corrected `EscPosBuilder.DoubleSize` Width Bitmask from `0x20` (3x) to `0x10` (2x) (`MUT-01`)**
  - **Component**: `EscPosBuilder.DoubleSize(bool doubleWidth = true, bool doubleHeight = true)` (`src/EricksonLopez.Printing.EscPos/EscPosBuilder.cs:193-210`)
  - **Previous State**: `EscPosBuilder.DoubleSize` used bitmask `0x20` (bit 5, which selects 3x width on ESC/POS `GS ! n`) instead of `0x10` (bit 4, 2x width), emitting `[0x1D, 0x21, 0x21]` when both `doubleWidth` and `doubleHeight` were `true`.
  - **Current State**: Uses `0x10` for `doubleWidth` and `0x01` for `doubleHeight`, emitting `[0x1D, 0x21, 0x11]` for 2x width + 2x height and `[0x1D, 0x21, 0x10]` for 2x width only.
  - **Impact**: Bytecode snapshot tests asserting `[0x1D, 0x21, 0x20]` or `[0x1D, 0x21, 0x21]` from `DoubleSize` now observe the ESC/POS-compliant `[0x1D, 0x21, 0x10]` / `[0x1D, 0x21, 0x11]` sequence.
  - **Migration**: Update ESC/POS byte-array test assertions for `DoubleSize` to expect bit 4 (`0x10`) for double width.
    ```csharp
    using EricksonLopez.Printing.EscPos;

    // Before: Asserted erroneous 0x20 bitmask (0x1D, 0x21, 0x21)
    // Assert.Equal(new byte[] { 0x1D, 0x21, 0x21 }, bytes);

    // After: Expect standards-compliant 0x10 double-width bitmask (0x1D, 0x21, 0x11)
    byte[] receiptBytes = new EscPosBuilder()
        .DoubleSize(doubleWidth: true, doubleHeight: true)
        .TextLine("TOTAL")
        .Build("Receipt")
        .GetBytes();
    ```

- **BC-004: Race-Safe Disposal and Deterministic `ObjectDisposedException` in `PooledTcpPrinterClient` and `SerialPrinterClient` (`CONC-01`, `CONC-02`, `CONC-03`)**
  - **Component**: `PooledTcpPrinterClient` (`src/EricksonLopez.Printing/PooledTcpPrinterClient.cs:130-165`), `SerialPrinterClient` (`src/EricksonLopez.Printing.Serial/SerialPrinterClient.cs:128-168`)
  - **Previous State**: Concurrent `Dispose` / `DisposeAsync` calls racing against an in-flight `PrintAsync` could tear down `SemaphoreSlim` prematurely and emit non-deterministic races; post-disposal handling lacked strict synchronization.
  - **Current State**: Disposal acquires synchronization locks safely to serialize teardown without double-disposal errors, and invoking `PrintAsync` on an already-disposed client deterministically throws `ObjectDisposedException` via `ObjectDisposedException.ThrowIf`.
  - **Impact**: Callers invoking `PrintAsync` after `Dispose` / `DisposeAsync` reliably observe `ObjectDisposedException`, while concurrent disposal against in-flight requests completes without `SemaphoreSlim` corruption.
  - **Migration**: Drain in-flight print requests before disposing printer clients or handle `ObjectDisposedException` during concurrent shutdown.
    ```csharp
    using System;
    using System.Threading;

    // Before: Concurrent Dispose raced against SemaphoreSlim teardown
    // After: Drain in-flight calls or handle ObjectDisposedException on shutdown
    try
    {
        var result = await pooledClient.PrintAsync(document, CancellationToken.None);
    }
    catch (ObjectDisposedException)
    {
        // Client was disposed prior to or during shutdown
    }
    ```

- **BC-005: `EscPosImageBuilderExtensions` (`Image`, `RasterImage`) Permitted Under Default `safeMode = true` via Internal `AppendRawRaster` (`DX-02`, `SEC-01`)**
  - **Component**: `EscPosImageBuilderExtensions` (`src/EricksonLopez.Printing.EscPos.Imaging/EscPosImageBuilderExtensions.cs:1-91`), `EscPosBuilder.AppendRawRaster` (`src/EricksonLopez.Printing.EscPos/EscPosBuilder.cs:125-150`)
  - **Previous State**: `EscPosImageBuilderExtensions` invoked the public `builder.Raw(...)` method to append compiled `GS v 0` raster bytes, which threw `NotSupportedException` whenever `EscPosBuilder` was constructed with its default `safeMode = true`.
  - **Current State**: `EscPosImageBuilderExtensions` routes validated `GS v 0` raster bitmaps through `internal EscPosBuilder.AppendRawRaster(...)`, allowing `.Image(...)` and `.RasterImage(...)` to succeed when `safeMode = true` while keeping direct user `.Raw(...)` calls blocked with `NotSupportedException`.
  - **Impact**: Calling `.Image(...)` or `.RasterImage(...)` on a default `new EscPosBuilder()` (`safeMode = true`) now succeeds instead of throwing `NotSupportedException`.
  - **Migration**: Construct `new EscPosBuilder()` with default `safeMode = true` for image printing; reserve `safeMode: false` strictly for explicit `.Raw(...)` escape sequences.
    ```csharp
    using EricksonLopez.Printing.EscPos;
    using EricksonLopez.Printing.EscPos.Imaging;

    // Before: Required safeMode: false to avoid NotSupportedException on Image/RasterImage
    // var builder = new EscPosBuilder(safeMode: false).Image(rgbaPixels, width, height);

    // After: Default safeMode = true permits validated GS v 0 raster images directly
    var document = new EscPosBuilder()
        .Image(rgbaPixels, width, height)
        .Cut()
        .Build("LogoReceipt");
    ```

- **BC-006: 4D Multi-Tenant Isolation & Breaking Signature Refactor in `EricksonLopez.Printing.SignalR` (`CP0002`, `CP0006`)**
  - **Component**: `IHubPrinterDispatcher` (`src/EricksonLopez.Printing.SignalR/IHubPrinterDispatcher.cs:15-47`), `HubPrinterDispatcher`, `PrinterHub`, `PrintJobMessage`, `PrintingSignalRServiceCollectionExtensions`
  - **Previous State**: Single-tenant printer registration (`PrinterHub.RegisterPrinter(string)`, `UnregisterPrinter(string)`), unvalidated single-string dispatch (`IHubPrinterDispatcher.DispatchAsync(string, IPrintDocument, CancellationToken)`), 5-parameter `PrintJobMessage`, and parameterless `AddPrintingSignalR()`.
  - **Current State**: Replaced with fail-closed 4D scope validation (`PrintAgentScope` sealed record: `TenantId`, `CompanyId`, `BranchId`, `PrinterId`), `ScopedPrintJobRequest`, claim-based `ITenantPrintScopeValidator` / `ClaimsTenantPrintScopeValidator`, 9-parameter `PrintJobMessage`, and `AddPrintingSignalR(Action<PrinterHubOptions>? configureOptions = null)`.
  - **Impact**: Compile-time and binary breaking change for SignalR hub registrations, printer registrations, and dispatch callers using legacy single-tenant string signatures or 5-parameter `PrintJobMessage`.
  - **Migration**: Construct scopes via `PrintAgentScope.Create(...)` and dispatch using `ScopedPrintJobRequest` or `DispatchAsync(tenantId, companyId, branchId, printerName, document, idempotencyKey, cancellationToken)`.
    ```csharp
    using System.Threading;
    using EricksonLopez.Printing.SignalR;

    // Before: Legacy single-string SignalR dispatch without tenant scope
    // await dispatcher.DispatchAsync("receipt-01", document, CancellationToken.None);

    // After: Fail-closed 4D multi-tenant dispatch via ScopedPrintJobRequest
    var request = new ScopedPrintJobRequest("tenant-a", "company-1", "branch-01", "receipt-01", document);
    var result = await dispatcher.DispatchAsync(request, CancellationToken.None);
    ```

- **BC-007: `EricksonLopez.Result` Dependency Upgrade (`3.0.0` to `4.0.0`) and `PrintAgentScope` Reference `sealed record`**
  - **Component**: All 8 packages (`Directory.Packages.props:10`), `PrintAgentScope` (`src/EricksonLopez.Printing.SignalR/PrintAgentScope.cs:1-55`)
  - **Previous State**: `1.0.0` depended on `EricksonLopez.Result` `3.0.0`, and `PrintAgentScope` was a `readonly record struct`.
  - **Current State**: Upgraded `EricksonLopez.Result` dependency from `3.0.0` to `4.0.0` (incorporating `Result<T>` initialization guards and removal of `Result.Ok`/`Result.Fail` aliases), and declared `PrintAgentScope` as a reference `sealed record` satisfying `RESULT001`.
  - **Impact**: Consumers pinned to `EricksonLopez.Result` `3.x` or treating `PrintAgentScope` as a value type will encounter dependency conflicts or type-kind changes.
  - **Migration**: Upgrade consuming projects to `EricksonLopez.Result` `4.0.0` and treat `PrintAgentScope` as a reference `sealed record`.
    ```csharp
    using EricksonLopez.Printing.SignalR;
    using EricksonLopez.Result;

    // Before: EricksonLopez.Result 3.0.0 aliases
    // var ok = Result<bool>.Ok(true);

    // After: Aligned with EricksonLopez.Result 4.0.0 and sealed record PrintAgentScope
    Result<PrintAgentScope> scopeResult = PrintAgentScope.Create("tenant-a", "company-1", "branch-01", "receipt-01");
    ```

- **BC-008: Pure `.NET 10 LTS` (`net10.0`) Runtime Target Floor (Dropped `net8.0` and `net9.0`)**
  - **Component**: All 8 `EricksonLopez.Printing.*` packages (`Directory.Build.props:18-27`, `src/*/*.csproj`)
  - **Previous State**: `1.0.0` multi-targeted `net8.0;net9.0;net10.0` with `#if NET9_0_OR_GREATER` conditional compilation branches.
  - **Current State**: Consolidated exclusively onto `.NET 10 LTS` (`net10.0`, `LangVersion = 14.0`, `AnalysisLevel = 10.0-recommended`, native `Guid.CreateVersion7`), removing `net8.0` and `net9.0` target frameworks.
  - **Impact**: Applications targeting EOL `net8.0` or `net9.0` target frameworks cannot consume `2.0.0` packages.
  - **Migration**: Upgrade consuming projects to `net10.0` before updating `EricksonLopez.Printing.*` to `2.0.0`.
    ```xml
    <!-- Before: Multi-targeted net8.0, net9.0, and net10.0 -->
    <TargetFrameworks>net8.0;net9.0;net10.0</TargetFrameworks>

    <!-- After: Pure .NET 10 LTS target framework -->
    <TargetFramework>net10.0</TargetFramework>
    ```

- **BC-009: Strict ZPL Font, QR Error-Correction, EAN-13 Check-Digit, and Control-Character Validation in `ZplBuilder`**
  - **Component**: `ZplBuilder` (`src/EricksonLopez.Printing.Zpl/ZplBuilder.cs:105-245`), `ZplSanitizer` (`src/EricksonLopez.Printing.Zpl/ZplSanitizer.cs:1-75`)
  - **Previous State**: `ZplBuilder` accepted arbitrary `char` font IDs, unvalidated QR error-correction characters, unverified 13-digit EAN-13 check digits, and raw ASCII control characters in barcode payloads without escaping or rejecting them.
  - **Current State**: Enforces `char.IsAsciiLetterOrDigit` on font selectors, `{'H', 'Q', 'M', 'L'}` on QR error-correction levels (`ArgumentOutOfRangeException`), strict 13-digit EAN-13 check-digit validation (`ArgumentException`), and control-character rejection/escaping (`ZplSanitizer` / `^FH_`).
  - **Impact**: Callers passing invalid ZPL font identifiers, non-standard QR error correction codes, or malformed 13-digit EAN-13 check digits now fail fast with `ArgumentException` or `ArgumentOutOfRangeException`.
  - **Migration**: Pass valid ASCII alphanumeric ZPL font codes, valid QR error correction (`'H'`, `'Q'`, `'M'`, `'L'`), and either 12-digit EAN-13 bases or checksum-valid 13-digit codes.
    ```csharp
    using EricksonLopez.Printing.Zpl;

    // Before: Malformed 13-digit EAN-13 check digit or control character passed unchecked
    // var badDoc = new ZplBuilder().BarcodeEan13("4006381333939").Build();

    // After: Supply valid 12-digit base (auto-checksum) or valid 13-digit EAN-13
    var doc = new ZplBuilder()
        .LabelDimensions(812, 1218)
        .BarcodeEan13("4006381333931")
        .Build("ShippingLabel");
    ```

### Added
- `PrintingErrorCodes.InvalidOptions`, `SerialAccessDenied`, `InvalidPortName`, `SerialInvalidState`, `InvalidPrinterName`, `PayloadTooLarge`, and `DispatchError` error codes (`SEC-04`).
- `ZplBuilder.LabelDimensions(int width, int length)` label sizing helper (`MUT-02`), `RawPrintDocument.CopyFrom(ReadOnlySpan<byte>, ...)`, and `PooledTcpPrinterClient.TryWarmupAsync`.
- `EricksonLopez.Printing.SignalR` multi-tenant primitives: `PrintAgentScope`, `ScopedPrintJobRequest`, `PrinterHubOptions`, `ITenantPrintScopeValidator`, `ClaimsTenantPrintScopeValidator`, and RFC 9562 UUIDv7 correlation generation.
- `[NotNullWhen(true)]` nullability contracts and `IsValidStatusByte` framing validation on `EscPosStatusParser.TryParse` overloads.
- Added [docs/migration-v2.md](docs/migration-v2.md) covering the full `1.0.0` to `2.0.0` upgrade path.

### Changed
- Converted all `ILogger` telemetry calls across `TcpPrinterClient`, `PooledTcpPrinterClient`, `ResilientPrinterClient`, `SerialPrinterClient`, `HubPrinterDispatcher`, and `PrinterHub` to zero-allocation `LoggerMessage.Define` delegates gated by `ILogger.IsEnabled` (zero `CA1848`/`CA1873` warnings in `src/`).
- Standardized build configuration on `LangVersion = 14.0`, `AnalysisLevel = 10.0-recommended`, and `ImplicitUsings = disable` across all projects.

### Fixed
- Memory optimization in `MonochromeBitmapConverter` using a 2-line sliding window buffer (`int[width]`) and `ArrayPool<byte>.Shared` / `ArrayPool<int>.Shared` to eliminate LOH pressure.

## [1.0.0] - 2026-09-23

### Added
- **Initial Public Release of the `EricksonLopez.Printing` Ecosystem:**
  Modular, high-performance, Native AOT-first .NET printing suite for Point-of-Sale (POS) thermal receipt printers and Zebra (ZPL II) industrial label printers across `.NET 8`, `.NET 9`, and `.NET 10`.

- **Modular Package Suite (8 Packages):**
  - **`EricksonLopez.Printing` (Core):** Agnostic printing domain abstractions, `IPrintDocument` streaming contracts, `IPrinterClient` transport interface, `TcpPrinterClient` for port 9100 RAW printing, `PooledTcpPrinterClient` with persistent socket lifecycle, `ResilientPrinterClient` retry decorator, structured telemetry event IDs (`PrintingEventIds`), and standard RFC 9457 error taxonomy (`PrintingErrorCodes`).
  - **`EricksonLopez.Printing.Serial`:** Dedicated satellite transport package for RS-232 / Virtual COM port printing via `System.IO.Ports` with `SemaphoreSlim(1, 1)` concurrency protection. Segregated to protect Native AOT purity and container deployments.
  - **`EricksonLopez.Printing.EscPos`:** Fluent bytecode builder (`EscPosBuilder`) compiling receipt commands directly to ESC/POS hardware opcodes in-memory (`MemoryStream`). Supports typography (font selection, bold, double-strike, underline scaling), alignments, barcodes (Code 128, Code 39, EAN-13), QR codes (Model 2), tabular layout formatting (`TableRow`), horizontal rules (`Divider`), cash drawer kick pulses (`PulseCashDrawer`, `OpenCashDrawer`), and paper cuts (`Cut`). Defaults to `safeMode = true` to protect against command injection.
  - **`EricksonLopez.Printing.EscPos.Imaging`:** Pure managed C# monochrome rasterizer (`MonochromeBitmapConverter`, `EscPosImageBuilderExtensions`). Converts 24-bit/32-bit RGB bitmaps into ESC/POS raster bit image commands (`GS v 0`) using Floyd-Steinberg error diffusion and threshold dithering with zero unmanaged C++ dependencies (no SkiaSharp, no GDI+).
  - **`EricksonLopez.Printing.EscPos.Status`:** Real-time bidirectional sensor telemetry (`EscPosStatusCommands`, `EscPosStatusParser`, `EscPosPrinterStatus`). Encodes `DLE EOT 1..4` real-time request opcodes and parses printer status bytes to detect paper-out, cover-open, paper near-end, cutter jam, and cash drawer state before initiating print jobs.
  - **`EricksonLopez.Printing.Zpl`:** Fluent ZPL II command compiler (`ZplBuilder`, `ZplPrintDocument`) generating clean Zebra programming language bytecode with zero-allocation `StringBuilder` pipelines. Supports scalable and bitmap fonts (`ZplFont`), 1D barcodes (Code 128, Code 39, EAN-13), 2D QR codes with error correction, geometric primitives (`Box`, `Circle`, `Ellipse`, `DiagonalLine`), and automatic `^FH_` hex character escaping.
  - **`EricksonLopez.Printing.Zpl.Imaging`:** Pure managed C# image converter (`MonochromeBitmapConverter`, `ZplGraphicFieldConverter`, `ZplImageBuilderExtensions`) compiling monochrome bitmaps into compressed ZPL II hexadecimal Graphic Field commands (`^GF`).
  - **`EricksonLopez.Printing.SignalR`:** ASP.NET Core SignalR hub bridging cloud SaaS platforms to distributed on-premise edge printer daemons. Features authenticated endpoints (`PrinterHub` with `[Authorize]`), dynamic tenant printer registration (`RegisterPrinter`, `UnregisterPrinter`), zero-firewall cloud-to-edge dispatch (`HubPrinterDispatcher`), and client interfaces (`IPrinterHubClient`).

- **Core Architectural Invariants & Features:**
  - **Strict Result Pattern Semantics:** Complete elimination of unhandled transport exceptions (`SocketException`, `IOException`, `TimeoutException`). All transport operations return strongly typed `Result<bool>` via `EricksonLopez.Result` with explicit domain error types.
  - **Zero-Copy Memory Pipelines:** Streaming contracts via `IPrintDocument.WriteToAsync(Stream, CancellationToken)` and `ReadOnlyMemory<byte> GetMemory()`, eliminating heap allocations, intermediate string conversions, and GC pressure during high-frequency fulfillment.
  - **100% Native AOT & Trimming Verification:** Multi-targeted across `net8.0`, `net9.0`, and `net10.0` with `<IsAotCompatible>true</IsAotCompatible>` and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`. Edge agent applications compile into single-file self-contained binaries booting in < 15ms with 12-18 MB RAM.
  - **Transient Resilience Decorator:** `ResilientPrinterClient` applying configurable exponential backoff with ceiling delays, `TimeProvider` test isolation, and strict enforcement of the Golden Rule of Physical Idempotency (non-retryable transmission errors).
  - **High-Throughput Persistent Connection Transport:** `PooledTcpPrinterClient` with single persistent socket lifecycle, automated reconnection, serialized execution via `SemaphoreSlim`, and socket optimization (`NoDelay=true`, `LingerSeconds=0`).
  - **Enterprise Observability:** Structured logging with standardized `EventId`s (1001-1011 in core, 2001-2003 in SignalR) for start, success, failure, retry, and exhaustion telemetry.
  - **Showcase Reference Implementation (`samples/EricksonLopez.Printing.Showcase`):** 11 progressive levels (Level 00 through Level 10) covering 100% of public API surface area.
  - **Complete Technical Documentation Suite:** Comprehensive guides in `docs/` and 21 Architecture Decision Records (ADR-0001 through ADR-0021).

### Security
- **Authentication by Default:** `PrinterHub` secured with `[Authorize]`, preventing unauthorized access to printer dispatch infrastructure.
- **Injection Attack Defense:** `EscPosBuilder` enforces `SafeMode = true` by default, rejecting unvalidated raw escape sequence injection (`.Raw(...)`). `ZplBuilder` enforces automatic `^FH_` hex escaping for control delimiters (`^`, `~`) and validates alphanumeric barcode parameters.
- **Denial-of-Service & LOH Memory Exhaustion Protection:** `MonochromeBitmapConverter` enforces `MaxDimension = 8192` to prevent excessive memory allocation during image rasterization.
- **Physical Idempotency & Duplicate Prevention:** End-to-end idempotency tracking (`IPrintDocument.IdempotencyKey`) and non-retryable transmission drop classification (`Printer.TransmissionError`) across TCP and Pooled TCP transports.
- **Cryptographic Strong Naming & Supply Chain Security:** All assemblies cryptographically signed (`EricksonLopez.snk`), Central Package Management (CPM) enforced, and SourceLink metadata embedded for fully deterministic and reproducible builds.

[Unreleased]: https://github.com/ericksonlopezf/dotnet-printing/compare/v2.0.0...HEAD
[2.0.0]: https://github.com/ericksonlopezf/dotnet-printing/compare/v1.0.0...v2.0.0
[1.0.0]: https://github.com/ericksonlopezf/dotnet-printing/releases/tag/v1.0.0
