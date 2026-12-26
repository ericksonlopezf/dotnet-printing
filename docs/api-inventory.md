<!-- Copyright © Erickson Lopez. MIT License. -->
# Public API Inventory — EricksonLopez.Printing

> **Canonical Showcase Inventory**: See [docs/showcase/api-inventory.md](showcase/api-inventory.md) for the exhaustive 9-column per-member AST inventory and capability boundaries.

This document summarizes the 8 packable libraries in the `EricksonLopez.Printing` ecosystem and maps every public type to its progressive level in `samples/EricksonLopez.Printing.Showcase`.

---

## 1. Project Classification & Architectural Roles

| Project | Path | Classification | Architectural Role |
|---|---|---|---|
| `EricksonLopez.Printing` | `src/EricksonLopez.Printing` | `CoreLibrary` | Fundamental printing contracts (`IPrinterClient`, `IPrintDocument`), raw TCP network clients (`TcpPrinterClient`, `PooledTcpPrinterClient`), resilience decorator (`ResilientPrinterClient`), error taxonomy, event IDs, and DI extensions. |
| `EricksonLopez.Printing.EscPos` | `src/EricksonLopez.Printing.EscPos` | `CoreLibrary` | Fluent ESC/POS thermal receipt bytecode builder (`EscPosBuilder`), typography styles, code pages, table formatting, 1D barcodes, QR codes, drawer kick, and cutters. |
| `EricksonLopez.Printing.Zpl` | `src/EricksonLopez.Printing.Zpl` | `CoreLibrary` | Fluent Zebra ZPL II industrial label generator (`ZplBuilder`), `ZplPrintDocument`, `ZplSanitizer`, strongly-typed fonts (`ZplFont`), rotations (`ZplOrientation`), barcodes, and geometric primitives. |
| `EricksonLopez.Printing.EscPos.Imaging` | `src/EricksonLopez.Printing.EscPos.Imaging` | `Infrastructure` | 1-bit monochrome raster conversion pipeline for ESC/POS with Threshold and Floyd-Steinberg dithering (`MonochromeBitmapConverter`, `EscPosImageBuilderExtensions`). |
| `EricksonLopez.Printing.EscPos.Status` | `src/EricksonLopez.Printing.EscPos.Status` | `Infrastructure` | Real-time `DLE EOT` hardware telemetry queries and fail-closed sensor response decoding (`EscPosStatusCommands`, `EscPosStatusParser`, `EscPosPrinterStatus`). |
| `EricksonLopez.Printing.Serial` | `src/EricksonLopez.Printing.Serial` | `Infrastructure` | RS-232 / Virtual COM port serial driver with channel mutual exclusion enforced via `SemaphoreSlim` (`SerialPrinterClient`, `SerialPrinterClientOptions`). |
| `EricksonLopez.Printing.SignalR` | `src/EricksonLopez.Printing.SignalR` | `Infrastructure` | 4D multi-tenant cloud-to-edge hardware dispatch infrastructure via ASP.NET Core SignalR (`PrinterHub`, `HubPrinterDispatcher`, `PrintAgentScope`, `ClaimsTenantPrintScopeValidator`). |
| `EricksonLopez.Printing.Zpl.Imaging` | `src/EricksonLopez.Printing.Zpl.Imaging` | `Infrastructure` | Monochrome rasterization and raw/RLE-compressed `^GFA` (Graphic Field) hexadecimal command generator (`MonochromeBitmapConverter`, `ZplGraphicFieldConverter`, `ZplImageBuilderExtensions`). |
| `EricksonLopez.Printing.Showcase` | `samples/EricksonLopez.Printing.Showcase` | `Samples` | Official reference implementation and executable documentation CLI (`Levels/Level00..Level11`). |

---

## 2. Detailed Public Type Catalog

### 2.1. `EricksonLopez.Printing` (`CoreLibrary`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `IPrinterClient` | `EricksonLopez.Printing` | Primary contract for transmitting print documents returning `Result<bool>`. | `EricksonLopez.Result` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level05ProcessingAndConcurrency.cs`, `Levels/Level06ErrorHandlingAndClassification.cs`, `Levels/Level08CustomizationAndExtensibility.cs` |
| `IPrintDocument` | `EricksonLopez.Printing` | Document payload contract exposing `GetBytes()`, `GetMemory()`, `WriteToAsync()`, `IsEmpty`, `IsIdempotent`, and `IdempotencyKey`. | `System.IO`, `System.Threading` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level07ScalabilityAndThroughput.cs`, `Levels/Level08CustomizationAndExtensibility.cs` |
| `RawPrintDocument` | `EricksonLopez.Printing` | Zero-copy in-memory `IPrintDocument` with `CopyFrom(ReadOnlySpan<byte>)` factory. | `IPrintDocument` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level08CustomizationAndExtensibility.cs` |
| `TcpPrinterClientOptions` | `EricksonLopez.Printing` | Raw TCP socket options (`Host`, `Port`, `TimeoutMs`, `NoDelay`, `LingerSeconds`). | `None` | `Basic` | `Levels/Level02FullConfiguration.cs`, `Levels/Level05ProcessingAndConcurrency.cs` |
| `TcpPrinterClient` | `EricksonLopez.Printing` | Ephemeral TCP socket client creating and closing connections per job. | `TcpPrinterClientOptions`, `ILogger` | `Intermediate` | `Levels/Level05ProcessingAndConcurrency.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `PooledTcpPrinterClient` | `EricksonLopez.Printing` | Persistent TCP client with `SemaphoreSlim(1, 1)`, `WarmupAsync`, and `TryWarmupAsync`. | `TcpPrinterClientOptions`, `ILogger` | `Advanced` | `Levels/Level05ProcessingAndConcurrency.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ResilientPrinterOptions` | `EricksonLopez.Printing` | Backoff options (`MaxRetries`, `InitialDelay`, `MaxDelay`, `BackoffMultiplier`, `RetryOnTransmissionError`, `UseJitter`). | `None` | `Intermediate` | `Levels/Level06ErrorHandlingAndClassification.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ResilientPrinterClient` | `EricksonLopez.Printing` | Resilient decorator enforcing exponential backoff, equal jitter, and physical idempotency protection. | `IPrinterClient`, `TimeProvider` | `Advanced` | `Levels/Level06ErrorHandlingAndClassification.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ResilientPrintingExtensions` | `EricksonLopez.Printing` | Fluent `.WithRetry(...)` extension method wrapping any `IPrinterClient`. | `IPrinterClient`, `ResilientPrinterOptions` | `Basic` | `Levels/Level06ErrorHandlingAndClassification.cs`, `Levels/Level08CustomizationAndExtensibility.cs` |
| `PrintingServiceCollectionExtensions` | `EricksonLopez.Printing` | DI extensions (`AddTcpPrinter`, `AddKeyedTcpPrinter`, `AddPooledTcpPrinter`, `AddKeyedPooledTcpPrinter`). | `IServiceCollection` | `Intermediate` | `Levels/Level02FullConfiguration.cs` |
| `PrintingErrorCodes` | `EricksonLopez.Printing` | 11 standardized `Printer.*` domain error code constants. | `None` | `Basic` | `Levels/Level06ErrorHandlingAndClassification.cs` |
| `PrintingEventIds` | `EricksonLopez.Printing` | Standardized `EventId` constants (1001–1011) for structured logging and telemetry. | `Microsoft.Extensions.Logging` | `Intermediate` | `Levels/Level10EnterpriseArchitecture.cs` |

### 2.2. `EricksonLopez.Printing.EscPos` (`CoreLibrary`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `EscPosAlignment` | `EricksonLopez.Printing.EscPos` | Alignment enum (`Left = 0`, `Center = 1`, `Right = 2`). | `None` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level03RealWorldUseCases.cs` |
| `EscPosQrErrorCorrection` | `EricksonLopez.Printing.EscPos` | Model 2 QR error correction enum (`L`, `M`, `Q`, `H`). | `None` | `Intermediate` | `Levels/Level03RealWorldUseCases.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `EscPosUnderline` | `EricksonLopez.Printing.EscPos` | Underline mode enum (`None = 0`, `SingleDot = 1`, `DoubleDot = 2`). | `None` | `Basic` | `Levels/Level03RealWorldUseCases.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `EscPosBuilder` | `EricksonLopez.Printing.EscPos` | Fluent ESC/POS compiler (`SelectCodePage`, `CutWithFeed`, `OpenCashDrawer`, barcodes, QR, `Raw`, `Build`). | `RecyclableMemoryStreamManager` | `Intermediate` | `Levels/Level01QuickStart.cs`, `Levels/Level03RealWorldUseCases.cs`, `Levels/Level11ApiCoverageGate.cs` |

### 2.3. `EricksonLopez.Printing.EscPos.Imaging` (`Infrastructure`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `EscPosDitherAlgorithm` | `EricksonLopez.Printing.EscPos.Imaging` | Dithering algorithm enum (`Threshold`, `FloydSteinberg`). | `None` | `Basic` | `Levels/Level04AdvancedIntegration.cs` |
| `EscPosImageBuilderExtensions` | `EricksonLopez.Printing.EscPos.Imaging` | Fluent `.Image()` (2 overloads) and `.RasterImage()` extensions safe under `safeMode: true`. | `EscPosBuilder`, `MonochromeBitmapConverter` | `Intermediate` | `Levels/Level04AdvancedIntegration.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `MonochromeBitmapConverter` | `EricksonLopez.Printing.EscPos.Imaging` | Pure C# converter (`ConvertRgbToPacked1Bit`, `ConvertRgbaToPacked1Bit`, `ConvertBmpToPacked1Bit`, `BuildEscPosRasterCommand`). | `ArrayPool<int>` | `Advanced` | `Levels/Level04AdvancedIntegration.cs`, `Levels/Level11ApiCoverageGate.cs` |

### 2.4. `EricksonLopez.Printing.EscPos.Status` (`Infrastructure`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `EscPosPrinterStatus` | `EricksonLopez.Printing.EscPos.Status` | Immutable 10-flag hardware sensor status record. | `None` | `Basic` | `Levels/Level10EnterpriseArchitecture.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `EscPosStatusCommands` | `EricksonLopez.Printing.EscPos.Status` | Pre-allocated `ReadOnlyMemory<byte>` `DLE EOT 1..4` queries. | `ReadOnlyMemory<byte>` | `Basic` | `Levels/Level10EnterpriseArchitecture.cs` |
| `EscPosStatusParser` | `EricksonLopez.Printing.EscPos.Status` | Zero-allocation byte parser (`IsValidStatusByte`, `Parse`, `TryParse` overloads, single-byte decoders). | `EscPosPrinterStatus` | `Advanced` | `Levels/Level10EnterpriseArchitecture.cs`, `Levels/Level11ApiCoverageGate.cs` |

### 2.5. `EricksonLopez.Printing.Serial` (`Infrastructure`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `SerialPrinterClientOptions` | `EricksonLopez.Printing` | Serial COM options (`PortName`, `BaudRate`, `Parity`, `DataBits`, `StopBits`, `Handshake`, `DtrEnable`, `RtsEnable`, timeouts). | `System.IO.Ports` | `Basic` | `Levels/Level02FullConfiguration.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `SerialPrinterClient` | `EricksonLopez.Printing.Serial` | RS-232 / Virtual COM driver enforcing `SemaphoreSlim(1, 1)` mutual exclusion. | `SerialPort`, `IPrinterClient` | `Advanced` | `Levels/Level11ApiCoverageGate.cs` |
| `PrintingSerialServiceCollectionExtensions` | `EricksonLopez.Printing` | DI extensions `AddSerialPrinter` and `AddKeyedSerialPrinter`. | `IServiceCollection` | `Intermediate` | `Levels/Level02FullConfiguration.cs` |

### 2.6. `EricksonLopez.Printing.SignalR` (`Infrastructure`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `PrintAgentScope` | `EricksonLopez.Printing.SignalR` | Validated 4D multi-tenant routing scope (`TenantId`, `CompanyId`, `BranchId`, `PrinterId`). | `EricksonLopez.Result` | `Basic` | `Levels/Level09RemoteDispatchSignalR.cs` |
| `PrinterHubOptions` | `EricksonLopez.Printing.SignalR` | Hub claim types, RBAC permissions, `AllowCompanyWideBranchAccess`, and `MaxPayloadBytes`. | `None` | `Intermediate` | `Levels/Level02FullConfiguration.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ITenantPrintScopeValidator` | `EricksonLopez.Printing.SignalR` | Multi-tenant caller validation contract (`ValidateCaller`, `ResolveCallerScope`). | `ClaimsPrincipal`, `Result` | `Intermediate` | `Levels/Level09RemoteDispatchSignalR.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ClaimsTenantPrintScopeValidator` | `EricksonLopez.Printing.SignalR` | Fail-closed claims validator enforcing 4D isolation and permissions. | `IOptions<PrinterHubOptions>` | `Advanced` | `Levels/Level09RemoteDispatchSignalR.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ScopedPrintJobRequest` | `EricksonLopez.Printing.SignalR` | Strongly-scoped 4D dispatch request record. | `IPrintDocument` | `Basic` | `Levels/Level09RemoteDispatchSignalR.cs` |
| `PrintJobMessage` | `EricksonLopez.Printing.SignalR` | 9-field transport DTO record carrying 4D scope, Base64 payload, timestamp, and `IdempotencyKey`. | `DateTimeOffset` | `Basic` | `Levels/Level09RemoteDispatchSignalR.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `IPrinterHubClient` | `EricksonLopez.Printing.SignalR` | Typed client interface for edge daemons listening to `OnPrintJobReceived`. | `PrintJobMessage` | `Basic` | `Levels/Level09RemoteDispatchSignalR.cs` |
| `PrinterHub` | `EricksonLopez.Printing.SignalR` | `[Authorize]` SignalR hub managing 4D group enrollment, disconnect cleanup, and `GetPrinterGroupName`. | `Hub<IPrinterHubClient>` | `Advanced` | `Levels/Level09RemoteDispatchSignalR.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `IHubPrinterDispatcher` | `EricksonLopez.Printing.SignalR` | Multi-tenant dispatch abstraction (`DispatchAsync` overloads). | `IPrintDocument`, `Result` | `Intermediate` | `Levels/Level02FullConfiguration.cs`, `Levels/Level09RemoteDispatchSignalR.cs` |
| `HubPrinterDispatcher` | `EricksonLopez.Printing.SignalR` | `IHubPrinterDispatcher` implementation enforcing payload limits and RFC 9562 UUIDv7 job IDs. | `IHubContext`, `TimeProvider`, `ILogger` | `Advanced` | `Levels/Level09RemoteDispatchSignalR.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `PrintingSignalRServiceCollectionExtensions` | `EricksonLopez.Printing.SignalR` | `AddPrintingSignalR(Action<PrinterHubOptions>?)` DI extension. | `IServiceCollection` | `Basic` | `Levels/Level02FullConfiguration.cs` |
| `SignalRPrintingEventIds` | `EricksonLopez.Printing.SignalR` | Event IDs (2001–2003) for cloud dispatch telemetry. | `Microsoft.Extensions.Logging` | `Intermediate` | `Levels/Level10EnterpriseArchitecture.cs` |

### 2.7. `EricksonLopez.Printing.Zpl` (`CoreLibrary`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `ZplFont` | `EricksonLopez.Printing.Zpl` | Enum of native Zebra fonts (`Font0`, `FontA`..`FontH`). | `None` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ZplOrientation` | `EricksonLopez.Printing.Zpl` | Field rotation enum (`Normal`, `Rotated90`, `Inverted180`, `BottomUp270`). | `None` | `Basic` | `Levels/Level11ApiCoverageGate.cs` |
| `ZplPrintDocument` | `EricksonLopez.Printing.Zpl` | Lock-free cached UTF-8 `IPrintDocument` implementation. | `IPrintDocument` | `Intermediate` | `Levels/Level01QuickStart.cs` |
| `ZplSanitizer` | `EricksonLopez.Printing.Zpl` | Zero-reflection ZPL II command-injection sanitizer (`EscapeForFieldHex`, `StripControlInjectionSequences`, `ContainsHostCommandAttempt`, `SanitizeBarcodeData`). | `StringBuilder` | `Intermediate` | `Levels/Level08CustomizationAndExtensibility.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ZplBuilder` | `EricksonLopez.Printing.Zpl` | Fluent Zebra ZPL II compiler (`LabelDimensions`, `Text`, barcodes, `QrCode`, shapes, `Raw`, `Build`). | `StringBuilder`, `ZplFont` | `Basic` | `Levels/Level01QuickStart.cs`, `Levels/Level03RealWorldUseCases.cs`, `Levels/Level11ApiCoverageGate.cs` |

### 2.8. `EricksonLopez.Printing.Zpl.Imaging` (`Infrastructure`)

| Symbol | Namespace | Responsibility | Dependencies | Complexity | Showcase Reference |
|---|---|---|---|---|---|
| `ZplDitherAlgorithm` | `EricksonLopez.Printing.Zpl.Imaging` | Dithering algorithm enum (`Threshold`, `FloydSteinberg`). | `None` | `Basic` | `Levels/Level04AdvancedIntegration.cs` |
| `ZplGraphicFieldConverter` | `EricksonLopez.Printing.Zpl.Imaging` | Formats raw or ZPL II ASCII RLE-compressed `^GFA` commands. | `Convert.ToHexString` | `Advanced` | `Levels/Level04AdvancedIntegration.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `MonochromeBitmapConverter` | `EricksonLopez.Printing.Zpl.Imaging` | Pure C# converter (`ConvertRgbToPacked1Bit`, `ConvertRgbaToPacked1Bit`, `ConvertBmpToPacked1Bit`). | `ArrayPool<int>` | `Advanced` | `Levels/Level04AdvancedIntegration.cs`, `Levels/Level11ApiCoverageGate.cs` |
| `ZplImageBuilderExtensions` | `EricksonLopez.Printing.Zpl.Imaging` | Fluent `.Image()` (2 overloads) and `.GraphicField()` extensions safe under `safeMode: true`. | `ZplBuilder`, `ZplGraphicFieldConverter` | `Intermediate` | `Levels/Level04AdvancedIntegration.cs`, `Levels/Level11ApiCoverageGate.cs` |

---

## 3. Verification Metrics

- **Total Public Types Cataloged**: 46 across all 8 `src/` projects
- **Total Public Methods Covered by `ShowcaseCoverageScanner`**: `73 / 73` (**100.00%**)
- **Compilation**: `0` warnings, `0` errors under `Release` (`TreatWarningsAsErrors=true`)
