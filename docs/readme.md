<!-- Copyright © Erickson Lopez. MIT License. -->
# Technical Documentation Hub — EricksonLopez.Printing

Architecture guides, API references, and printing recipes for **`EricksonLopez.Printing`**.

This suite provides a unified, high-performance, zero-allocation printing architecture for .NET 10.0 LTS (`net10.0`), supporting Point-of-Sale (POS) thermal receipt printers (ESC/POS) and industrial label printers (Zebra ZPL II) via raw TCP sockets, RS-232 serial COM ports, and remote SignalR cloud-to-edge tunnels.

---

## 🗺️ Recommended Learning Paths

```mermaid
graph TD
    Start(["What is your primary use case?"]) -->|"Point of Sale / Receipts"| PathA["Path A: POS Terminals & Thermal Receipts"]
    Start -->|"Logistics / Warehouse / Zebra"| PathB["Path B: Industrial ZPL II Labels"]
    Start -->|"SaaS / Cloud Dispatch"| PathC["Path C: Distributed Cloud-to-Edge Printing"]
    Start -->|"Reference & Experiments"| PathD["Path D: Showcase & Production Cookbook"]

    PathA --> StepA1["1. Quick Start Guide"] --> StepA2["2. ESC/POS Reference"] --> StepA3["3. Imaging & Status Telemetry"]
    PathB --> StepB1["1. Quick Start Guide"] --> StepB2["2. ZPL II Reference"] --> StepB3["3. Graphics & Resilience"]
    PathC --> StepC1["1. SignalR Architecture"] --> StepC2["2. Web-to-Edge Guide"] --> StepC3["3. ADR Catalog"]
    PathD --> StepD1["1. Showcase Project"] --> StepD2["2. Production Cookbook"] --> StepD3["3. API Reference"]
```

---

## 📚 General Documentation Index

### 1. Getting Started & Learning Guides
- **[Quick Start Guide (`quick-start.md`)](quick-start.md)**: Your first ESC/POS receipt and ZPL label in under 5 minutes.
- **[Installation & Configuration Guide (`getting-started.md`)](getting-started.md)**: Package ecosystem, dependency injection (`AddTcpPrinter`, `AddKeyedTcpPrinter`, `AddPooledTcpPrinter`, `AddSerialPrinter`), environment variables, and Docker.
- **[Official Showcase Project Guide (`showcase-guide.md`)](showcase-guide.md)**: Operational guide for running the reference implementation across all 12 progressive levels (Level 00 to Level 11).
- **[Production Cookbook (`cookbook.md`)](cookbook.md)**: 12 complete, production-ready recipes solving real-world receipt, label, and Native AOT JSON requirements.

### 2. Architecture & Design
- **[Architecture & Invariants (`architecture.md`)](architecture.md)**: AST-grounded package topology, runtime sequences, state machines, and class diagrams.
- **[Showcase Functional Map (`showcase/functional-map.md`)](showcase/functional-map.md)**: Archetype II transitions, 5 formal invariant axes, and runtime lifecycle diagrams.
- **[System Architecture Guide (`architecture-guide.md`)](architecture-guide.md)**: Functional system map, processing layers, low-level streaming pipelines, concurrency models, and 6 exhaustive Mermaid diagrams.
- **[SignalR Web-to-Edge Guide (`web-to-edge-guide.md`)](web-to-edge-guide.md)**: Reverse WebSocket tunnels with ASP.NET Core SignalR for dispatching print jobs to branch edge agents across corporate firewalls.
- **[Architecture Decision Records (`adr/readme.md`)](adr/readme.md)**: Formal catalog of 21 architectural decisions (ADR-0001 to ADR-0021) detailing Native AOT, concurrency, memory zero-copy, and connection pooling.

### 3. Technical Reference
- **[Showcase AST API Inventory (`showcase/api-inventory.md`)](showcase/api-inventory.md)**: Exhaustive 9-column AST inventory across all 8 `src/` assemblies and scope boundaries.
- **[Public API Inventory (`api-inventory.md`)](api-inventory.md)**: Summary cataloging all 46 public types in the suite and their coverage in the Showcase.
- **[Complete API Reference (`api-reference.md`)](api-reference.md)**: Microsoft Learn-style reference for all public interfaces, classes, structs, extension methods, and error codes.
- **[ESC/POS Command Reference (`escpos-command-reference.md`)](escpos-command-reference.md)**: Mapping of builder methods to hexadecimal ESC/POS printer bytecode opcodes.
- **[Zebra ZPL II Command Reference (`zpl-command-reference.md`)](zpl-command-reference.md)**: Mapping of standard Zebra commands (`^XA`, `^FO`, `^FD`, `^FS`, `^GB`, `^BC`, `^GF`, etc.).

### 4. Operations, Quality & Best Practices
- **[Best Practices & Physical Safety Guide (`best-practices.md`)](best-practices.md)**: The Golden Rule of Physical Idempotency, ephemeral vs persistent socket selection, and safeMode protection.
- **[Performance & Memory Guide (`performance.md`)](performance.md)**: Zero-allocation streaming, BenchmarkDotNet micro-benchmarks, and Native AOT compatibility profile.
- **[CI/CD, Quality & Infrastructure Guide (`ci-cd-and-quality.md`)](ci-cd-and-quality.md)**: Pure `.NET 10 LTS` GitHub Actions workflows, 95% Stryker mutation testing gates, and release packaging.
- **[Troubleshooting & Diagnostic Guide (`troubleshooting.md`)](troubleshooting.md)**: Diagnosing `PrintingErrorCodes`, corrupted characters, socket timeouts, and COM port conflicts.
- **[Frequently Asked Questions (`faq.md`)](faq.md)**: Direct answers to questions on drivers, physical hardware, Linux compatibility, and offline testing.

### 5. Migration Guides
- **[Migration from ESCPOS_NET (`migration-from-escpos-net.md`)](migration-from-escpos-net.md)**: Replacing exception-throwing architectures with `Result<bool>` pipelines and Native AOT.
- **[Migration from BinaryKits.Zpl (`migration-from-binarykits-zpl.md`)](migration-from-binarykits-zpl.md)**: Upgrading from heap-heavy object syntax trees to zero-allocation fluent streams.

---

## ⚡ Quick Links
- [Main Repository README](../README.md)
- [Changelog (CHANGELOG.md)](../CHANGELOG.md)
- [Support Policy (SUPPORT.md)](../SUPPORT.md)
- [Security Policy (SECURITY.md)](../SECURITY.md)
- [Showcase Source Code](../samples/EricksonLopez.Printing.Showcase)
