<!-- Copyright © Erickson Lopez. MIT License. -->
# Performance Optimization & Memory Guide — EricksonLopez.Printing

`EricksonLopez.Printing` is engineered for low-allocation bytecode composition, zero-copy `ReadOnlyMemory<byte>` streaming, and zero-LOH image rasterization on `.NET 10 LTS` (`net10.0`).

---

## 1. Verified BenchmarkDotNet Results

All measurements below were captured with the BenchmarkDotNet harness in [`benchmarks/EricksonLopez.Printing.Benchmarks/`](../benchmarks/EricksonLopez.Printing.Benchmarks/) and recorded in [`BenchHarness.PrintingHotPathBenchmarks-report-github.md`](../BenchmarkDotNet.Artifacts/results/BenchHarness.PrintingHotPathBenchmarks-report-github.md):

> **Environment:** BenchmarkDotNet v0.15.8 (`ShortRun`, `InProcessEmitToolchain`, `IterationCount=7`, `WarmupCount=3`), Windows 11 (`10.0.26300.10251`), AMD Ryzen 7 9800X3D 4.70GHz (8 cores, AVX-512), `.NET SDK 10.0.403`, `.NET 10.0.14`, X64 RyuJIT `x86-64-v4`.

| Benchmark ID / Operation | Mean | Error | StdDev | Gen0 | Gen1 | Gen2 | Allocated |
|---|---:|---:|---:|---:|---:|---:|---:|
| `BM-DOC-01`: `RawPrintDocument.GetMemory()` Zero-Alloc | **0.77 ns** | 0.01 ns | 0.01 ns | - | - | - | **0 B** |
| `BM-STAT-01`: `EscPosStatusParser.TryParse` 4-Byte Frame | **1.27 ns** | 0.09 ns | 0.04 ns | 0.0006 | - | - | 32 B |
| `BM-ZPL-02B`: `ZplPrintDocument.WriteToAsync` AFTER (Cached `ReadOnlyMemory`) | **9.46 ns** | 0.09 ns | 0.04 ns | - | - | - | **0 B** |
| `BM-ZPL-02A`: `ZplPrintDocument.WriteToAsync` BEFORE (`StreamWriter` 4KB) | 370.93 ns | 16.97 ns | 7.53 ns | 0.4144 | 0.0296 | - | 20,784 B |
| `BM-ZPL-01`: `ZplBuilder` Industrial Label + Sanitizer | **371.70 ns** | 8.01 ns | 3.56 ns | 0.0458 | - | - | 2,312 B |
| `BM-ESC-01`: `EscPosBuilder` Standard POS Receipt | **875.31 ns** | 19.32 ns | 8.58 ns | 0.0334 | - | - | 1,712 B |
| `BM-SIG-01`: `HubPrinterDispatcher.DispatchAsync` (Span Base64 + UUIDv7) | **3,874.25 ns** | 1,110.40 ns | 493.02 ns | 0.0343 | 0.0305 | - | 1,784 B |
| `BM-IMG-02A`: ZPL `^GFA` Uncompressed 256x256 | **2,383.48 ns** | 93.51 ns | 41.52 ns | 1.9608 | 0.4883 | - | 98,616 B |
| `BM-IMG-02B`: ZPL `^GFA` ZPL-II RLE Compressed 256x256 | **10,066.36 ns** | 251.14 ns | 111.51 ns | 1.7548 | 0.3357 | - | 88,608 B |
| `BM-ESC-02`: `EscPosBuilder` 250KB Chunked UTF-8 (Zero LOH) | **30,445.89 ns** | 1,708.77 ns | 758.70 ns | 49.3164 | 49.3164 | 49.3164 | 250,890 B |
| `BM-IMG-01A`: 256x256 BMP Threshold Dither | **86,587.58 ns** | 679.32 ns | 242.25 ns | 0.1221 | - | - | 8,216 B |
| `BM-IMG-01B`: 256x256 BMP Floyd-Steinberg Pooled Dither | **439,811.10 ns** | 10,907.75 ns | 4,843.11 ns | - | - | - | 8,218 B |

---

## 2. Zero-Allocation Architectural Pillars

### 2.1. Buffer Recycling via `RecyclableMemoryStream`
`EscPosBuilder` avoids standard `MemoryStream` growth reallocations and Large Object Heap (LOH) fragmentation by renting pooled blocks from `Microsoft.IO.RecyclableMemoryStreamManager`:
- Pooled blocks (`MaximumSmallPoolFreeBytes = 16 MiB`, `MaximumLargePoolFreeBytes = 32 MiB`) eliminate contiguous byte array reallocations during receipt composition.
- Disposing `EscPosBuilder` (`using var builder = new EscPosBuilder();`) returns rented blocks immediately while preserving the immutable `IPrintDocument` returned by `Build()`.

### 2.2. Direct Asynchronous Streaming via `WriteToAsync`
The `IPrintDocument` contract exposes:

```csharp
ValueTask WriteToAsync(Stream stream, CancellationToken cancellationToken = default);
```

`ZplPrintDocument` caches its UTF-8 encoded payload (`Interlocked` cached `ReadOnlyMemory<byte>`), reducing `WriteToAsync` from **370.93 ns / 20,784 B** (`StreamWriter` 4 KB buffer allocation) to **9.46 ns / 0 B** on repeated dispatches.

### 2.3. Zero-Copy Semantics via `GetMemory()`
When consuming pre-compiled payloads, `IPrintDocument.GetMemory()` returns a `ReadOnlyMemory<byte>` slice with **0 B** allocation (**0.77 ns** on `RawPrintDocument.GetMemory()`):

```csharp
ReadOnlyMemory<byte> memory = document.GetMemory();
```

---

## 3. Dithering Algorithm Performance Comparison

When converting monochrome bitmaps via `EscPos.Imaging` or `Zpl.Imaging`:

- **`Threshold` (Fixed Thresholding)**: **86.59 µs** (`8,216 B`) on 256x256 BMP (`~5.1x` faster than Floyd-Steinberg). Optimal for high-contrast vector logos, QR/barcodes, and monochrome text graphics.
- **`FloydSteinberg` (Error Diffusion)**: **439.81 µs** (`8,218 B`) on 256x256 BMP. Uses `ArrayPool<int>` 2-line sliding-window error buffers (`~8 KB` constant allocation regardless of height) for smooth grayscale halftones without allocating a full 2D error matrix.

---

## 4. Native AOT & Trimming Profile

Seven of eight packages (`EricksonLopez.Printing`, `.EscPos`, `.EscPos.Imaging`, `.EscPos.Status`, `.Serial`, `.Zpl`, `.Zpl.Imaging`) compile with `<IsAotCompatible>true</IsAotCompatible>` and `<EnableTrimAnalyzer>true</EnableTrimAnalyzer>`:

```xml
<PropertyGroup>
  <PublishAot>true</PublishAot>
  <PublishTrimmed>true</PublishTrimmed>
  <InvariantGlobalization>true</InvariantGlobalization>
</PropertyGroup>
```

> **Note (`EX-AOT-PARTIAL`):** `EricksonLopez.Printing.SignalR` targets central ASP.NET Core server hosts and sets `<IsAotCompatible>false</IsAotCompatible>` and `<EnableTrimAnalyzer>false</EnableTrimAnalyzer>` because SignalR `Hub<T>` RPC parameter binding uses runtime reflection. Keep edge Native AOT daemons referencing only `EricksonLopez.Printing` (plus `EscPos`/`Zpl`/`Serial`) alongside standard `Microsoft.AspNetCore.SignalR.Client`.
