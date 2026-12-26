<!-- Copyright © Erickson Lopez. MIT License. -->
# Functional System Map — EricksonLopez.Printing (Archetype II)

This document models the end-to-end invariant-driven execution pipeline of `EricksonLopez.Printing` under **Archetype II (Mediation, Cross-Cutting State, Security, Resilience, and Hardware I/O)**, grounded strictly in the real public types inventoried in [api-inventory.md](api-inventory.md).

---

## 1. End-to-End Archetype II Transition Flow

```mermaid
flowchart LR
    S1["1. Application Entry & Scope Resolution"] --> S2["2. Pipeline Interception & Security Guard"]
    S2 --> S3["3. Resource Acquisition (Socket / Pool / COM)"]
    S3 --> S4["4. Core Bytecode & Raster Execution"]
    S4 --> S5["5. Telemetry, Status & Result Wrapping"]
    S5 --> S6["6. Deterministic Release & Disposal"]
```

### Transition Contracts Table

| Stage | Input Type | Responsible Component(s) | Observable Mutation / Side Effect | Output Type |
|---|---|---|---|---|
| **1. Application Entry & Context/Tenant Resolution** | Raw domain order/label data, `ClaimsPrincipal?`, tenant/company/branch/printer strings | `EscPosBuilder`, `ZplBuilder`, `RawPrintDocument`, `ClaimsTenantPrintScopeValidator`, `PrintAgentScope.Create()` | Validates non-null/bounded dimensions; normalizes 4D routing scope (`tenant:...:company:...:branch:...:printer:...`); compiles immutable `IPrintDocument`. | `IPrintDocument` (`RawPrintDocument` or `ZplPrintDocument`), `Result<PrintAgentScope>` |
| **2. Pipeline Interception & Security/Policy Guard** | `IPrintDocument`, `ScopedPrintJobRequest`, `TcpPrinterClientOptions`, `SerialPrinterClientOptions`, `ResilientPrinterOptions`, `PrinterHubOptions` | `ResilientPrinterClient`, `EscPosBuilder` (`safeMode`), `ZplSanitizer`, `PrinterHub`, `HubPrinterDispatcher` | Strips/escapes injection delimiters (`ESC`/`GS`/`^`/`~`); enforces `MaxPayloadBytes`; validates `TimeoutMs > 0`, `Port 1..65535`, `WriteTimeoutMs`; short-circuits `document.IsEmpty == true`; rejects unauthenticated/cross-tenant hub callers. | Validated `IPrintDocument` / `PrintJobMessage` or immediate `Result<bool>.Failure(Error.Validation / Unauthorized / Forbidden)` |
| **3. Resource Acquisition** | `TcpPrinterClientOptions` or `SerialPrinterClientOptions` | `TcpPrinterClient`, `PooledTcpPrinterClient`, `SerialPrinterClient` | Acquires `SemaphoreSlim(1, 1)` gate (`PooledTcpPrinterClient` / `SerialPrinterClient`), opens or reuses `TcpClient` / `SerialPort`, links `CancellationTokenSource` with deadline watchdog. | Connected `Stream` (`NetworkStream` or `SerialPort.BaseStream`) |
| **4. Core Execution & Bytecode/Raster Streaming** | `IPrintDocument`, BMP/`ReadOnlySpan<byte>` pixels | `IPrintDocument.WriteToAsync()`, `MonochromeBitmapConverter`, `ZplGraphicFieldConverter`, `HubPrinterDispatcher` | Streams `ReadOnlyMemory<byte>` directly into socket/serial stream; diffuses pixels via `ArrayPool<int>` 2-line window; emits Base64 `PrintJobMessage` via SignalR `Clients.Group(...)`. | Flushed hardware byte stream or SignalR backplane delivery |
| **5. Structured Telemetry, Hardware Status & Result Wrapping** | Socket/IO/Timeout/Cancel outcomes or `DLE EOT 1..4` response bytes | `ResilientPrinterClient`, `EscPosStatusParser`, `PrintingEventIds`, `SignalRPrintingEventIds` | Emits zero-alloc `LoggerMessage.Define` events (`1001..1011`, `2001..2003`); validates Epson `(b & 0x93) == 0x12` framing; maps failures to `PrintingErrorCodes` without throwing expected transport exceptions. | `Result<bool>` (`Success(true)` or `Error`), `EscPosPrinterStatus` |
| **6. Deterministic Release, Backplane Cleanup & Disposal** | Connection/gate handles, `Context.Items` tracked groups | `PooledTcpPrinterClient.Dispose()`, `DisposeAsync()`, `SerialPrinterClient.Dispose()`, `EscPosBuilder.Dispose()`, `PrinterHub.OnDisconnectedAsync()` | Releases `SemaphoreSlim`; returns `RecyclableMemoryStream` blocks to pool; removes connection from tracked SignalR groups on disconnect; resets broken pooled sockets before next job. | Cleanly released handles; subsequent `PrintAsync` throws `ObjectDisposedException` |

---

## 2. The 5 Formal Invariant Axes

### Axis 1: Caller Preconditions
- **Non-null & finite configuration**: `IPrinterClient.PrintAsync` throws `ArgumentNullException` for `null` documents; `TcpPrinterClientOptions` requires non-whitespace `Host`, `Port` in `1..65535`, `TimeoutMs > 0`, `LingerSeconds <= 65535`; `ResilientPrinterOptions` requires `MaxRetries >= 0`, non-negative `InitialDelay`/`MaxDelay`, and finite `BackoffMultiplier > 0`.
- **Single-threaded builders**: `EscPosBuilder` and `ZplBuilder` are single-threaded mutable composers; calling methods after `EscPosBuilder.Dispose()` throws `ObjectDisposedException`.
- **Authenticated 4D tenant scope**: `PrinterHub` is `[Authorize]` and `OnConnectedAsync` aborts unauthenticated connections; `PrintAgentScope.Create` rejects empty segments, `:` delimiters, control characters, and segments `> 128` chars.
- **Bounded imaging inputs**: `MonochromeBitmapConverter` rejects dimensions `<= 0` or `> MaxDimension` (`8192`) and invalid BMP headers/compression.

### Axis 2: Atomicity & Consistency Boundary
- **Builder-to-Document immutability**: Calling `.Build(...)` freezes the buffer into an immutable `IPrintDocument` (`RawPrintDocument` or `ZplPrintDocument`) that is thread-safe for concurrent reads (`GetMemory()`, `WriteToAsync()`).
- **Exclusive hardware channel serialization**: `PooledTcpPrinterClient` and `SerialPrinterClient` serialize all socket/COM transmissions through a `SemaphoreSlim(1, 1)` gate so concurrent callers never interleave ESC/POS or ZPL opcodes on the wire.
- **Physical non-atomicity beyond the socket**: Hardware paper thermal transfer and cutting have no rollback transaction. Once `writeStarted = true` on TCP/Serial, mid-stream failure returns `PrintingErrorCodes.TransmissionError` (`Result<bool>` failure), and `ResilientPrinterClient` **refuses to retry** unless `document.IsIdempotent == true` or `RetryOnTransmissionError == true`.

### Axis 3: Failure Model (`Result<T>` vs Guard Exceptions)
- **Expected operational failures (`Result<bool>`)**: Socket refusal/unreachable (`Printer.SocketError`), mid-stream I/O drop (`Printer.TransmissionError`), write deadline (`Printer.Timeout`), caller cancellation (`Printer.Canceled`), option validation errors (`Printer.InvalidOptions`), serial port locks (`Printer.SerialAccessDenied`, `Printer.InvalidPortName`, `Printer.SerialInvalidState`), oversized payloads (`Printer.PayloadTooLarge`), and SignalR backplane errors (`Printer.DispatchError`) are returned as strongly-typed `Result<bool>` failures via `EricksonLopez.Result`.
- **Guard & misuse exceptions**: Programming errors throw immediately: `ArgumentNullException` (`null` document/options), `ArgumentOutOfRangeException` / `ArgumentException` (invalid barcode digits/length, invalid enum, illegal ZPL delimiters), `NotSupportedException` (calling `.Raw(...)` when `safeMode: true`), `ObjectDisposedException` (calling `PrintAsync`/`WarmupAsync` after client disposal), and `HubException` (unauthorized SignalR hub enrollment).

### Axis 4: Temporal Semantics
- **Bounded I/O deadlines**: `TcpPrinterClient` and `PooledTcpPrinterClient` enforce `TimeoutMs` via `CancellationTokenSource.CreateLinkedTokenSource` + `CancelAfter`; `SerialPrinterClient` enforces `WriteTimeoutMs` (`> 0` or `Timeout.Infinite`) and `ReadTimeoutMs`.
- **Exponential backoff & equal jitter**: `ResilientPrinterClient` computes `delay = min(currentDelay * BackoffMultiplier, MaxDelay)` using an injectable `TimeProvider` (default `TimeProvider.System`). When `UseJitter == true`, each delay is scaled uniformly in `[0.5 * delay, 1.0 * delay]`.
- **Sortable cloud job correlation**: `HubPrinterDispatcher` stamps `PrintJobMessage.CreatedAt` from `TimeProvider.GetUtcNow()` and generates RFC 9562 UUIDv7 correlation IDs via `Guid.CreateVersion7(safeTimestamp)` when no explicit `IdempotencyKey` is supplied.

### Axis 5: Safety & Liveness Guarantees Under Concurrency
- **Zero byte interleaving**: `SemaphoreSlim(1, 1)` guarantees FIFO/serialized framing per physical printer endpoint in `PooledTcpPrinterClient` and `SerialPrinterClient`.
- **Race-safe disposal**: `PooledTcpPrinterClient` and `SerialPrinterClient` coordinate teardown using `Interlocked.CompareExchange` on `_disposeState` and acquire `_gate` before disposing underlying streams and sockets, preventing `SemaphoreSlim` corruption while throwing deterministic `ObjectDisposedException` to late callers.
- **Fail-closed hardware & security gates**: `EscPosStatusParser.TryParse` rejects zero-filled EOF reads (`0x00`) via `(b & 0x93) == 0x12`; `ClaimsTenantPrintScopeValidator` fails closed on missing tenant/company/branch claims; `EscPosBuilder` (`safeMode: true`) strips `ESC`/`FS`/`GS`/`DLE` from text while permitting trusted internal `AppendRawRaster` imaging channels (`BC-005`).

---

## 3. Runtime Interaction & Error Decision Diagrams

### 3.1. Resilient Retry & Physical Idempotency Decision Tree

```mermaid
flowchart TD
    START["ResilientPrinterClient.PrintAsync(document)"] --> VAL_OPT{"Options valid?"}
    VAL_OPT -- No --> RET_INV["Return Result Failure (Printer.InvalidOptions)"]
    VAL_OPT -- Yes --> CALL_INNER["Invoke inner IPrinterClient.PrintAsync(document)"]
    CALL_INNER --> CHECK_OK{"IsSuccess or Canceled?"}
    CHECK_OK -- Yes --> RET_OK["Return result"]
    CHECK_OK -- No --> CHECK_MAX{"attempts > MaxRetries?"}
    CHECK_MAX -- Yes --> RET_EXH["Log RetryExhausted and return failure"]
    CHECK_MAX -- No --> CHECK_TYPE{"Non-retryable ErrorType?"}
    CHECK_TYPE -- Yes --> RET_NON["Short-circuit (Validation/Unauthorized/Forbidden/NotFound/Conflict)"]
    CHECK_TYPE -- No --> CHECK_IDEM{"TransmissionError or Timeout AND !IsIdempotent?"}
    CHECK_IDEM -- Yes --> RET_IDEM["Abort retry to prevent duplicate paper"]
    CHECK_IDEM -- No --> DELAY["Task.Delay(effectiveDelay, TimeProvider)"]
    DELAY --> CALL_INNER
```

### 3.2. Pooled TCP & Race-Safe Disposal Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Idle : "new PooledTcpPrinterClient(options)"
    Idle --> Connecting : "WarmupAsync() or PrintAsync()"
    Connecting --> Connected : "Socket connected & StreamFactory ready"
    Connecting --> Idle : "SocketException or Timeout -> ResetConnection()"
    Connected --> Streaming : "Acquire SemaphoreSlim(1,1) -> WriteToAsync()"
    Streaming --> Connected : "FlushAsync() -> Release gate -> Result.Success"
    Streaming --> Idle : "IOException / Timeout -> ResetConnection() -> Release gate"
    Connected --> Disposing : "Dispose() or DisposeAsync()"
    Idle --> Disposing : "Dispose() or DisposeAsync()"
    Disposing --> Disposed : "Interlocked gate drain & socket close"
    Disposed --> [*] : "Subsequent PrintAsync() throws ObjectDisposedException"
```
