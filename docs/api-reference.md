<!-- Copyright © Erickson Lopez. MIT License. -->
# API Reference — EricksonLopez.Printing

Microsoft Learn-style technical reference for the public API surface of the `EricksonLopez.Printing` ecosystem on `.NET 10 LTS` (`net10.0`). Every member entry conforms to the 12-section contractual specification and traces directly to [docs/showcase/api-inventory.md](showcase/api-inventory.md).

---

## `EricksonLopez.Printing.IPrinterClient.PrintAsync`

### 1. Signature
```csharp
Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `document` | `IPrintDocument` | Immutable print payload containing raw ESC/POS, ZPL II, or binary printer commands. | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token propagated to connection, write, and retry wait operations. | Returns `Printer.Canceled` or throws `OperationCanceledException` when canceled. | `default` |

### 3. Returns
`Task<Result<bool>>` — Returns `Result<bool>.Success(true)` when the document bytes are flushed (or skipped because `document.IsEmpty` is `true`); otherwise returns an `Error` with a `PrintingErrorCodes` code.

### 4. Exceptions & Failure Contracts
- Guard exception: `ArgumentNullException` when `document` is `null`; `ObjectDisposedException` on disposed stateful clients (`PooledTcpPrinterClient`, `SerialPrinterClient`).
- Operational failures via `Result<bool>`: `Printer.SocketError`, `Printer.TransmissionError`, `Printer.Timeout`, `Printer.Canceled`, `Printer.InvalidOptions`, `Printer.SerialAccessDenied`, `Printer.InvalidPortName`, `Printer.SerialInvalidState`.

### 5. Remarks
Implementations must be Native AOT compatible and avoid throwing expected I/O exceptions into application business handlers.

### 6. Basic Example
```csharp
using System;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class BasicPrintExample
{
    public static async Task PrintAsync(IPrinterClient client, IPrintDocument doc)
    {
        var result = await client.PrintAsync(doc);
        if (result.IsFailure)
        {
            Console.WriteLine($"[{result.Error.Code}] {result.Error.Description}");
        }
    }
}
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Result;

public static class AdvancedPrintExample
{
    public static Task<Result<bool>> PrintWithTimeoutAsync(IPrinterClient client, IPrintDocument doc, CancellationToken ct) =>
        client.WithRetry(opt =>
        {
            opt.MaxRetries = 2;
            opt.UseJitter = true;
        }).PrintAsync(doc, ct);
}
```

### 8. Best Practices
- Inject `IPrinterClient` via dependency injection (`AddTcpPrinter`, `AddPooledTcpPrinter`, `AddSerialPrinter`) and propagate HTTP/worker `CancellationToken`.

### 9. Performance Profile
Zero-copy streaming when backed by `RawPrintDocument` or `ZplPrintDocument` (`GetMemory()` / `WriteToAsync()`); zero exceptions on expected disconnects.

### 10. Common Errors
- Passing `null` for `document` throws `ArgumentNullException` instead of returning a `Result<bool>` failure.

### 11. When to Use
Any application layer or domain handler dispatching compiled print documents to local or network hardware.

### 12. When NOT to Use
Do not use `IPrinterClient` directly for cloud-to-edge SignalR dispatch across NAT firewalls; use `IHubPrinterDispatcher` from `EricksonLopez.Printing.SignalR`.

---

## `EricksonLopez.Printing.IPrintDocument.WriteToAsync`

### 1. Signature
```csharp
ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `stream` | `Stream` | Writable destination stream (`NetworkStream`, `SerialPort.BaseStream`, `MemoryStream`). | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token checked during asynchronous stream writes. | Propagates `OperationCanceledException` when canceled. | `default` |

### 3. Returns
`ValueTask` — Completes synchronously when backed by an in-memory buffer or asynchronously over socket/serial streams.

### 4. Exceptions & Failure Contracts
- Guard exception: `ArgumentNullException` when `stream` is `null`.
- Transport stream exceptions (`IOException`, `OperationCanceledException`) are caught by `IPrinterClient` implementations and converted into `Result<bool>` failures.

### 5. Remarks
Enables direct zero-copy streaming without allocating intermediate defensive `byte[]` copies on every print job.

### 6. Basic Example
```csharp
using System.IO;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class StreamExample
{
    public static async Task WriteToBufferAsync(IPrintDocument doc)
    {
        using var ms = new MemoryStream();
        await doc.WriteToAsync(ms);
    }
}
```

### 7. Advanced Example
```csharp
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class CancellationStreamExample
{
    public static async Task StreamSafelyAsync(IPrintDocument doc, Stream target, CancellationToken ct)
    {
        if (!doc.IsEmpty)
        {
            await doc.WriteToAsync(target, ct);
        }
    }
}
```

### 8. Best Practices
- Prefer `WriteToAsync` and `GetMemory()` over `GetBytes()` inside custom `IPrinterClient` transports.

### 9. Performance Profile
`0 B` intermediate heap allocation for `RawPrintDocument`; cached UTF-8 `ReadOnlyMemory<byte>` for `ZplPrintDocument`.

### 10. Common Errors
- Forgetting to guard `ArgumentNullException.ThrowIfNull(stream)` in custom `IPrintDocument` implementations.

### 11. When to Use
Inside `IPrinterClient` implementations or stream-based hardware simulators.

### 12. When NOT to Use
When encoding Base64 payloads for SignalR (`PrintJobMessage`); use `GetMemory().Span` with `Convert.ToBase64String`.

---

## `EricksonLopez.Printing.RawPrintDocument.CopyFrom`

### 1. Signature
```csharp
public static RawPrintDocument CopyFrom(
    ReadOnlySpan<byte> bytes,
    string documentName = "PrintJob",
    string? idempotencyKey = null,
    bool isIdempotent = false);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `bytes` | `ReadOnlySpan<byte>` | Source binary span copied defensively into a newly allocated internal array. | Copied immediately; caller may reuse `bytes` after return. | Required |
| `documentName` | `string` | Document identifier for telemetry. | Non-null (`ArgumentNullException`). | `"PrintJob"` |
| `idempotencyKey` | `string?` | Optional deduplication key for retries and edge agents. | Preserved verbatim when non-null. | `null` |
| `isIdempotent` | `bool` | Controls whether mid-stream failures may be retried without duplicating physical prints. | Keep `false` for physical checkout/fiscal receipts. | `false` |

### 3. Returns
`RawPrintDocument` — Immutable, thread-safe print document isolated from subsequent mutations to the caller's span or rented buffer.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` when `documentName` is `null`.

### 5. Remarks
Use `CopyFrom` when the source span comes from `stackalloc`, `ArrayPool<byte>`, or a mutable buffer that will be reused immediately; use the `RawPrintDocument(byte[], ...)` constructor when transferring ownership of a dedicated array for zero-copy wrapping.

### 6. Basic Example
```csharp
using System;
using EricksonLopez.Printing;

public static class CopyFromBasic
{
    public static RawPrintDocument CreateFromStack()
    {
        ReadOnlySpan<byte> initCmd = [0x1B, 0x40, 0x0A];
        return RawPrintDocument.CopyFrom(initCmd, "InitTicket");
    }
}
```

### 7. Advanced Example
```csharp
using System.Buffers;
using System.Text;
using EricksonLopez.Printing;

public static class CopyFromPooled
{
    public static RawPrintDocument CreateFromPooledBuffer(string text, string key)
    {
        var rented = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(text.Length));
        try
        {
            var written = Encoding.UTF8.GetBytes(text, rented);
            return RawPrintDocument.CopyFrom(rented.AsSpan(0, written), "PooledJob", key, isIdempotent: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented, clearArray: true);
        }
    }
}
```

### 8. Best Practices
- Use `CopyFrom` with `ArrayPool<byte>` or `stackalloc` to avoid mutating backing arrays after `Build`.

### 9. Performance Profile
Single `bytes.ToArray()` allocation (`O(n)` copy); subsequent `GetMemory()` and `WriteToAsync()` calls allocate `0 B`.

### 10. Common Errors
- Passing a pooled array directly to `new RawPrintDocument(rented, ...)` and returning `rented` to `ArrayPool` before printing completes.

### 11. When to Use
Constructing immutable documents from temporary spans or pooled buffers.

### 12. When NOT to Use
When the caller already owns an immutable `byte[]` that will never be mutated; pass it directly to `new RawPrintDocument(byte[], ...)`.

---

## `EricksonLopez.Printing.TcpPrinterClient.PrintAsync`

### 1. Signature
```csharp
public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `document` | `IPrintDocument` | Document payload to transmit over TCP port 9100. | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cancels connect/flush and maps to `Printer.Canceled`. | `default` |

### 3. Returns
`Task<Result<bool>>` — `Result<bool>.Success(true)` on flush or empty-document bypass; otherwise `Printer.InvalidOptions`, `Printer.SocketError`, `Printer.TransmissionError`, `Printer.Timeout`, or `Printer.Canceled`.

### 4. Exceptions & Failure Contracts
- Guard exception: `ArgumentNullException` if `document` is `null`.
- Expected failures (`Result<bool>`): negative/zero `TimeoutMs`, whitespace `Host`, out-of-range `Port` (`< 1` or `> 65535`), `LingerSeconds > 65535` return `Printer.InvalidOptions`. Pre-write timeouts return `Printer.SocketError`; post-write timeouts return `Printer.Timeout`; `IOException` returns `Printer.TransmissionError`.

### 5. Remarks
Opens a fresh ephemeral `TcpClient` per print invocation and closes it immediately after `FlushAsync`. Supports optional `ILogger<TcpPrinterClient>` using zero-allocation `LoggerMessage.Define`.

### 6. Basic Example
```csharp
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class TcpBasic
{
    public static Task SendAsync(IPrintDocument doc)
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions { Host = "192.168.1.200", Port = 9100 });
        return client.PrintAsync(doc);
    }
}
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using Microsoft.Extensions.Logging;

public static class TcpLogged
{
    public static Task SendLoggedAsync(IPrintDocument doc, ILogger<TcpPrinterClient> logger, CancellationToken ct)
    {
        var client = new TcpPrinterClient(
            new TcpPrinterClientOptions { Host = "192.168.1.200", TimeoutMs = 3000, NoDelay = true, LingerSeconds = 0 },
            logger);
        return client.PrintAsync(doc, ct);
    }
}
```

### 8. Best Practices
- Configure `NoDelay = true` and `LingerSeconds = 0` to eliminate Nagle delays and `TIME_WAIT` socket buildup.

### 9. Performance Profile
One TCP 3-way handshake per job; zero-copy `WriteToAsync` streaming over `NetworkStream`.

### 10. Common Errors
- Setting `TimeoutMs <= 0` returns `Printer.InvalidOptions`.
- Using ephemeral `TcpPrinterClient` under burst concurrency against single-connection thermal printers causes connection refused errors.

### 11. When to Use
Intermittent or shared network printers with low print frequency.

### 12. When NOT to Use
High-volume POS checkout lanes; use `PooledTcpPrinterClient` instead.

---

## `EricksonLopez.Printing.PooledTcpPrinterClient.WarmupAsync`

### 1. Signature
```csharp
public Task WarmupAsync(CancellationToken cancellationToken = default);
public Task<Result<bool>> TryWarmupAsync(CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Throws `ObjectDisposedException` if client is disposed. | `default` |

### 3. Returns
`WarmupAsync` returns `Task`; `TryWarmupAsync` returns `Task<Result<bool>>` (`Success(true)` or `Printer.InvalidOptions` / `Printer.SocketError` / `Printer.Canceled`).

### 4. Exceptions & Failure Contracts
- Both throw `ObjectDisposedException` if the client is disposed.
- `WarmupAsync` throws `InvalidOperationException` on invalid options and `SocketException` on connection failure; `TryWarmupAsync` returns those as `Result<bool>` failures.

### 5. Remarks
Pre-establishes the persistent socket during startup or readiness probes to eliminate TCP handshake latency on the first POS receipt.

### 6. Basic Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class PooledWarmupBasic
{
    public static async Task<bool> WarmupAsync(PooledTcpPrinterClient client, CancellationToken ct)
    {
        var result = await client.TryWarmupAsync(ct);
        return result.IsSuccess;
    }
}
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using Microsoft.Extensions.Logging;

public static class PooledLifecycle
{
    public static async Task PrintWithWarmupAsync(TcpPrinterClientOptions options, ILogger<PooledTcpPrinterClient> logger, IPrintDocument doc, CancellationToken ct)
    {
        await using var client = new PooledTcpPrinterClient(options, logger);
        await client.WarmupAsync(ct);
        await client.PrintAsync(doc, ct);
    }
}
```

### 8. Best Practices
- Prefer `TryWarmupAsync` during application startup so offline printers degrade gracefully without crashing host boot.

### 9. Performance Profile
Single TCP handshake amortized across thousands of subsequent `PrintAsync` calls serialized via `SemaphoreSlim(1, 1)`.

### 10. Common Errors
- Calling `WarmupAsync` after `Dispose`/`DisposeAsync` throws `ObjectDisposedException`.

### 11. When to Use
High-throughput POS checkout terminals and warehouse label applicators.

### 12. When NOT to Use
Intermittent printers that drop idle TCP sockets aggressively or shared printers accessed by dozens of external workstations.

---

## `EricksonLopez.Printing.PooledTcpPrinterClient.PrintAsync`

### 1. Signature
```csharp
public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `document` | `IPrintDocument` | Document payload to transmit over the pooled TCP socket. | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cancels semaphore wait/I/O and maps to `Printer.Canceled`. | `default` |

### 3. Returns
`Task<Result<bool>>` — `Result<bool>.Success(true)` on flush; otherwise `Printer.InvalidOptions`, `Printer.SocketError`, `Printer.TransmissionError`, `Printer.Timeout`, or `Printer.Canceled`.

### 4. Exceptions & Failure Contracts
- Guard exceptions: `ArgumentNullException` if `document` is `null`; `ObjectDisposedException` if client has been disposed (including concurrent disposal races).
- Resets the pooled connection automatically on `SocketException`, `IOException`, or timeout before releasing the `SemaphoreSlim(1, 1)` gate.

### 5. Remarks
Uses `Socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0` to detect half-closed sockets and reconnect transparently.

### 6. Basic Example
```csharp
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class PooledBasic
{
    public static async Task PrintAsync(IPrintDocument doc)
    {
        await using var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "192.168.1.202" });
        await client.PrintAsync(doc);
    }
}
```

### 7. Advanced Example
```csharp
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class PooledBurst
{
    public static Task PrintConcurrentBurstAsync(PooledTcpPrinterClient client, IReadOnlyList<IPrintDocument> docs, CancellationToken ct)
    {
        var tasks = new Task[docs.Count];
        for (var i = 0; i < docs.Count; i++)
        {
            tasks[i] = client.PrintAsync(docs[i], ct);
        }
        return Task.WhenAll(tasks);
    }
}
```

### 8. Best Practices
- Register as `Singleton` via `AddPooledTcpPrinter` or `AddKeyedPooledTcpPrinter`.

### 9. Performance Profile
`0` extra TCP handshakes on steady state; `SemaphoreSlim` prevents hardware firmware buffer corruption.

### 10. Common Errors
- Disposing the client while background tasks continue invoking `PrintAsync` triggers `ObjectDisposedException`.

### 11. When to Use
Sustained multi-job or concurrent printing to a dedicated TCP port 9100 printer.

### 12. When NOT to Use
Exclusive RS-232 COM ports (use `SerialPrinterClient`).

---

## `EricksonLopez.Printing.ResilientPrinterClient.PrintAsync`

### 1. Signature
```csharp
public ResilientPrinterClient(
    IPrinterClient innerClient,
    ResilientPrinterOptions? options = null,
    ILogger<ResilientPrinterClient>? logger = null,
    TimeProvider? timeProvider = null);

public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `innerClient` | `IPrinterClient` | Underlying transport client (`TcpPrinterClient`, `PooledTcpPrinterClient`, `SerialPrinterClient`). | Non-null (`ArgumentNullException`). | Required |
| `options` | `ResilientPrinterOptions?` | Retry settings (`MaxRetries`, `InitialDelay`, `MaxDelay`, `BackoffMultiplier`, `RetryOnTransmissionError`, `UseJitter`). | `MaxRetries >= 0`, delays `>= 0`, `BackoffMultiplier > 0` and finite. | `null` (defaults) |
| `logger` | `ILogger<ResilientPrinterClient>?` | Optional logger emitting `PrintingEventIds.RetryAttempt` (`1010`) and `RetryExhausted` (`1011`). | Falls back to `NullLogger` when `null`. | `null` |
| `timeProvider` | `TimeProvider?` | Injectable time provider for deterministic tests. | Falls back to `TimeProvider.System` when `null`. | `null` |
| `document` | `IPrintDocument` | Print document whose `IsIdempotent` governs mid-stream retry safety. | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token checked across attempts and backoff waits. | Aborts retry loop immediately on cancellation. | `default` |

### 3. Returns
`Task<Result<bool>>` — Inner client result on success, non-retryable failure, or exhausted retries.

### 4. Exceptions & Failure Contracts
- Guard exception: `ArgumentNullException` if `innerClient` or `document` is `null`.
- Returns `Printer.InvalidOptions` if `MaxRetries < 0`, delays `< 0`, or `BackoffMultiplier <= 0` / non-finite.
- Never retries `ErrorType.Validation`, `Unauthorized`, `Forbidden`, `NotFound`, or `Conflict`, and aborts immediately on `Printer.TransmissionError` / `Printer.Timeout` when `!document.IsIdempotent && !options.RetryOnTransmissionError`.

### 5. Remarks
Also accessible fluently via `ResilientPrintingExtensions.WithRetry(this IPrinterClient, Action<ResilientPrinterOptions>?, ILogger<ResilientPrinterClient>?, TimeProvider?)`.

### 6. Basic Example
```csharp
using System;
using System.Threading.Tasks;
using EricksonLopez.Printing;

public static class RetryBasic
{
    public static Task PrintWithRetryAsync(IPrinterClient inner, IPrintDocument doc)
    {
        var resilient = inner.WithRetry(opt =>
        {
            opt.MaxRetries = 3;
            opt.InitialDelay = TimeSpan.FromMilliseconds(200);
        });
        return resilient.PrintAsync(doc);
    }
}
```

### 7. Advanced Example
```csharp
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using Microsoft.Extensions.Logging;

public static class RetryAdvanced
{
    public static Task PrintJitteredAsync(
        IPrinterClient inner,
        IPrintDocument doc,
        ILogger<ResilientPrinterClient> logger,
        TimeProvider clock,
        CancellationToken ct)
    {
        var options = new ResilientPrinterOptions
        {
            MaxRetries = 4,
            InitialDelay = TimeSpan.FromMilliseconds(150),
            MaxDelay = TimeSpan.FromSeconds(2),
            BackoffMultiplier = 2.0,
            RetryOnTransmissionError = false,
            UseJitter = true
        };
        var client = new ResilientPrinterClient(inner, options, logger, clock);
        return client.PrintAsync(doc, ct);
    }
}
```

### 8. Best Practices
- Keep `RetryOnTransmissionError = false` for fiscal and checkout receipts to enforce the Golden Rule of Physical Idempotency.

### 9. Performance Profile
Zero extra allocations on first-attempt success; `Task.Delay(effectiveDelay, _timeProvider, cancellationToken)` only runs on retryable errors.

### 10. Common Errors
- Setting `BackoffMultiplier = 0` or negative `MaxRetries` yields `Printer.InvalidOptions`.

### 11. When to Use
Any wireless, Wi-Fi, or shared LAN printer deployment subject to transient connection drops.

### 12. When NOT to Use
Inside SignalR cloud dispatchers where network delivery to edge daemons is handled separately by `HubPrinterDispatcher`.

---

## `EricksonLopez.Printing.PrintingServiceCollectionExtensions`

### 1. Signature
```csharp
public static IServiceCollection AddTcpPrinter(this IServiceCollection services, Action<TcpPrinterClientOptions> configure);
public static IServiceCollection AddKeyedTcpPrinter(this IServiceCollection services, object? serviceKey, Action<TcpPrinterClientOptions> configure);
public static IServiceCollection AddPooledTcpPrinter(this IServiceCollection services, Action<TcpPrinterClientOptions> configure);
public static IServiceCollection AddKeyedPooledTcpPrinter(this IServiceCollection services, object? serviceKey, Action<TcpPrinterClientOptions> configure);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `services` | `IServiceCollection` | DI service collection. | Non-null (`ArgumentNullException`). | Required |
| `serviceKey` | `object?` | Service key for keyed multi-printer registrations. | Non-null on keyed overloads (`ArgumentNullException`). | Required |
| `configure` | `Action<TcpPrinterClientOptions>` | Configuration delegate snapshotted at registration time. | Non-null (`ArgumentNullException`). | Required |

### 3. Returns
`IServiceCollection` — The configured service collection for fluent chaining.

### 4. Exceptions & Failure Contracts
- `ArgumentNullException` when `services`, `configure`, or `serviceKey` (keyed overloads) is `null`.

### 5. Remarks
Registers `IPrinterClient` with `ServiceLifetime.Singleton` and creates an isolated options snapshot per registration so keyed printers never overwrite each other.

### 6. Basic Example
```csharp
using EricksonLopez.Printing;
using Microsoft.Extensions.DependencyInjection;

public static class DiBasic
{
    public static void Configure(IServiceCollection services) =>
        services.AddPooledTcpPrinter(opt => opt.Host = "192.168.1.200");
}
```

### 7. Advanced Example
```csharp
using EricksonLopez.Printing;
using Microsoft.Extensions.DependencyInjection;

public static class DiKeyed
{
    public static void Configure(IServiceCollection services)
    {
        services.AddKeyedTcpPrinter("kitchen", opt => { opt.Host = "192.168.1.201"; opt.TimeoutMs = 4000; });
        services.AddKeyedPooledTcpPrinter("pos", opt => { opt.Host = "192.168.1.202"; opt.NoDelay = true; });
    }
}
```

### 8. Best Practices
- Use keyed registrations when a single ASP.NET Core host routes print jobs to multiple physical printers.

### 9. Performance Profile
Single options snapshot allocation at startup; zero per-request DI resolution overhead for singletons.

### 10. Common Errors
- Expecting unkeyed `GetRequiredService<IPrinterClient>()` to resolve a printer registered solely with `AddKeyed*`.

### 11. When to Use
All ASP.NET Core APIs, background workers, and console hosts using `Microsoft.Extensions.DependencyInjection`.

### 12. When NOT to Use
Standalone Native AOT micro-CLI tools without a DI container; instantiate `TcpPrinterClient` or `PooledTcpPrinterClient` directly.

---

## `EricksonLopez.Printing.EscPos.EscPosBuilder`

### 1. Signature
```csharp
public EscPosBuilder(Encoding? encoding = null, bool safeMode = true);
public EscPosBuilder Initialize();
public EscPosBuilder SelectCodePage(byte codePage);
public EscPosBuilder Raw(ReadOnlySpan<byte> rawBytes);
public EscPosBuilder Raw(byte[] rawBytes);
public EscPosBuilder Align(EscPosAlignment alignment);
public EscPosBuilder Bold(bool enable = true);
public EscPosBuilder DoubleSize(bool doubleWidth = true, bool doubleHeight = true);
public EscPosBuilder Underline(EscPosUnderline underline = EscPosUnderline.SingleDot);
public EscPosBuilder Underline(bool enable, bool doubleThickness = false);
public EscPosBuilder FontSize(int widthMultiplier = 1, int heightMultiplier = 1);
public EscPosBuilder Text(string text);
public EscPosBuilder Line(string text = "");
public EscPosBuilder TableRow(string left, string right, int totalWidth = 42, char fillChar = ' ');
public EscPosBuilder Divider(int width = 42, char character = '-');
public EscPosBuilder BarcodeCode128(string data, int height = 64, bool showHri = true);
public EscPosBuilder BarcodeCode128(string data, int height, int width, bool showHri = true, char codeSet = 'B');
public EscPosBuilder BarcodeCode39(string data, int height = 64, int width = 2, bool showHri = true);
public EscPosBuilder BarcodeEan13(string data, int height = 64, int width = 2, bool showHri = true);
public EscPosBuilder Feed(int lines = 1);
public EscPosBuilder Cut(bool partial = false);
public EscPosBuilder CutWithFeed(byte feedDots = 0, bool partial = true);
public EscPosBuilder OpenCashDrawer();
public EscPosBuilder OpenCashDrawer(byte pin, byte onTime, byte offTime);
public EscPosBuilder QrCode(string data, int moduleSize = 6, EscPosQrErrorCorrection errorCorrection = EscPosQrErrorCorrection.M);
public IPrintDocument Build(string documentName = "Receipt", string? idempotencyKey = null);
public IPrintDocument Build(string documentName, string? idempotencyKey, bool isIdempotent);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `encoding` | `Encoding?` | Text encoding matching the hardware code page when calling `SelectCodePage`. | Falls back to UTF-8 when `null`. | `null` (`Encoding.UTF8`) |
| `safeMode` | `bool` | Controls ESC/POS control-sequence sanitization (`Text`) and `Raw` access. | `true` blocks `Raw` (`NotSupportedException`) and strips control delimiters. | `true` |
| `codePage` | `byte` | ESC/POS `ESC t n` code table ID (e.g., `0` PC437, `2` PC850, `16` WPC1252, `19` PC858). | Valid hardware byte `0..255`. | Required |
| `data` / `text` | `string` | Barcode, QR, or text content. | Non-null; QR `<= 7089` bytes; EAN-13 valid 12/13 digits. | Required |
| `codeSet` | `char` | Code 128 subset selector. | Must be `'A'`, `'B'`, or `'C'` (`ArgumentException`). | `'B'` |
| `feedDots` / `partial` | `byte` / `bool` | Function B `GS V 65/66 n` feed distance (`0..255`) and cut type. | `feedDots` in `0..255`. | `0` / `true` |
| `pin` / `onTime` / `offTime` | `byte` | Drawer kick connector pin and pulse timings in `2ms` units. | `pin` must be `0` or `1` (`ArgumentOutOfRangeException`). | Required |
| `isIdempotent` | `bool` | Explicit retry safety flag on compiled `RawPrintDocument`. | Keep `false` for physical non-idempotent prints. | `false` |

### 3. Returns
Fluent methods return `EscPosBuilder`; `Build(...)` returns an immutable `IPrintDocument` (`RawPrintDocument`).

### 4. Exceptions & Failure Contracts
- `ObjectDisposedException` on any method call after `Dispose()`.
- `NotSupportedException` when `Raw(...)` is called with `safeMode == true`.
- `ArgumentNullException`, `ArgumentException`, or `ArgumentOutOfRangeException` on invalid enums, invalid EAN-13 check digits, invalid Code 128 `codeSet`, invalid drawer `pin > 1`, or oversized barcode/QR payloads.

### 5. Remarks
Uses a static `RecyclableMemoryStreamManager` and `ArrayPool<byte>.Shared` during chunked text encoding to eliminate LOH fragmentation. Always enclose in `using`.

### 6. Basic Example
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;

public static class EscPosBasic
{
    public static IPrintDocument BuildTicket()
    {
        using var builder = new EscPosBuilder();
        return builder.Initialize()
            .Align(EscPosAlignment.Center)
            .Bold()
            .Line("STORE #1")
            .Bold(false)
            .Feed(2)
            .Cut()
            .Build("Ticket");
    }
}
```

### 7. Advanced Example
```csharp
using System.Text;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;

public static class EscPosAdvanced
{
    public static IPrintDocument BuildFullReceipt()
    {
        using var builder = new EscPosBuilder(Encoding.UTF8, safeMode: true);
        return builder.Initialize()
            .SelectCodePage(16)
            .DoubleSize(true, true)
            .Text("ORDER ")
            .Line("#104")
            .DoubleSize(false, false)
            .TableRow("Item A", "$10.00", 42, '.')
            .Underline(enable: true, doubleThickness: true)
            .TableRow("TOTAL", "$10.00", 42)
            .Underline(enable: false)
            .BarcodeCode128("104001", height: 48, width: 3, showHri: true, codeSet: 'C')
            .QrCode("https://example.com/r/104", 5, EscPosQrErrorCorrection.H)
            .OpenCashDrawer(pin: 0, onTime: 0x19, offTime: 0xFA)
            .CutWithFeed(feedDots: 24, partial: true)
            .Build("Order104", "ORD-104", isIdempotent: false);
    }
}
```

### 8. Best Practices
- Dispose `EscPosBuilder` immediately after calling `Build(...)` to return pooled memory blocks promptly.

### 9. Performance Profile
Sub-microsecond compilation with `0 B` LOH allocations via `RecyclableMemoryStreamManager` and `ArrayPool<byte>`.

### 10. Common Errors
- Passing `safeMode: false` unnecessarily when printing images (`.Image()` works under `safeMode: true` in `v2.0.0`).
- Passing a 13-digit EAN-13 string with an invalid GS1 check digit.

### 11. When to Use
All Epson ESC/POS compatible thermal receipt and kitchen impact printers.

### 12. When NOT to Use
Zebra industrial label printers; use `ZplBuilder` from `EricksonLopez.Printing.Zpl`.

---

## `EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter`

### 1. Signature
```csharp
public const int MaxDimension = 8192;
public static byte[] ConvertRgbToPacked1Bit(int width, int height, ReadOnlySpan<byte> pixelData, int bytesPerPixel = 3, EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg, byte threshold = 128, int maxDimension = MaxDimension);
public static byte[] ConvertRgbaToPacked1Bit(int width, int height, ReadOnlySpan<byte> rgbaPixelData, EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg, byte threshold = 128, int maxDimension = MaxDimension);
public static (int Width, int Height, byte[] PackedRaster) ConvertBmpToPacked1Bit(ReadOnlySpan<byte> bmpBytes, EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg, byte threshold = 128, int maxDimension = MaxDimension);
public static (int Width, int Height, byte[] PackedRaster) ConvertBmpToPacked1Bit(ReadOnlySpan<byte> bmpBytes, EscPosDitherAlgorithm algorithm, byte threshold, int maxDimension, bool compositeAlphaOverWhite);
public static byte[] BuildEscPosRasterCommand(int width, int height, ReadOnlySpan<byte> packedRaster, byte scale = 0);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `width` / `height` | `int` | Positive pixel dimensions. | Must be `> 0` and `<= maxDimension` (`ArgumentOutOfRangeException`). | Required |
| `pixelData` / `rgbaPixelData` | `ReadOnlySpan<byte>` | Raw 1/3/4-bpp pixel bytes (or 4-bpp RGBA for `ConvertRgbaToPacked1Bit`). | Length must equal `width * height * bytesPerPixel`. | Required |
| `bmpBytes` | `ReadOnlySpan<byte>` | Uncompressed 24-bit BGR or 32-bit BGRA `BI_RGB` BMP bytes. | Valid uncompressed BMP header; no compressed BMPs (`NotSupportedException`). | Required |
| `algorithm` | `EscPosDitherAlgorithm` | Monochrome dithering strategy (`Threshold` or `FloydSteinberg`). | Defined enum value (`ArgumentOutOfRangeException`). | `FloydSteinberg` |
| `compositeAlphaOverWhite` | `bool` | Composites 32-bit BGRA alpha channel against white (`255`). | Applies only to 32-bit BGRA BMP payloads. | Required |
| `scale` | `byte` | ESC/POS `GS v 0` scaling mode (`0..3`). | Must be `<= 3` (`ArgumentOutOfRangeException`). | `0` |

### 3. Returns
Packed MSB-first 1-bit monochrome byte array (`1` = black dot, `0` = white), tuple `(Width, Height, PackedRaster)`, or complete `GS v 0` command buffer.

### 4. Exceptions & Failure Contracts
- `ArgumentOutOfRangeException` on invalid dimensions, `bytesPerPixel` not in `{1,3,4}`, undefined enum, or `scale > 3`.
- `ArgumentException`, `InvalidDataException`, or `NotSupportedException` on malformed or compressed BMP headers.

### 5. Remarks
Pure managed C# implementation with zero native dependencies (`SkiaSharp` / `GDI+`); `EscPosImageBuilderExtensions` (`Image`, `RasterImage`) delegate directly to these methods and work under `safeMode: true`.

### 6. Basic Example
```csharp
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;

public static class EscPosImagingBasic
{
    public static byte[] BuildLogoReceipt(byte[] bmpBytes)
    {
        using var builder = new EscPosBuilder();
        return builder.Initialize()
            .Image(bmpBytes, EscPosDitherAlgorithm.FloydSteinberg)
            .Cut()
            .Build("Logo")
            .GetBytes();
    }
}
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;

public static class EscPosImagingAdvanced
{
    public static byte[] PrePackTransparentRgba(int width, int height, ReadOnlySpan<byte> rgba)
    {
        var packed = MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(width, height, rgba, EscPosDitherAlgorithm.Threshold);
        return MonochromeBitmapConverter.BuildEscPosRasterCommand(width, height, packed, scale: 0);
    }
}
```

### 8. Best Practices
- Cache `BuildEscPosRasterCommand` bytes once for static store logos and embed with `builder.RasterImage(...)`.

### 9. Performance Profile
`ArrayPool<int>` 2-line sliding-window error buffer keeps Floyd-Steinberg memory `O(width)` rather than `O(width * height)`.

### 10. Common Errors
- Feeding PNG/JPEG bytes directly to `ConvertBmpToPacked1Bit`.

### 11. When to Use
Adding logos, signatures, and monochrome graphics to ESC/POS thermal receipts in Native AOT or Linux containers.

### 12. When NOT to Use
Zebra label printers; use `EricksonLopez.Printing.Zpl.Imaging`.

---

## `EricksonLopez.Printing.EscPos.Status.EscPosStatusParser`

### 1. Signature
```csharp
public static bool IsValidStatusByte(byte response);
public static (bool IsDrawerOpen, bool IsOffline) ParsePrinterStatusByte(byte response);
public static (bool IsCoverOpen, bool IsPaperOut, bool HasError) ParseOfflineCauseByte(byte response);
public static (bool HasCutterError, bool HasUnrecoverableError) ParseErrorStatusByte(byte response);
public static (bool IsPaperNearEnd, bool IsPaperOut) ParsePaperSensorByte(byte response);
public static EscPosPrinterStatus Parse(byte statusByte1, byte statusByte2, byte statusByte3, byte statusByte4);
public static bool TryParse(byte statusByte1, byte statusByte2, byte statusByte3, byte statusByte4, [NotNullWhen(true)] out EscPosPrinterStatus? status);
public static bool TryParse(ReadOnlySpan<byte> statusBytes, [NotNullWhen(true)] out EscPosPrinterStatus? status);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `response` / `statusByte1..4` | `byte` | Raw response bytes from `EscPosStatusCommands` (`DLE EOT 1..4`). | Valid Epson framing satisfies `(b & 0x93) == 0x12`. | Required |
| `statusBytes` | `ReadOnlySpan<byte>` | Span of sequential `DLE EOT 1..4` response bytes. | Must have `Length >= 4` for `TryParse` to succeed. | Required |
| `status` | `out EscPosPrinterStatus?` | Decoded immutable sensor snapshot when `TryParse` returns `true`. | Non-null when `true`; `null` when `false`. | `out` |

### 3. Returns
Tuple flags for single-byte parsers, `EscPosPrinterStatus` for `Parse`, or `bool` (`TryParse`) indicating valid Epson `(b & 0x93) == 0x12` framing.

### 4. Exceptions & Failure Contracts
Never throws; `TryParse` returns `false` and `status = null` when length `< 4` or framing bits fail.

### 5. Remarks
`EscPosStatusCommands` exposes zero-allocation `ReadOnlyMemory<byte>` constants (`QueryPrinterStatus`, `QueryOfflineCause`, `QueryErrorStatus`, `QueryPaperSensor`).

### 6. Basic Example
```csharp
using System;
using EricksonLopez.Printing.EscPos.Status;

public static class StatusBasic
{
    public static bool IsPrinterHealthy(ReadOnlySpan<byte> fourBytes) =>
        EscPosStatusParser.TryParse(fourBytes, out var status) && status.IsOnline && !status.IsPaperOut;
}
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.Printing.EscPos.Status;

public static class StatusAdvanced
{
    public static string Inspect(byte b1, byte b2, byte b3, byte b4)
    {
        if (!EscPosStatusParser.TryParse(b1, b2, b3, b4, out var s))
        {
            return "Invalid DLE EOT frame";
        }
        return $"Online={s.IsOnline}, Recoverable={s.HasRecoverableError}, AutoRecoverable={s.HasAutoRecoverableError}";
    }
}
```

### 8. Best Practices
- Always prefer `TryParse` over `Parse` for live hardware streams so `0x00` EOF bytes fail closed.

### 9. Performance Profile
Zero heap allocations for single-byte and framing checks; single `EscPosPrinterStatus` record allocation on successful `Parse`/`TryParse`.

### 10. Common Errors
- Reading fewer than 4 bytes from TCP/Serial before calling `TryParse`.

### 11. When to Use
Pre-commit fiscal paper-out, cover-open, and cash-drawer telemetry gates.

### 12. When NOT to Use
Zebra ZPL printers (`DLE EOT` is an Epson ESC/POS protocol).

---

## `EricksonLopez.Printing.Serial.SerialPrinterClient.PrintAsync`

### 1. Signature
```csharp
public SerialPrinterClient(SerialPrinterClientOptions options);
public SerialPrinterClient(SerialPrinterClientOptions options, ILogger<SerialPrinterClient>? logger);
public Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `options` | `SerialPrinterClientOptions` | COM port configuration (`PortName`, `BaudRate`, `Parity`, `DataBits`, `StopBits`, `Handshake`, `DtrEnable`, `RtsEnable`, `WriteTimeoutMs`, `ReadTimeoutMs`). | Non-null (`ArgumentNullException`). | Required |
| `logger` | `ILogger<SerialPrinterClient>?` | Optional telemetry logger emitting `PrintingEventIds.SerialPrintStarted`/`Success`/`Failed`. | Falls back to `NullLogger` when `null`. | `null` |
| `document` | `IPrintDocument` | Print document payload. | Non-null (`ArgumentNullException`). | Required |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Cancels semaphore wait/write and maps to `Printer.Canceled`. | `default` |

### 3. Returns
`Task<Result<bool>>` — `Result<bool>.Success(true)` on flush or empty document; otherwise `Printer.InvalidOptions`, `Printer.SerialAccessDenied`, `Printer.TransmissionError`, `Printer.Timeout`, `Printer.Canceled`, `Printer.InvalidPortName`, or `Printer.SerialInvalidState`.

### 4. Exceptions & Failure Contracts
- Guard exceptions: `ArgumentNullException` on `null` `options`/`document`; `ObjectDisposedException` after `Dispose()`.
- All `UnauthorizedAccessException`, `IOException`, `TimeoutException`, `ArgumentException`, `InvalidOperationException`, and `OperationCanceledException` instances are mapped deterministically to `Result<bool>`.

### 5. Remarks
Serializes exclusive COM port access via `SemaphoreSlim(1, 1)` and registers cleanly in DI via `AddSerialPrinter` / `AddKeyedSerialPrinter`.

### 6. Basic Example
```csharp
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.Serial;

public static class SerialBasic
{
    public static async Task PrintAsync(IPrintDocument doc)
    {
        using var client = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM3", BaudRate = 9600 });
        await client.PrintAsync(doc);
    }
}
```

### 7. Advanced Example
```csharp
using System.IO.Ports;
using EricksonLopez.Printing;
using Microsoft.Extensions.DependencyInjection;

public static class SerialDi
{
    public static void Register(IServiceCollection services)
    {
        services.AddKeyedSerialPrinter("kitchen-rs232", opt =>
        {
            opt.PortName = "/dev/ttyUSB0";
            opt.BaudRate = 115200;
            opt.Handshake = Handshake.RequestToSend;
            opt.DtrEnable = true;
            opt.RtsEnable = true;
            opt.WriteTimeoutMs = 3000;
        });
    }
}
```

### 8. Best Practices
- Register `SerialPrinterClient` as a `Singleton` so multiple handlers do not compete for exclusive COM port locks.

### 9. Performance Profile
Hardware UART-bound (`9600`–`115200` baud); zero-copy `WriteToAsync` streaming to `SerialPort.BaseStream`.

### 10. Common Errors
- Setting `WriteTimeoutMs = 0` returns `Printer.InvalidOptions`; use positive milliseconds or `Timeout.Infinite`.

### 11. When to Use
RS-232 serial or USB-CDC virtual COM receipt and kitchen printers.

### 12. When NOT to Use
Ethernet/Wi-Fi port 9100 printers; use `PooledTcpPrinterClient`.

---

## `EricksonLopez.Printing.SignalR.PrintAgentScope.Create`

### 1. Signature
```csharp
public static Result<PrintAgentScope> Create(
    string? tenantId,
    string? companyId,
    string? branchId,
    string? printerId);

public string ToGroupName();
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `tenantId` | `string?` | Owning tenant ID (normalized lowercase). | Non-empty, `<= 128` chars, no `:` or control chars (`PrinterScope.InvalidTenant`). | Required |
| `companyId` | `string?` | Owning company ID (normalized lowercase). | Non-empty, `<= 128` chars, no `:` or control chars (`PrinterScope.InvalidCompany`). | Required |
| `branchId` | `string?` | Owning branch ID (normalized lowercase). | Non-empty, `<= 128` chars, no `:` or control chars (`PrinterScope.InvalidBranch`). | Required |
| `printerId` | `string?` | Target printer ID (normalized uppercase). | Non-empty, `<= 128` chars, no `:` or control chars (`Printer.InvalidName`). | Required |

### 3. Returns
`Result<PrintAgentScope>` — Validated `sealed record` on success, or validation `Error` (`PrinterScope.InvalidTenant`, `PrinterScope.InvalidCompany`, `PrinterScope.InvalidBranch`, `Printer.InvalidName`). `ToGroupName()` returns `tenant:{TenantId}:company:{CompanyId}:branch:{BranchId}:printer:{PrinterId}`.

### 4. Exceptions & Failure Contracts
Never throws; returns `Result<PrintAgentScope>.Failure(...)` on malformed segments or delimiter injection attempts.

### 5. Remarks
Enforces 4D multi-tenant routing isolation across `PrinterHub` and `HubPrinterDispatcher`.

### 6. Basic Example
```csharp
using EricksonLopez.Printing.SignalR;

public static class ScopeBasic
{
    public static string? ResolveKey()
    {
        var result = PrintAgentScope.Create("tenant-a", "company-1", "branch-main", "FrontDesk");
        return result.IsSuccess ? result.Value.ToGroupName() : null;
    }
}
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.Printing.SignalR;

public static class ScopeAudit
{
    public static string FormatValidatedGroup(string tenant, string company, string branch, string printer) =>
        PrinterHub.GetPrinterGroupName(tenant, company, branch, printer);
}
```

### 8. Best Practices
- Construct scopes once via `PrintAgentScope.Create` or `ITenantPrintScopeValidator` before dispatching jobs.

### 9. Performance Profile
Single linear validation scan per segment (`<= 128` chars) and one `sealed record` allocation.

### 10. Common Errors
- Passing `:` inside any identifier to forge a SignalR group key is rejected with validation error.

### 11. When to Use
Validating multi-tenant cloud-to-edge SignalR routing targets.

### 12. When NOT to Use
Local LAN TCP or COM port printing where no multi-tenant SignalR hub is involved.

---

## `EricksonLopez.Printing.SignalR.ClaimsTenantPrintScopeValidator.ValidateCaller`

### 1. Signature
```csharp
public ClaimsTenantPrintScopeValidator(IOptions<PrinterHubOptions>? options = null);
public Result<PrintAgentScope> ValidateCaller(ClaimsPrincipal? user, string tenantId, string companyId, string branchId, string printerId);
public Result<PrintAgentScope> ResolveCallerScope(ClaimsPrincipal? user, string printerId, string? branchId = null);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `options` | `IOptions<PrinterHubOptions>?` | Optional hub claim-mapping, `RequiredPermissions`, and `AllowCompanyWideBranchAccess` settings. | Falls back to default `PrinterHubOptions` when `null`. | `null` |
| `user` | `ClaimsPrincipal?` | Authenticated SignalR caller principal. | Must be authenticated with matching tenant/company/branch claims. | Required |
| `tenantId` / `companyId` / `branchId` / `printerId` | `string` | Requested 4D routing dimensions. | Validated against `PrintAgentScope.Create` and caller claims. | Required |

### 3. Returns
`Result<PrintAgentScope>` — Validated scope if caller is authenticated, holds required permissions, and matches tenant/company/branch claims; otherwise `Unauthorized`, `Forbidden`, or `Validation` `Error`.

### 4. Exceptions & Failure Contracts
Never throws; fails closed with `PrinterHub.Unauthenticated`, `PrinterHub.InsufficientPermissions`, `PrinterHub.MissingTenantClaim`, `PrinterHub.MissingCompanyClaim`, `PrinterHub.MissingBranchClaim`, or `PrinterHub.Cross*Access`.

### 5. Remarks
Default implementation of `ITenantPrintScopeValidator` registered automatically by `AddPrintingSignalR`.

### 6. Basic Example
```csharp
using System.Security.Claims;
using EricksonLopez.Printing.SignalR;

public static class ValidatorBasic
{
    public static bool CanRegister(ClaimsPrincipal user, string printerId) =>
        ClaimsTenantPrintScopeValidator.Default.ResolveCallerScope(user, printerId).IsSuccess;
}
```

### 7. Advanced Example
```csharp
using System;
using System.Collections.Generic;
using System.Security.Claims;
using EricksonLopez.Printing.SignalR;
using Microsoft.Extensions.Options;

public static class ValidatorCustom
{
    public static bool ValidateCompanyWide(ClaimsPrincipal user)
    {
        var opts = Options.Create(new PrinterHubOptions
        {
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:agent" },
            AllowCompanyWideBranchAccess = true
        });
        var validator = new ClaimsTenantPrintScopeValidator(opts);
        return validator.ValidateCaller(user, "tenant-a", "company-1", "branch-west", "POS-01").IsSuccess;
    }
}
```

### 8. Best Practices
- Keep `AllowCompanyWideBranchAccess = false` unless an edge daemon legitimately bridges multiple store branches.

### 9. Performance Profile
Zero-allocation claim lookups via `ClaimsPrincipal.FindFirst`.

### 10. Common Errors
- Omitting `branch_id`/`bid` claims when `AllowCompanyWideBranchAccess == false` returns `PrinterHub.MissingBranchClaim`.

### 11. When to Use
Enforcing zero-trust multi-tenant isolation in `PrinterHub`.

### 12. When NOT to Use
Replace with a custom `ITenantPrintScopeValidator` implementation if tenant memberships are resolved dynamically from an external store.

---

## `EricksonLopez.Printing.SignalR.PrinterHub`

### 1. Signature
```csharp
[Authorize]
public sealed class PrinterHub : Hub<IPrinterHubClient>
{
    public PrinterHub();
    public PrinterHub(ITenantPrintScopeValidator? scopeValidator);
    public PrinterHub(ITenantPrintScopeValidator? scopeValidator, ILogger<PrinterHub>? logger);
    public override Task OnConnectedAsync();
    public override Task OnDisconnectedAsync(Exception? exception);
    public Task RegisterPrinter(string printerName, string? branchId = null);
    public Task RegisterPrinterScoped(string tenantId, string companyId, string branchId, string printerName);
    public Task UnregisterPrinter(string printerName, string? branchId = null);
    public Task UnregisterPrinterScoped(string tenantId, string companyId, string branchId, string printerName);
    public Task RegisterPrinterAsync(string printerName, string? branchId = null);
    public Task UnregisterPrinterAsync(string printerName, string? branchId = null);
    public static string GetPrinterGroupName(string tenantId, string companyId, string branchId, string printerName);
}
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `scopeValidator` | `ITenantPrintScopeValidator?` | Scope validator enforcing 4D multi-tenant claim isolation. | Defaults to `ClaimsTenantPrintScopeValidator.Default` when `null`. | `null` |
| `logger` | `ILogger<PrinterHub>?` | Optional security/subscription audit logger. | Falls back to `NullLogger` when `null`. | `null` |
| `tenantId` / `companyId` / `branchId` / `printerName` | `string` | Validated 4D routing segments. | Must pass `PrintAgentScope` and caller authorization (`HubException`). | Required |

### 3. Returns
`Task` for RPC lifecycle methods; `string` for `GetPrinterGroupName`.

### 4. Exceptions & Failure Contracts
- `ArgumentException` when `printerName` is whitespace on registration or invalid scope on `GetPrinterGroupName`.
- `HubException` when caller fails `ITenantPrintScopeValidator` checks; unauthenticated connections are aborted in `OnConnectedAsync()`.

### 5. Remarks
Tracks joined SignalR group names per connection in `Context.Items` and removes them cleanly during `OnDisconnectedAsync`.

### 6. Basic Example
```csharp
using EricksonLopez.Printing.SignalR;
using Microsoft.AspNetCore.Builder;

public static class HubMapBasic
{
    public static void Configure(WebApplication app) =>
        app.MapHub<PrinterHub>("/hubs/printer");
}
```

### 7. Advanced Example
```csharp
using EricksonLopez.Printing.SignalR;
using Microsoft.Extensions.DependencyInjection;

public static class HubDiAdvanced
{
    public static void Register(IServiceCollection services)
    {
        services.AddPrintingSignalR(options =>
        {
            options.MaxPayloadBytes = 512_000;
            options.RequiredPermissions = new System.Collections.Generic.HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "printing:agent" };
        });
    }
}
```

### 8. Best Practices
- Always map `PrinterHub` behind JWT Bearer authentication (`[Authorize]`).

### 9. Performance Profile
Per-connection group tracking uses a lightweight `HashSet<string>` in `Context.Items` synchronized only per registration call.

### 10. Common Errors
- Registering an unauthenticated SignalR hub route without authentication middleware triggers immediate `Context.Abort()` in `OnConnectedAsync()`.

### 11. When to Use
Hosting the cloud side of a Web-to-Edge print bridge on ASP.NET Core.

### 12. When NOT to Use
Inside Native AOT edge agent binaries (`EricksonLopez.Printing.SignalR` sets `IsAotCompatible=false` for ASP.NET Core SignalR RPC).

---

## `EricksonLopez.Printing.SignalR.HubPrinterDispatcher.DispatchAsync`

### 1. Signature
```csharp
public Task<Result<bool>> DispatchAsync(ScopedPrintJobRequest request, CancellationToken cancellationToken = default);
public Task<Result<bool>> DispatchAsync(string tenantId, string companyId, string branchId, string printerName, IPrintDocument document, string? idempotencyKey = null, CancellationToken cancellationToken = default);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `request` | `ScopedPrintJobRequest` | 4D scoped dispatch request carrying `IPrintDocument` and optional `IdempotencyKey`. | Non-null (`ArgumentNullException`). | Required |
| `tenantId` / `companyId` / `branchId` / `printerName` | `string` | Validated 4D routing identifiers. | Must pass `PrintAgentScope.Create` constraints. | Required |
| `document` | `IPrintDocument` | Print payload to serialize and dispatch. | Non-null (`ArgumentNullException`); size `<= PrinterHubOptions.MaxPayloadBytes`. | Required |
| `idempotencyKey` | `string?` | Optional deduplication key overriding `document.IdempotencyKey`. | Defaults to RFC 9562 UUIDv7 when `null`. | `null` |
| `cancellationToken` | `CancellationToken` | Cooperative cancellation token. | Checked upfront (`OperationCanceledException`). | `default` |

### 3. Returns
`Task<Result<bool>>` — `Result<bool>.Success(true)` when published to SignalR group; otherwise `Printer.InvalidOptions`, `Printer.PayloadTooLarge`, `Printer.DispatchError`, or scope validation error.

### 4. Exceptions & Failure Contracts
- Guard exceptions: `ArgumentNullException` if `request` or `document` is `null`; `OperationCanceledException` if canceled upfront.
- SignalR transport exceptions are captured and returned as `PrintingErrorCodes.DispatchError`.

### 5. Remarks
Uses `Guid.CreateVersion7` for sortable job IDs and emits `SignalRPrintingEventIds` (`2001`–`2003`).

### 6. Basic Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Result;

public static class DispatchBasic
{
    public static Task<Result<bool>> SendAsync(IHubPrinterDispatcher dispatcher, IPrintDocument doc, CancellationToken ct) =>
        dispatcher.DispatchAsync("tenant-a", "company-1", "branch-main", "POS-01", doc, cancellationToken: ct);
}
```

### 7. Advanced Example
```csharp
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Result;

public static class DispatchScoped
{
    public static Task<Result<bool>> SendScopedAsync(IHubPrinterDispatcher dispatcher, IPrintDocument doc, string orderId, CancellationToken ct)
    {
        var req = new ScopedPrintJobRequest("tenant-a", "company-1", "branch-main", "POS-01", doc, IdempotencyKey: orderId);
        return dispatcher.DispatchAsync(req, ct);
    }
}
```

### 8. Best Practices
- Always pass deterministic `IdempotencyKey` values so edge workers deduplicate SignalR reconnect replays.

### 9. Performance Profile
Zero-copy `document.GetMemory().Span` Base64 encoding and `Guid.CreateVersion7` generation.

### 10. Common Errors
- Exceeding `PrinterHubOptions.MaxPayloadBytes` (1 MiB default) returns `Printer.PayloadTooLarge`.

### 11. When to Use
Dispatching receipts or labels from cloud ASP.NET Core backends to branch edge daemons.

### 12. When NOT to Use
Direct LAN printing when the server can reach TCP port 9100 directly.

---

## `EricksonLopez.Printing.Zpl.ZplBuilder`

### 1. Signature
```csharp
public ZplBuilder(bool safeMode = false);
public ZplBuilder Raw(string rawZpl);
public ZplBuilder LabelDimensions(int width, int length);
public ZplBuilder Text(int x, int y, string text, int height = 30, int width = 30, char font = '0', ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder Text(int x, int y, string text, ZplFont font, int height = 30, int width = 30, ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder BarcodeCode128(int x, int y, string data, int height = 60, bool showText = true, ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder BarcodeCode39(int x, int y, string data, int height = 60, bool showText = true, ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder BarcodeEan13(int x, int y, string data, int height = 60, bool showText = true, ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder QrCode(int x, int y, string data, int magnification = 4, ZplOrientation orientation = ZplOrientation.Normal);
public ZplBuilder QrCode(int x, int y, string data, int magnification, ZplOrientation orientation, char errorCorrection);
public ZplBuilder Box(int x, int y, int width, int height, int borderThickness = 2);
public ZplBuilder Circle(int x, int y, int diameter, int borderThickness = 2);
public ZplBuilder Ellipse(int x, int y, int width, int height, int borderThickness = 2);
public ZplBuilder DiagonalLine(int x, int y, int width, int height, int borderThickness = 2, bool rightLeaning = false);
public IPrintDocument Build(string documentName = "ZebraLabel", string? idempotencyKey = null);
public IPrintDocument Build(string documentName, string? idempotencyKey, bool isIdempotent);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `safeMode` | `bool` | Controls ZPL injection guard for `Raw(string)` and field hex escaping. | `true` blocks `Raw(string)` (`NotSupportedException`). | `false` |
| `x` / `y` / `width` / `height` / `length` | `int` | Coordinates and positive dimensions in printer dots. | Dimensions must be `> 0` (`ArgumentOutOfRangeException`). | Required |
| `font` | `ZplFont` / `char` | Strongly-typed font enum (`Font0`, `FontA`..`FontH`) or ASCII alphanumeric font character. | `char` must be `'0'..'9'` or `'A'..'Z'`; enum must be defined. | `'0'` / `Font0` |
| `orientation` | `ZplOrientation` | Field rotation (`Normal`, `Rotated90`, `Inverted180`, `BottomUp270`). | Defined enum value (`ArgumentOutOfRangeException`). | `Normal` |
| `errorCorrection` | `char` | QR error correction level. | Must be `'H'`, `'Q'`, `'M'`, or `'L'` (`ArgumentException`). | `'M'` |
| `rightLeaning` | `bool` | Selects `/` diagonal (`true`) vs `\` diagonal (`false`). | Applies only to `DiagonalLine`. | `false` |

### 3. Returns
Fluent methods return `ZplBuilder`; `Build(...)` returns an immutable `ZplPrintDocument`.

### 4. Exceptions & Failure Contracts
- `NotSupportedException` if `Raw(string)` is called when `safeMode == true`.
- `ArgumentNullException`, `ArgumentOutOfRangeException`, or `ArgumentException` for invalid coordinates, undefined enums, invalid EAN-13 digits/check digits, or ZPL delimiters (`^`, `~`) in barcode payloads.

### 5. Remarks
Does not implement `IDisposable` (backed solely by `StringBuilder`). Automatically emits `^FH_` hex escaping via `ZplSanitizer.EscapeForFieldHex` when text/QR payloads contain `^`, `~`, or ASCII control characters.

### 6. Basic Example
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.Zpl;

public static class ZplBasic
{
    public static IPrintDocument BuildLabel() =>
        new ZplBuilder(safeMode: true)
            .LabelDimensions(800, 400)
            .Box(20, 20, 760, 360, 3)
            .Text(40, 50, "PALLET #001", ZplFont.Font0, 36, 36)
            .BarcodeCode128(40, 120, "PAL-001", 80)
            .Build("Pallet001");
}
```

### 7. Advanced Example
```csharp
using EricksonLopez.Printing;
using EricksonLopez.Printing.Zpl;

public static class ZplAdvanced
{
    public static IPrintDocument BuildIndustrialTag(string rawSku)
    {
        var cleanSku = ZplSanitizer.SanitizeBarcodeData(rawSku, maxLength: 32);
        return new ZplBuilder(safeMode: true)
            .LabelDimensions(800, 1200)
            .Text(40, 40, "ROTATED", height: 24, width: 24, font: '0', ZplOrientation.Rotated90)
            .DiagonalLine(400, 40, 100, 100, 3, rightLeaning: true)
            .BarcodeCode128(40, 200, cleanSku, 90, showText: true, ZplOrientation.Normal)
            .QrCode(500, 200, "https://example.com/sku/" + cleanSku, 5, ZplOrientation.Normal, 'H')
            .Build("IndustrialTag", cleanSku, isIdempotent: true);
    }
}
```

### 8. Best Practices
- Sanitize external barcode data with `ZplSanitizer.SanitizeBarcodeData` before calling `BarcodeCode128` or `BarcodeCode39`.

### 9. Performance Profile
Sub-microsecond label compilation and lock-free `Interlocked.CompareExchange` UTF-8 byte caching in `ZplPrintDocument`.

### 10. Common Errors
- Calling `Raw(...)` on `new ZplBuilder(safeMode: true)` throws `NotSupportedException`.

### 11. When to Use
All Zebra ZPL II industrial barcode, shipping, and warehouse printers.

### 12. When NOT to Use
Epson ESC/POS receipt printers; use `EscPosBuilder`.

---

## `EricksonLopez.Printing.Zpl.ZplSanitizer`

### 1. Signature
```csharp
public static string EscapeForFieldHex(ReadOnlySpan<char> input);
public static string StripControlInjectionSequences(ReadOnlySpan<char> input, int maxLength = 512);
public static bool ContainsHostCommandAttempt(ReadOnlySpan<char> input);
public static string SanitizeBarcodeData(ReadOnlySpan<char> input, int maxLength = 128);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `input` | `ReadOnlySpan<char>` | Untrusted text or candidate barcode payload. | Preserves UTF-16 surrogate pairs on truncation/stripping. | Required |
| `maxLength` | `int` | Positive output length limit. | Must be `> 0` (`ArgumentOutOfRangeException`). | `512` / `128` |

### 3. Returns
`string` for escaping/stripping/sanitizing methods; `bool` for `ContainsHostCommandAttempt`.

### 4. Exceptions & Failure Contracts
- `ArgumentOutOfRangeException` when `maxLength <= 0`.

### 5. Remarks
Pure static Native AOT-safe routines preserving UTF-16 surrogate pairs when truncating or stripping control directives.

### 6. Basic Example
```csharp
using EricksonLopez.Printing.Zpl;

public static class SanitizerBasic
{
    public static string CleanText(string untrusted) =>
        ZplSanitizer.StripControlInjectionSequences(untrusted, maxLength: 128);
}
```

### 7. Advanced Example
```csharp
using EricksonLopez.Printing.Zpl;

public static class SanitizerAdvanced
{
    public static (bool Suspicious, string HexEscaped, string BarcodeSafe) Inspect(string input) =>
        (ZplSanitizer.ContainsHostCommandAttempt(input),
         ZplSanitizer.EscapeForFieldHex(input),
         ZplSanitizer.SanitizeBarcodeData(input, maxLength: 64));
}
```

### 8. Best Practices
- Use `SanitizeBarcodeData` on user-supplied tracking codes before `BarcodeCode128`/`BarcodeCode39`.

### 9. Performance Profile
Zero-allocation fast-path when no escaping is needed in `EscapeForFieldHex` and `O(n)` single-pass scan in `ContainsHostCommandAttempt`.

### 10. Common Errors
- Forgetting `^FH_` in custom ZPL templates when embedding output from `EscapeForFieldHex`.

### 11. When to Use
Hardening ZPL templates and dynamic inputs against command injection.

### 12. When NOT to Use
ESC/POS receipts (`EscPosBuilder` handles ESC/POS sanitization internally under `safeMode: true`).

---

## `EricksonLopez.Printing.Zpl.Imaging.ZplGraphicFieldConverter`

### 1. Signature
```csharp
public static string BuildGraphicFieldCommand(int x, int y, int width, int height, ReadOnlySpan<byte> packedRaster);
public static string BuildGraphicFieldCommand(int x, int y, int width, int height, ReadOnlySpan<byte> packedRaster, bool useCompression);
```

### 2. Parameters
| Parameter | Type | Description | Invariants / Constraints | Default |
|---|---|---|---|---|
| `x` / `y` | `int` | Origin coordinates in dots. | Valid non-negative ZPL origin coordinates. | Required |
| `width` / `height` | `int` | Positive image dimensions in dots. | Must be `> 0` (`ArgumentOutOfRangeException`). | Required |
| `packedRaster` | `ReadOnlySpan<byte>` | 1-bit packed monochrome data produced by `EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter`. | Length must cover `((width + 7) / 8) * height` bytes (`ArgumentException`). | Required |
| `useCompression` | `bool` | Enables ZPL II ASCII RLE compression (`G..Y`, `g..z`, `,`, `!`, `:`) when `true`. | Produces valid `^GFA` ASCII payload in both modes. | `false` |

### 3. Returns
`string` — Complete `^FO{x},{y}^GFA,{total},{total},{rowBytes},{payload}^FS` command sequence.

### 4. Exceptions & Failure Contracts
- `ArgumentOutOfRangeException` if `width <= 0`, `height <= 0`, or payload exceeds ZPL hex capacity.
- `ArgumentException` if `packedRaster.Length` is smaller than required byte count.

### 5. Remarks
Pair with `ZplImageBuilderExtensions.Image` / `GraphicField` to append trusted `^GFA` fields even on `ZplBuilder(safeMode: true)`.

### 6. Basic Example
```csharp
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;

public static class ZplImagingBasic
{
    public static string BuildLogoLabel(byte[] bmpBytes)
    {
        var doc = new ZplBuilder(safeMode: true)
            .Image(40, 40, bmpBytes, ZplDitherAlgorithm.FloydSteinberg)
            .Build("LogoLabel");
        return System.Text.Encoding.UTF8.GetString(doc.GetBytes());
    }
}
```

### 7. Advanced Example
```csharp
using System;
using EricksonLopez.Printing.Zpl.Imaging;

public static class ZplImagingAdvanced
{
    public static string BuildCompressedGf(int width, int height, ReadOnlySpan<byte> rgba)
    {
        var packed = MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(width, height, rgba, ZplDitherAlgorithm.Threshold);
        return ZplGraphicFieldConverter.BuildGraphicFieldCommand(40, 40, width, height, packed, useCompression: true);
    }
}
```

### 8. Best Practices
- Enable `useCompression: true` for large logos with repeated white/black spans to reduce network bandwidth.

### 9. Performance Profile
Pure managed C# `Convert.ToHexString` + linear RLE compression; zero native dependencies.

### 10. Common Errors
- Passing ESC/POS `MonochromeBitmapConverter` output without matching `width`/`height` dimensions.

### 11. When to Use
Embedding logos, compliance icons, and monochrome graphics into Zebra ZPL II labels.

### 12. When NOT to Use
Epson ESC/POS thermal receipts; use `EricksonLopez.Printing.EscPos.Imaging`.

---

## Satellite Options, Extensions, and Full Surface Cross-Reference

All 46 public types and 209 public members across the 8 `EricksonLopez.Printing.*` packages — including configuration options (`TcpPrinterClientOptions`, `ResilientPrinterOptions`, `SerialPrinterClientOptions`, `PrinterHubOptions`), SignalR contracts (`IPrinterHubClient`, `PrintJobMessage`, `ScopedPrintJobRequest`, `SignalRPrintingEventIds`, `ITenantPrintScopeValidator`, `PrintingSignalRServiceCollectionExtensions`), and imaging helpers (`EscPosImageBuilderExtensions`, `ZplImageBuilderExtensions`, `Zpl.Imaging.MonochromeBitmapConverter`, `EscPosDitherAlgorithm`, `ZplDitherAlgorithm`) — are cataloged with exact signatures and invariants in [Public API Inventory](showcase/api-inventory.md).
