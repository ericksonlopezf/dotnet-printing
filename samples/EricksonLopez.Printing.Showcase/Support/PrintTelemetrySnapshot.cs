// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Printing.Showcase.Support;

public sealed record PrintTelemetrySnapshot(
    string DocumentName,
    int ByteCount,
    bool IsIdempotent,
    DateTimeOffset TimestampUtc);
