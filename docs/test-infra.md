# EricksonLopez.Printing — Test Infrastructure & E2E Testing Track Specification

> **Document:** `test-infra.md`  
> **Author:** `test_writer_e2e` (E2E Testing Track Lead & Test Writer)  
> **Target:** `EricksonLopez.Printing` Printing Ecosystem  
> **Standard:** Dual-Track Testing Philosophy & 4-Tier Requirement-Driven Methodology  
> **Date:** 2026-11-01  

---

## 1. Executive Overview & Testing Philosophy

The test infrastructure for `EricksonLopez.Printing` is engineered to provide mathematically verifiable, deterministic, and adversarial guarantees across all industrial and retail printing domains (Epson ESC/POS receipt generation, Zebra ZPL II label compilation, autonomous monochrome imaging, sensor telemetry, and hardware network/serial transports).

### 1.1 Dual-Track Testing Philosophy

To prevent facade testing and implementation-coupled bias, testing is divided into two decoupled, complementary tracks:

```
┌────────────────────────────────────────────────────────────────────────┐
│                      DUAL-TRACK TESTING PHILOSOPHY                     │
├───────────────────────────────────┬────────────────────────────────────┤
│ Track A: Structural Unit Track    │ Track B: Requirement-Driven E2E    │
│ (White-Box / Implementation)      │ (Opaque-Box / Specification)       │
├───────────────────────────────────┼────────────────────────────────────┤
│ • Validates internal algorithms    │ • Zero dependency on internal state│
│ • Unit tests co-located with src  │ • Validates against hardware specs │
│ • Mocks network sockets & streams │ • Bytecode & protocol oracle check │
│ • Asserts internal method flow    │ • 4-Tier test methodology          │
│ • Focus: Code coverage & mutations│ • Focus: Industrial correctness,   │
│                                   │   resilience, concurrency & chaos  │
└───────────────────────────────────┴────────────────────────────────────┘
```

1. **Track A (Structural / White-Box):** Validates class internals, unit contracts, private state transitions, and branch coverage. Implemented across 8 modular unit test projects co-located with `src/`.
2. **Track B (Requirement-Driven Opaque-Box E2E):** Validates the system strictly against authoritative printing hardware standards (Epson ESC/POS manual, Zebra ZPL II Programming Guide, ITU-R BT.601 colorimetry, EAN-13 GS1 specification). The system is treated as an opaque command compiler and network driver where observable byte streams, physical state changes, and error codes are measured against mathematical oracles.

---

## 2. 4-Tier Requirement-Driven Methodology

Every feature in the `PROJECT.md` Feature Inventory is verified across four rigorous tiers:

```
                      ┌───────────────────────────────┐
                      │            TIER 4             │
                      │ Real-World POS & Industrial   │
                      │      Complex Scenarios        │
                      └───────────────┬───────────────┘
                                      │
                      ┌───────────────▼───────────────┐
                      │            TIER 3             │
                      │    Pairwise & Combinatorial   │
                      │     Feature Interactions      │
                      └───────────────┬───────────────┘
                                      │
                      ┌───────────────▼───────────────┐
                      │            TIER 2             │
                      │  Adversarial Boundary, Noise  │
                      │     & Extreme Corner Cases    │
                      └───────────────┬───────────────┘
                                      │
                      ┌───────────────▼───────────────┐
                      │            TIER 1             │
                      │    Happy Path & Core Contract │
                      │   Feature Coverage (>=5 / feat)│
                      └───────────────────────────────┘
```

### Tier 1: Core Feature Coverage (Minimum 5 Tests per Feature)
- Verifies nominal behavior, interface compliance, and happy path execution for each capability.
- Validates that standard inputs yield byte sequences and domain responses matching specifications.
- Every feature must have at least 5 distinct, non-trivial test methods exercising its primary public API.

### Tier 2: Boundary, Extreme & Adversarial Corner Cases (Minimum 5 Tests per Feature)
- Stress-tests limits: zero-length strings, 1-byte buffers, maximum dimension thresholds (8192px), overflow/underflow bounds.
- Adversarial inputs: control character injection (`ESC`, `GS`, `^`, `~`, null bytes `\0`), UTF-8 multibyte sequences (emoji, non-BMP surrogate pairs, CJK ideographs), invalid barcode checksums.
- Timing and cancellation: immediate cancellation, cancellation during exponential backoff delay, linked timeout expiration, disposed handles.

### Tier 3: Pairwise & Combinatorial Testing
- Verifies interactions between independent feature dimensions using combinatorial matrixing:
  - *ESC/POS:* Alignment (Left/Center/Right) $\times$ Font Styling (Normal/Bold/Underline/DoubleSize) $\times$ Barcodes/QR $\times$ Cuts (None/Partial/Full).
  - *ZPL II:* Orientations ($N, R, I, B$) $\times$ Typography (Font 0 vs A-H) $\times$ Graphic Primitives (Box/Circle/Ellipse/Diagonal) $\times$ `^FH_` Hex Field Escaping.
  - *Transport:* Pooled connection reuse $\times$ Concurrent requests $\times$ Network drops $\times$ Idempotency flags.

### Tier 4: Real-World POS & Industrial Application Scenarios
- End-to-end composite workflows mirroring real-world commercial production:
  - **Scenario 4.1: Supermarket Multi-Item Grocery Receipt:** Header logo, fiscal text, 2-column item table, subtotal, VAT calculation, dynamic QR code for instant payment, cash drawer pulse, paper feed, and partial guillotine cut.
  - **Scenario 4.2: Logistics Pallet Shipping Label (4" $\times$ 6" 203 DPI):** Box framing, company monochrome bitmap header, GS1-128 shipping barcode, destination QR code with delimiter hex-escaping, routing text with orientations, and border separators.
  - **Scenario 4.3: High-Concurrency POS Terminal Spooling:** 50 concurrent transactions sending receipts simultaneously to a pooled TCP client, verifying zero byte packet interleaving via `SemaphoreSlim`.
  - **Scenario 4.4: Physical Idempotency Network Drop Recovery:** Transmission failure mid-stream simulating printer power-loss; verifying that non-idempotent documents abort retries to prevent duplicate printed tickets, while idempotent documents execute exponential backoff.

---

## 3. Authoritative Oracles & Output Derivation

For every test case, expected outputs are derived from authoritative, publicly verifiable industry standards:

| Domain | Authoritative Reference / Oracle | Expected Byte Sequence / Formula |
|---|---|---|
| **ESC/POS Initialization** | Epson ESC/POS Command Reference Manual | `ESC @` $\rightarrow$ `0x1B, 0x40` |
| **ESC/POS Alignment** | Epson ESC/POS Specification (`ESC a n`) | Left: `0x1B, 0x61, 0x00`, Center: `0x1B, 0x61, 0x01`, Right: `0x1B, 0x61, 0x02` |
| **ESC/POS Emphasis / Bold**| Epson ESC/POS Specification (`ESC E n`) | Bold On: `0x1B, 0x45, 0x01`, Bold Off: `0x1B, 0x45, 0x00` |
| **ESC/POS Underline** | Epson ESC/POS Specification (`ESC - n`) | None: `0x1B, 0x2D, 0x00`, 1-dot: `0x1B, 0x2D, 0x01`, 2-dot: `0x1B, 0x2D, 0x02` |
| **ESC/POS Character Size** | Epson ESC/POS Specification (`GS ! n`) | $(w - 1) \times 16 + (h - 1)$ where $w, h \in [1, 8]$ |
| **ESC/POS Code 128** | Epson ESC/POS Specification (`GS k 73 len data`) | `0x1D, 0x6B, 0x49, [len], [data...]` |
| **ESC/POS QR Code Model 2**| Epson ESC/POS 2D Barcode (`GS ( k`) | Function 165 (Model 2), Function 167 (Module Size), Function 169 (EC level L/M/Q/H), Function 180 (Store), Function 181 (Print) |
| **ESC/POS Paper Cut** | Epson ESC/POS Specification (`GS V m`) | Full: `0x1D, 0x56, 0x00`, Partial: `0x1D, 0x56, 0x01` |
| **ESC/POS Cash Drawer** | Epson ESC/POS Drawer Kick Pulse (`ESC p m t1 t2`) | Drawer 0, 50ms on, 500ms off: `0x1B, 0x70, 0x00, 0x19, 0xFA` |
| **ESC/POS Monochrome Raster**| Epson ESC/POS Raster Graphics (`GS v 0`) | `0x1D, 0x76, 0x30, m, xL, xH, yL, yH, [packedBytes...]` |
| **ESC/POS Status Bits** | Epson Real-time Status Requests (`DLE EOT 1..4`) | Bitmask decoders: `0x10, 0x04, 0x01` (Printer), `0x02` (Offline), `0x03` (Error), `0x04` (Paper) |
| **ZPL II Label Frame** | Zebra ZPL II Programming Guide | Start: `^XA`, End: `^XZ` |
| **ZPL II Coordinate Text** | Zebra ZPL II Font & Field (`^FOx,y^A...^FD...^FS`) | Scalable font 0, Bitmap fonts A-H, Orientations N/R/I/B |
| **ZPL II Delimiter Escaping** | Zebra ZPL II Field Hexadecimal (`^FH_`) | `^` $\rightarrow$ `_5E`, `~` $\rightarrow$ `_7E`, `_` $\rightarrow$ `_5F` |
| **ZPL II Code 128** | Zebra ZPL II Barcode (`^BC`) | `^FOx,y^BCo,h,f,g,e,m^FDdata^FS` |
| **ZPL II QR Code** | Zebra ZPL II 2D Barcode (`^BQ`) | `^FOx,y^BQa,2,m,e^FDdata^FS` |
| **ZPL II Box & Graphics** | Zebra ZPL II Graphic Boxes (`^GB`, `^GC`, `^GE`, `^GD`)| `^GBw,h,t,c,r`, `^GCd,t,c`, `^GEw,h,t,c`, `^GDw,h,t,c,d` |
| **ZPL II Graphic Field** | Zebra ZPL II Graphic Field (`^GFA`) | `^GFA,totalBytes,totalBytes,rowBytes,HEX^FS` |
| **Grayscale Luminance** | ITU-R BT.601 Standard Definition Luminance | $Y = \frac{299R + 587G + 114B}{1000}$ |
| **Floyd-Steinberg Dithering**| Floyd & Steinberg (1976) Error Diffusion | Error distribution: $\frac{7}{16}$ Right, $\frac{3}{16}$ Bottom-Left, $\frac{5}{16}$ Bottom, $\frac{1}{16}$ Bottom-Right |
| **EAN-13 Check Digit** | GS1 General Specifications Section 7.9.1 | Checksum $c = (10 - (\sum_{i=1}^{12} d_i \cdot (i \text{ is even } ? 3 : 1) \pmod{10})) \pmod{10}$ |

---

## 4. Test Infrastructure Architecture & File Layout

```
tests/
├── EricksonLopez.Printing.Tests/               # Core transports, contracts & resilience unit tests
├── EricksonLopez.Printing.EscPos.Tests/        # ESC/POS syntax & opcode unit tests
├── EricksonLopez.Printing.EscPos.Imaging.Tests/# ESC/POS dithering & raster unit tests
├── EricksonLopez.Printing.EscPos.Status.Tests/ # ESC/POS telemetry & bitmask unit tests
├── EricksonLopez.Printing.Serial.Tests/        # RS-232 serial driver unit tests
├── EricksonLopez.Printing.SignalR.Tests/       # SignalR cloud-to-edge dispatch tests
├── EricksonLopez.Printing.Zpl.Tests/           # Zebra ZPL II syntax unit tests
├── EricksonLopez.Printing.Zpl.Imaging.Tests/   # Zebra Graphic Field hex unit tests
└── EricksonLopez.Printing.E2ETests/            # Dedicated Requirement-Driven 4-Tier E2E Suite
    ├── EricksonLopez.Printing.E2ETests.csproj  # References all 8 src packages
    ├── Tier1FeatureCoverageTests.cs            # >=5 tests per feature (happy paths)
    ├── Tier2BoundaryAndCornerTests.cs          # >=5 tests per feature (adversarial limits)
    ├── Tier3PairwiseCombinatorialTests.cs      # Orthogonal dimension matrix tests
    └── Tier4RealWorldScenarioTests.cs          # Complex POS receipts, shipping labels & chaos
```

---

## 5. Verification Command & CI Integration

### 5.1 Test Execution Commands
The test suite can be verified independently via command line:

```powershell
# Run the entire solution test suite (all projects in tests/)
dotnet test -m:1 --logger "console;verbosity=normal"

# Run specifically the dedicated Requirement-Driven E2E Suite
dotnet test tests/EricksonLopez.Printing.E2ETests/EricksonLopez.Printing.E2ETests.csproj

# Run with automated execution script
powershell -ExecutionPolicy Bypass -File "scripts/run-all-tests.ps1"
```

### 5.2 Pass/Fail Criteria
- **Zero test failures:** All tests in Tiers 1–4 must execute with clean pass results.
- **Zero fake/facade assertions:** Assertions must evaluate observable bytes and return codes, validating against hardware oracles.
- **Zero unhandled exceptions:** Hardware drops and timeouts must map strictly to `Result.Failure(PrintingErrorCodes)`.
