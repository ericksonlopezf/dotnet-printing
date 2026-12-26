<!-- Copyright © Erickson Lopez. MIT License. -->
# Security Policy — EricksonLopez.Printing

Security and deterministic reliability are fundamental priorities for industrial hardware, IoT edge gateways, and cloud-to-edge printing systems.

---

## Supported Versions

The `EricksonLopez.Printing` ecosystem follows the [.NET Support Lifecycle](https://dotnet.microsoft.com/platform/support/policy/dotnet-core) on `.NET 10 LTS` (`net10.0`).

| Version | Supported | Runtime Frameworks | Status |
|---|---|---|---|
| **2.x** | :white_check_mark: | .NET 10 LTS (`net10.0`) | Active Support (Current Release Line) |
| **1.0.x** | :x: | .NET 10, .NET 9, .NET 8 | Superseded by 2.x Multi-Tenant Hardening |
| **< 1.0** | :x: | N/A | Unsupported (Pre-release) |

---

## Reporting a Vulnerability

If you discover a security vulnerability or potential exploit in any `EricksonLopez.Printing` package:

1. **Do NOT open a public GitHub issue.**
2. Send a confidential report directly to the maintainer:
   - **Contact:** Erickson Lopez
   - **Email:** [ericksonlopezf@gmail.com](mailto:ericksonlopezf@gmail.com)
   - **Subject Line:** `[SECURITY DISCLOSURE] EricksonLopez.Printing - <Component / Description>`
3. Please include:
   - Affected package name(s) and version(s).
   - Target framework and operating system environment.
   - Proof of Concept (PoC) or step-by-step reproduction instructions.
   - Assessment of potential impact, exploitability, and attack vectors.

### Response Timelines
- **Initial Acknowledgment:** Within 48 hours of receipt.
- **Triage & Assessment:** Within 5 business days with patch timeline.
- **Coordinated Disclosure:** Security advisories and patched NuGet packages will be published simultaneously via GitHub Security Advisories and NuGet.org once resolved.

---

## Supply Chain Security

The build and packaging pipelines implement defense-in-depth supply chain integrity measures:

- **Dual-Mode Strong Name Signing (`EricksonLopez.snk`):** Local and OSS builds use `<PublicSign>true</PublicSign>` against the checked-in public key; official CI release builds inject the private `SNK_KEY` secret (`PublicSign=false`), sign all assemblies, and shred the temporary key from the runner disk immediately after `dotnet pack`.
- **NuGet Trusted Publishing (OIDC):** Release publishing authenticates with NuGet.org via short-lived OpenID Connect tokens (`NuGet/login`) rather than static NuGet API keys.
- **Sigstore Build Provenance Attestation:** Official `.nupkg` and `.snupkg` artifacts receive cryptographic SLSA build provenance attestations (`actions/attest-build-provenance`), verifiable by consumers via `gh attestation verify <package>.nupkg --owner ericksonlopezf`.
- **Central Package Management (CPM):** All NuGet dependency versions are centrally locked in `Directory.Packages.props`.
- **SourceLink Reproducibility:** Portable symbols (`.snupkg`) and SourceLink metadata (`Microsoft.SourceLink.GitHub`) are embedded during packaging to allow verifiable source stepping.
- **Zero Vulnerability Suppression Policy:** MSBuild `NuGetAudit` (`NuGetAuditMode=all`, `NuGetAuditLevel=low`) runs on every restore and NuGet vulnerability warnings (`NU1901`–`NU1904`) are never suppressed in `Directory.Build.props`, breaking the build under `TreatWarningsAsErrors=true`.

---

## Known Security Boundaries & Production Hardening

Understanding the operational boundaries of printer hardware protocols is critical for secure deployment:

| Layer | Protocol | Security Boundary & Mandatory Hardening |
|---|---|---|
| **Raw Socket Transport** | TCP Port 9100 | The raw socket protocol (JetDirect / AppSocket) transmits unencrypted, unauthenticated bytecode. **Never expose port 9100 to the public Internet.** Isolate physical printers within dedicated private VLANs and enforce CIDR allowlists whenever printer hosts are administrator-configurable to prevent SSRF (`CWE-918`). |
| **Serial COM Transport** | RS-232 / Virtual COM | Physical serial ports are subject to OS device file permissions (`COMx`, `/dev/ttyUSB*`, `/dev/ttyACM*`). Run edge agent services under least-privilege service accounts. |
| **SignalR Multi-Tenant Bridge** | WebSockets / HTTPS | `PrinterHub` enforces `[Authorize]` and Fail-Closed 4D scope validation (`tenant:{t}:company:{c}:branch:{b}:printer:{P}`). **In production multi-user environments, always configure `PrinterHubOptions.RequiredPermissions` (e.g. `"printing:agent"`)** so standard branch user tokens cannot subscribe to physical printer streams. |
| **Image Processing DoS** | Monochrome Imaging | All bitmap converters enforce `MaxDimension = 8192`, `biSize >= 40`, `biPlanes == 1`, `biCompression == 0` (`BI_RGB`), and 64-bit `checked` buffer arithmetic to prevent decompression bombs and heap exhaustion. |
| **ESC/POS & ZPL Injection** | Bytecode Compilers | `EscPosBuilder` defaults to `safeMode: true` and zeros pooled encoding buffers (`clearArray: true`). `ZplBuilder` validates font/orientation identifiers, blocks control chars in barcodes, and integrates `ZplSanitizer.EscapeForFieldHex` (`^FH_`) for `^`, `~`, `_`, `\`, and ASCII control characters (`0x00..0x1F`, `0x7F`); instantiate `new ZplBuilder(safeMode: true)` when composing untrusted user inputs. |
