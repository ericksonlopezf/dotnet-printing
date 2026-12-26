<!-- Copyright © Erickson Lopez. MIT License. -->
# Showcase Project Guide — EricksonLopez.Printing.Showcase

The **Showcase** project ([`samples/EricksonLopez.Printing.Showcase`](../samples/EricksonLopez.Printing.Showcase)) serves as the **executable documentation and official reference implementation** for the entire `EricksonLopez.Printing` library ecosystem.

It fulfills two primary purposes:
1. **Technical Verification**: Proves that 100% of the public API surface compiles, executes cleanly, and functions consistently on the .NET 10.0 LTS (`net10.0`) runtime.
2. **Progressive Learning Path**: Enables engineers to explore printing concepts step-by-step from foundational bytecode theory to distributed enterprise cloud architectures.

---

## 1. Running the Showcase CLI

Launch the showcase directly on `.NET 10 LTS` (`net10.0`) via the `dotnet run` CLI.

### Interactive Terminal Menu
```bash
dotnet run --project samples/EricksonLopez.Printing.Showcase --framework net10.0
```
Displays an interactive CLI menu allowing selection of specific levels or automated full-suite execution.

### Cascading Execution (All Levels)
```bash
dotnet run --project samples/EricksonLopez.Printing.Showcase -c Release -- --all
```
Sequentially runs all 12 progressive learning levels (Level 00 through Level 11), completing full-suite validation in under 1 second.

### Executing a Specific Level
```bash
# Execute Level 03 (Real-World Production Scenarios: kitchen orders, invoices, pallet tags)
dotnet run --project samples/EricksonLopez.Printing.Showcase --framework net10.0 -- 03

# Execute Level 05 (Concurrency, Ephemeral vs Pooled Sockets, Cooperative Cancellation)
dotnet run --project samples/EricksonLopez.Printing.Showcase --framework net10.0 -- 05

# Execute Level 07 (Throughput & Microsecond Compilation Benchmarks)
dotnet run --project samples/EricksonLopez.Printing.Showcase --framework net10.0 -- 07

# Execute Level 09 (Web-to-Edge Remote Dispatch with SignalR)
dotnet run --project samples/EricksonLopez.Printing.Showcase --framework net10.0 -- 09
```

---

## 2. Progressive Learning Level Architecture

The Showcase is structured into **12 progressive levels**:

```mermaid
graph TD
    L00["Level 00: Conceptual Foundations"] --> L01["Level 01: Quick Start"]
    L01 --> L02["Level 02: Full Configuration & DI"]
    L02 --> L03["Level 03: Real-World Use Cases"]
    L03 --> L04["Level 04: Advanced Imaging & Dithering"]
    L04 --> L05["Level 05: Concurrency & Sockets"]
    L05 --> L06["Level 06: Resilience & Physical Idempotency"]
    L06 --> L07["Level 07: Scalability & Throughput"]
    L07 --> L08["Level 08: Extensibility & Decorators"]
    L08 --> L09["Level 09: SignalR Remote Dispatch"]
    L09 --> L10["Level 10: Enterprise Hardware Telemetry"]
    L10 --> L11["Level 11: Comprehensive Public API Coverage Gate"]
```

### Level Catalog

| Level | Source File | Core Topics | Key APIs Covered |
|---|---|---|---|
| **00 — Conceptual** | `Levels/Level00Conceptual.cs` | Design philosophy, bypassing `winspool.drv` and GDI+, architectural trade-offs. | Conceptual abstractions. |
| **01 — Quick Start** | `Levels/Level01QuickStart.cs` | Basic ESC/POS receipts, ZPL II labels, and `RawPrintDocument`. | `EscPosBuilder`, `ZplBuilder`, `RawPrintDocument`, `IPrinterClient`. |
| **02 — Full Configuration** | `Levels/Level02FullConfiguration.cs` | Complete DI registration and Native AOT `JsonSerializerContext` serialization. | `PrintingServiceCollectionExtensions`, `PrintingSerialServiceCollectionExtensions`, `PrintingSignalRServiceCollectionExtensions`, `PrintingShowcaseJsonContext`. |
| **03 — Real-World Use Cases** | `Levels/Level03RealWorldUseCases.cs` | 4 complete industrial scenarios: Kitchen order, VAT tax invoice with drawer kick, retail ticket with EAN-13/Code128, and Zebra logistics pallet tag. | `EscPosBuilder`, `ZplBuilder`. |
| **04 — Advanced Imaging** | `Levels/Level04AdvancedIntegration.cs` | Pure managed monochrome bitmap processing, synthetic BMP creation, Floyd-Steinberg vs Threshold dithering, and Zebra `^GF` graphic fields. | `MonochromeBitmapConverter`, `EscPosImageBuilderExtensions`, `ZplGraphicFieldConverter`, `ZplImageBuilderExtensions`. |
| **05 — Concurrency** | `Levels/Level05ProcessingAndConcurrency.cs` | 20-thread burst concurrency, ephemeral vs persistent socket comparison, and cooperative cancellation via `CancellationToken`. | `TcpPrinterClient`, `PooledTcpPrinterClient`, `CancellationTokenSource`. |
| **06 — Error Handling & Resilience** | `Levels/Level06ErrorHandlingAndClassification.cs` | Resilient retry decorator (`ResilientPrinterClient`), `.WithRetry()`, error taxonomy (`PrintingErrorCodes`), and the Golden Rule of Physical Idempotency. | `ResilientPrinterClient`, `ResilientPrinterOptions`, `ResilientPrintingExtensions`, `PrintingErrorCodes`. |
| **07 — Throughput & Streaming** | `Levels/Level07ScalabilityAndThroughput.cs` | Benchmarks compiling 1,000 receipts and labels in microseconds, and zero-allocation asynchronous streaming via `WriteToAsync`. | `IPrintDocument.WriteToAsync`, `RecyclableMemoryStreamManager`. |
| **08 — Extensibility** | `Levels/Level08CustomizationAndExtensibility.cs` | Implementing a custom electronic journal auditing decorator (`AuditingJournalPrinterClient`) and dynamic template document (`DynamicTemplatePrintDocument`). | Extensibility of `IPrinterClient` and `IPrintDocument`. |
| **09 — Remote Dispatch** | `Levels/Level09RemoteDispatchSignalR.cs` | Cloud SaaS-to-edge dispatch via `HubPrinterDispatcher`, `PrinterHub`, and edge client (`IPrinterHubClient`). | `PrinterHub`, `HubPrinterDispatcher`, `IPrinterHubClient`, `PrintJobMessage`. |
| **10 — Enterprise Telemetry** | `Levels/Level10EnterpriseArchitecture.cs` | Real-time `DLE EOT 1..4` hardware sensor queries, zero-allocation status parsing (`EscPosStatusParser`), and structured telemetry with `PrintingEventIds`. | `EscPosStatusCommands`, `EscPosStatusParser`, `EscPosPrinterStatus`, `PrintingEventIds`. |
| **11 — API Coverage Gate** | `Levels/Level11ApiCoverageGate.cs` | Exhaustive gate covering secondary overloads, `TryWarmupAsync`, `SelectCodePage`, `CutWithFeed`, `ConvertRgbaToPacked1Bit`, `SanitizeBarcodeData`, `EscPosStatusParser.Parse`, and `PrinterHub` lifecycle methods. | All 8 `src/` packages (`100.00%` AST coverage). |

---

## 3. Quality & Verification Guarantees

- **100% Public API Coverage**: The Showcase consumes and validates every public type and all `73 / 73` public methods cataloged in [docs/showcase/api-inventory.md](showcase/api-inventory.md).
- **Zero Fictitious APIs**: Every method and property matches the active assembly metadata; the project compiles with `TreatWarningsAsErrors=true`.
- **Runtime Verified**: Compiles and runs cleanly on .NET 10.0 LTS (`net10.0`).
