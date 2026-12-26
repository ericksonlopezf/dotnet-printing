<!-- Copyright © Erickson Lopez. MIT License. -->
# Migration Guide: v1.0.0 to v2.0.0 — EricksonLopez.Printing

This guide documents all binary, source, behavioral, and dependency breaking changes introduced between the **v1.0.0** NuGet baseline and **v2.0.0** across the lockstep `EricksonLopez.Printing` package suite.

> **Release Status:** `v1.0.0` is the current published release on NuGet.org. This guide covers the upcoming `v2.0.0` release candidate.

---

## Summary of Breaking Dimensions

| Dimension | Affected Packages | Summary |
|---|---|---|
| **1. Binary / Source (`ApiCompat`)** | `EricksonLopez.Printing.SignalR` | Single-tenant SignalR hub/dispatcher signatures replaced with 4D multi-tenant `PrintAgentScope` and `ScopedPrintJobRequest` contracts (`CP0002`, `CP0006`). |
| **3. Behavioral & Security Hardening** | `Printing`, `Serial`, `EscPos`, `EscPos.Imaging`, `EscPos.Status`, `Zpl`, `Zpl.Imaging`, `SignalR` | Standardized `PrintingErrorCodes` in `SerialPrinterClient`, upfront `TimeoutMs < 0` validation (`Printer.InvalidOptions`), `GS ! n` `DoubleSize` bitmask fix (`0x10`), safe-mode image routing (`AppendRawRaster`), deterministic post-disposal `ObjectDisposedException`, `[NotNullWhen(true)]` on `EscPosStatusParser.TryParse`, and zero-allocation `LoggerMessage.Define` telemetry. |
| **4. Dependency Upgrade** | All 8 packages | `EricksonLopez.Result` upgraded from `3.0.0` (v1.0.0 baseline) to **`4.0.0`**. |

---

## 1. SignalR Multi-Tenant Isolation (`EricksonLopez.Printing.SignalR`)

To eliminate cross-tenant print job spoofing and unauthenticated group joining, v2.0.0 enforces a fail-closed 4D routing scope (`TenantId`, `CompanyId`, `BranchId`, `PrinterId`) validated against caller `ClaimsPrincipal` claims.

### 1.1 `IHubPrinterDispatcher`

Single-string dispatch (`DispatchAsync(string, IPrintDocument, CancellationToken)`) was removed.

```csharp
// v1.0.0 (Removed)
await dispatcher.DispatchAsync("receipt-01", document, ct);

// v2.0.0 (Option A: ScopedPrintJobRequest)
var request = new ScopedPrintJobRequest("tenant-a", "company-1", "branch-01", "receipt-01", document, IdempotencyKey: null);
var result = await dispatcher.DispatchAsync(request, ct);

// v2.0.0 (Option B: Positional 4D overload)
var directResult = await dispatcher.DispatchAsync("tenant-a", "company-1", "branch-01", "receipt-01", document, idempotencyKey: null, ct);
```

### 1.2 `PrinterHub` Edge Agent Registration

Edge agents register by printer name (`RegisterPrinter` / `UnregisterPrinter`, resolved from caller claims) or with explicit 4D scope (`RegisterPrinterScoped` / `UnregisterPrinterScoped`). `PrinterHub` delegates authorization to `ITenantPrintScopeValidator` (default: `ClaimsTenantPrintScopeValidator`).

```csharp
// v1.0.0 (Removed)
await connection.InvokeAsync("RegisterPrinter", "receipt-01");
await connection.InvokeAsync("UnregisterPrinter", "receipt-01");

// v2.0.0 (Explicit 4D scoped registration or claim-resolved printer + optional branchId)
await connection.InvokeAsync("RegisterPrinter", "receipt-01", (string?)null);
await connection.InvokeAsync("RegisterPrinterScoped", "tenant-a", "company-1", "branch-01", "receipt-01");
await connection.InvokeAsync("UnregisterPrinterScoped", "tenant-a", "company-1", "branch-01", "receipt-01");
```

> **Note:** `PrintAgentScope` is a validated `sealed record` (`EricksonLopez.Printing.SignalR`) created via `PrintAgentScope.Create(...)`.

### 1.3 `PrintJobMessage` Transport Record

`PrintJobMessage` expanded from 5 positional parameters to 9 parameters to embed full multi-tenant correlation metadata:

```csharp
// v1.0.0 (Removed)
public sealed record PrintJobMessage(
    string DocumentName,
    string DocumentType,
    string PayloadBase64,
    DateTimeOffset DispatchedAtUtc,
    string? IdempotencyKey);

// v2.0.0
public sealed record PrintJobMessage(
    string JobId,
    string TenantId,
    string CompanyId,
    string BranchId,
    string PrinterName,
    string DocumentName,
    string PayloadBase64,
    DateTimeOffset CreatedAt,
    string IdempotencyKey);
```

### 1.4 Dependency Injection Registration (`AddPrintingSignalR`)

The parameterless `AddPrintingSignalR()` overload was replaced with a single optional-action signature:

```csharp
// v1.0.0 -> v2.0.0 source-compatible call sites, binary signature changed:
builder.Services.AddPrintingSignalR(options =>
{
    options.MaxPayloadBytes = 512 * 1024;
    options.RequiredPermissions = ["printing:agent"];
    options.AllowCompanyWideBranchAccess = false;
});
```

---

## 2. Core Transport & Protocol Behavioral Changes

### 2.1 `SerialPrinterClient.PrintAsync` Error Taxonomy

Previously, `SerialPrinterClient.PrintAsync` caught all exceptions indiscriminately and returned `"Printer.SerialIoError"`. That caused `ResilientPrinterClient` to treat mid-stream failures as generic errors and retry non-idempotent print jobs, risking duplicate physical prints (`ADR-0020`).

| Exception | v1.0.0 Error Code | v2.0.0 Error Code (`PrintingErrorCodes`) | Retryable by `ResilientPrinterClient` |
|---|---|---|---|
| `IOException` | `"Printer.SerialIoError"` | `PrintingErrorCodes.TransmissionError` (`"Printer.TransmissionError"`) | No (preserves physical idempotency) |
| `TimeoutException` | `"Printer.SerialIoError"` | `PrintingErrorCodes.Timeout` (`"Printer.Timeout"`) | Yes |
| `UnauthorizedAccessException` / `InvalidOperationException` | `"Printer.SerialIoError"` | `PrintingErrorCodes.Unavailable` (`"Printer.Unavailable"`) | Yes (transient port lock) / No (depending on policy) |
| `OperationCanceledException` | `"Printer.SerialIoError"` | `PrintingErrorCodes.Canceled` (`"Printer.Canceled"`) | No |

### 2.2 Upfront `TimeoutMs < 0` Validation (`TcpPrinterClient` / `PooledTcpPrinterClient`)

Passing `TimeoutMs < 0` in `TcpPrinterClientOptions` previously threw an unhandled `ArgumentOutOfRangeException` inside `CancellationTokenSource.CancelAfter(int)`. Both clients now validate `TimeoutMs < 0` upfront and return `Result<bool>.Failure(Error.Validation(PrintingErrorCodes.InvalidOptions, ...))`.

### 2.3 Race-Safe Disposal & Post-Disposal Behavior (`PooledTcpPrinterClient` / `SerialPrinterClient`)

`Dispose()` and `DisposeAsync()` now coordinate safely against in-flight print operations without throwing `ObjectDisposedException` from torn-down internal `SemaphoreSlim` handles during concurrent disposal races. Calling `PrintAsync` after the client has been disposed deterministically throws `ObjectDisposedException` (standard .NET disposed-resource contract).

### 2.4 `EscPosBuilder.DoubleSize` Bitmask Fix (`0x20` -> `0x10`)

`EscPosBuilder.DoubleSize(bool doubleWidth = true, bool doubleHeight = true)` previously set bit 5 (`0x20`, $3\times$ width) instead of bit 4 (`0x10`, $2\times$ width) in `GS ! n`:

- `DoubleSize(true, true)` now emits `[0x1D, 0x21, 0x11]` (was `[0x1D, 0x21, 0x21]`).
- `DoubleSize(true, false)` now emits `[0x1D, 0x21, 0x10]` (was `[0x1D, 0x21, 0x20]`).

Update any byte-snapshot unit tests that previously asserted `0x20` or `0x21`.

### 2.5 `EscPosImageBuilderExtensions` Under Default `safeMode = true`

`EscPosImageBuilderExtensions.Image(...)` and `RasterImage(...)` previously called `EscPosBuilder.Raw(...)`, causing `NotSupportedException` unless callers constructed `new EscPosBuilder(safeMode: false)`. Raster commands now flow through `internal EscPosBuilder.AppendRawRaster(...)`, allowing `.Image(...)` and `.RasterImage(...)` to work under default `safeMode = true` while direct user `.Raw(...)` calls remain blocked.

### 2.6 `EscPosStatusParser.TryParse` Nullability Annotation

Both `EscPosStatusParser.TryParse` overloads now annotate `out EscPosPrinterStatus? status` with `[NotNullWhen(true)]`, eliminating redundant null-forgiving operators when `TryParse` returns `true`.

### 2.7 `LoggerMessage.Define` Zero-Allocation Telemetry

All `ILogger` calls across `TcpPrinterClient`, `PooledTcpPrinterClient`, `ResilientPrinterClient`, `SerialPrinterClient`, `HubPrinterDispatcher`, and `PrinterHub` now use cached `LoggerMessage.Define` delegates guarded by `ILogger.IsEnabled(LogLevel)`. If your test suite uses `NSubstitute` or `Moq` to assert log invocations on a mocked `ILogger<T>`, configure `logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true)`.

### 2.8 Strict `ZplBuilder` Input & EAN-13 Check-Digit Validation (`BC-009`)

`ZplBuilder` now rejects non-alphanumeric ZPL font characters, invalid QR error-correction levels outside `{'H', 'Q', 'M', 'L'}`, ASCII control characters in barcode payloads, and 13-digit EAN-13 payloads with invalid check digits (`ArgumentException` / `ArgumentOutOfRangeException`). Pass 12-digit EAN-13 payloads to let `ZplBuilder` compute the check digit automatically or supply valid 13-digit checksums.

---

## 3. Dependency & Toolchain Requirements

- **`EricksonLopez.Result` `4.0.0`**: Upgrade consumer references of `EricksonLopez.Result` to `>= 4.0.0`.
- **Target Framework**: `v2.0.0` adopts a pure `.NET 10 LTS` (`net10.0`) runtime floor across all 8 packages (`net8.0` and `net9.0` multi-targeting have been retired).
- **Native AOT**: 7 of 8 packages are 100% Native AOT compatible (`<IsAotCompatible>true</IsAotCompatible>`). `EricksonLopez.Printing.SignalR` targets standard ASP.NET Core SignalR server hosting (`<IsAotCompatible>false</IsAotCompatible>`) due to ASP.NET Core SignalR Hub RPC metadata reflection (`EX-AOT-PARTIAL`).
