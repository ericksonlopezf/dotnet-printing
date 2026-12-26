<!-- Copyright © Erickson Lopez. MIT License. -->
# System Architecture Guide — EricksonLopez.Printing

This guide details the architectural topology, AST-grounded package dependencies, runtime interaction sequences, state transitions, and error handling trees governing the `EricksonLopez.Printing` ecosystem.

---

## 1. Architectural Vision & Core Invariants

1. **OS Agnosticism & Container-First Execution**: Zero dependencies on Windows Print Spooler (`winspool.drv`), GDI+, or unmanaged native graphics libraries (`SkiaSharp`), enabling identical execution on Linux Alpine containers, macOS, and Windows.
2. **Pure `.NET 10 LTS` (`net10.0`) & Native AOT Compatibility**: Seven of eight packages compile with `<IsAotCompatible>true</IsAotCompatible>` and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`. `EricksonLopez.Printing.SignalR` targets standard ASP.NET Core hosting (`<IsAotCompatible>false</IsAotCompatible>`).
3. **Railway-Oriented Functional Error Handling**: Expected network, timeout, serial lock, and validation failures return `Result<bool>` from `EricksonLopez.Result` (`PrintingErrorCodes`).
4. **Zero-Copy Memory Layout & LOH Avoidance**: Uses `IPrintDocument.GetMemory()`, `WriteToAsync()`, `RecyclableMemoryStreamManager`, and `ArrayPool<int>` sliding-window dithering buffers.
5. **Decoupled Satellite Architecture**: Heavy or specialized capabilities (`EscPos.Imaging`, `Zpl.Imaging`, `EscPos.Status`, `Serial`, `SignalR`) are opt-in satellites referencing core abstractions.

---

## 2. Package Topology & Layer Dependencies (`flowchart TD`)

```mermaid
flowchart TD
    APP["Consumer Application / Edge Daemon / API"] --> CORE["EricksonLopez.Printing (CoreLibrary)"]
    APP --> ESCPOS["EricksonLopez.Printing.EscPos (CoreLibrary)"]
    APP --> ZPL["EricksonLopez.Printing.Zpl (CoreLibrary)"]
    APP --> ESCPOS_IMG["EricksonLopez.Printing.EscPos.Imaging (Infrastructure)"]
    APP --> ZPL_IMG["EricksonLopez.Printing.Zpl.Imaging (Infrastructure)"]
    APP --> STATUS["EricksonLopez.Printing.EscPos.Status (Infrastructure)"]
    APP --> SERIAL["EricksonLopez.Printing.Serial (Infrastructure)"]
    APP --> SIGNALR["EricksonLopez.Printing.SignalR (Infrastructure)"]

    ESCPOS --> CORE
    ZPL --> CORE
    SERIAL --> CORE
    SIGNALR --> CORE
    ESCPOS_IMG --> ESCPOS
    ESCPOS_IMG --> CORE
    ZPL_IMG --> ZPL
    ZPL_IMG --> CORE
```

---

## 3. End-to-End Functional Flow (`flowchart LR`)

```mermaid
flowchart LR
    ENTRY["1. Entry & Scope Resolution"] --> GUARD["2. Security & Options Guard"]
    GUARD --> ACQ["3. Resource Acquisition (Socket / Pool / COM)"]
    ACQ --> EXEC["4. Bytecode & Raster Streaming"]
    EXEC --> TELEM["5. Telemetry & Result Wrapping"]
    TELEM --> REL["6. Release & Deterministic Disposal"]
```

---

## 4. Runtime Sequence Diagrams (`sequenceDiagram`)

### 4.1. Persistent Pooled TCP Transmission (`PooledTcpPrinterClient`)

```mermaid
sequenceDiagram
    autonumber
    participant App as "Client Application"
    participant PooledClient as "PooledTcpPrinterClient"
    participant Gate as "SemaphoreSlim(1,1)"
    participant Socket as "NetworkStream / TcpClient"
    participant Printer as "Network Printer (Port 9100)"

    App->>PooledClient: "PrintAsync(IPrintDocument, CancellationToken)"
    alt "document.IsEmpty == true"
        PooledClient-->>App: "Result.Success(true) [Bypass]"
    else "document.IsEmpty == false"
        PooledClient->>Gate: "WaitAsync(CancellationToken)"
        activate Gate
        PooledClient->>PooledClient: "EnsureConnectedAsync()"
        alt "Socket null or disconnected"
            PooledClient->>Socket: "ConnectAsync(Host, Port)"
            Socket->>Printer: "TCP SYN / ACK Handshake"
        end
        PooledClient->>Socket: "document.WriteToAsync(stream)"
        Socket->>Printer: "Raw command byte stream"
        PooledClient->>Socket: "FlushAsync()"
        PooledClient->>Gate: "Release()"
        deactivate Gate
        PooledClient-->>App: "Result.Success(true)"
    end
```

### 4.2. Cloud-to-Edge 4D Tenant-Isolated SignalR Dispatch

```mermaid
sequenceDiagram
    autonumber
    participant Backend as "Cloud Backend (SaaS)"
    participant Dispatcher as "HubPrinterDispatcher"
    participant Hub as "PrinterHub"
    participant EdgeAgent as "Edge Agent (IPrinterHubClient)"
    participant LocalPrinter as "IPrinterClient (TCP / Serial)"

    EdgeAgent->>Hub: "RegisterPrinter(printerName, branchId)"
    Hub->>Hub: "ITenantPrintScopeValidator.ResolveCallerScope()"
    Hub->>Hub: "Groups.AddToGroupAsync(groupKey)"
    Backend->>Dispatcher: "DispatchAsync(ScopedPrintJobRequest)"
    Dispatcher->>Dispatcher: "PrintAgentScope.Create() & MaxPayloadBytes check"
    Dispatcher->>Hub: "Clients.Group(groupKey).OnPrintJobReceived(PrintJobMessage)"
    Hub->>EdgeAgent: "OnPrintJobReceived(PrintJobMessage)"
    EdgeAgent->>LocalPrinter: "PrintAsync(RawPrintDocument)"
    LocalPrinter-->>EdgeAgent: "Result.Success(true)"
    Dispatcher-->>Backend: "Result.Success(true)"
```

---

## 5. Hardware Diagnostic State Machine (`stateDiagram-v2`)

```mermaid
stateDiagram-v2
    [*] --> Standby : "EscPosStatusParser ready"
    Standby --> Querying : "Send EscPosStatusCommands (DLE EOT 1..4)"
    Querying --> ValidatingFrame : "Read 4 response bytes"
    ValidatingFrame --> InvalidFrame : "IsValidStatusByte() == false"
    ValidatingFrame --> DecodingSensors : "All 4 bytes match (b & 0x93) == 0x12"
    InvalidFrame --> Standby : "TryParse returns false"

    state DecodingSensors {
        [*] --> CheckPaperAndCover
        CheckPaperAndCover --> Healthy : "IsOnline == true"
        CheckPaperAndCover --> Faulted : "IsPaperOut or IsCoverOpen or HasError"
    }

    Healthy --> ReadyToPrint : "Allow PrintAsync()"
    Faulted --> HoldQueue : "Pause dispatch & alert operator"
```

---

## 6. Structural Contract Model (`classDiagram`)

```mermaid
classDiagram
    class IPrinterClient {
        <<interface>>
        +PrintAsync(IPrintDocument, CancellationToken) Task~Result~bool~~
    }
    class IPrintDocument {
        <<interface>>
        +DocumentName string
        +IsEmpty bool
        +IsIdempotent bool
        +IdempotencyKey string
        +GetBytes() byte[]
        +GetMemory() ReadOnlyMemory~byte~
        +WriteToAsync(Stream, CancellationToken) ValueTask
    }
    class RawPrintDocument {
        +CopyFrom(ReadOnlySpan~byte~, string, string, bool) RawPrintDocument
    }
    class ZplPrintDocument
    class TcpPrinterClient
    class PooledTcpPrinterClient {
        +WarmupAsync(CancellationToken) Task
        +TryWarmupAsync(CancellationToken) Task~Result~bool~~
    }
    class ResilientPrinterClient
    class SerialPrinterClient

    IPrintDocument <|.. RawPrintDocument
    IPrintDocument <|.. ZplPrintDocument
    IPrinterClient <|.. TcpPrinterClient
    IPrinterClient <|.. PooledTcpPrinterClient
    IPrinterClient <|.. ResilientPrinterClient
    IPrinterClient <|.. SerialPrinterClient
    ResilientPrinterClient o-- IPrinterClient
```

---

## 7. Resilience & Physical Idempotency Decision Tree (`flowchart TD`)

```mermaid
flowchart TD
    IN["ResilientPrinterClient.PrintAsync(doc)"] --> OPT{"Options valid?"}
    OPT -- No --> FAIL_OPT["Return Printer.InvalidOptions"]
    OPT -- Yes --> EXEC["Call innerClient.PrintAsync(doc)"]
    EXEC --> OK{"IsSuccess or Canceled?"}
    OK -- Yes --> DONE["Return result"]
    OK -- No --> MAX{"attempts > MaxRetries?"}
    MAX -- Yes --> EXH["Log RetryExhausted & return error"]
    MAX -- No --> NONRET{"Validation / Unauthorized / Forbidden / NotFound / Conflict?"}
    NONRET -- Yes --> SHORT["Short-circuit immediately"]
    NONRET -- No --> IDEM{"(TransmissionError or Timeout) and !IsIdempotent?"}
    IDEM -- Yes --> ABORT["Abort retry (Golden Rule of Physical Idempotency)"]
    IDEM -- No --> WAIT["Task.Delay(effectiveDelay, TimeProvider)"]
    WAIT --> EXEC
```
