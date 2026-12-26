// Copyright © Erickson Lopez. MIT License.
using System.Text.Json.Serialization;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.SignalR;

namespace EricksonLopez.Printing.Showcase.Support;

[JsonSourceGenerationOptions(
    WriteIndented = false,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TcpPrinterClientOptions))]
[JsonSerializable(typeof(ResilientPrinterOptions))]
[JsonSerializable(typeof(EscPosPrinterStatus))]
[JsonSerializable(typeof(PrintJobMessage))]
[JsonSerializable(typeof(PrintTelemetrySnapshot))]
internal sealed partial class PrintingShowcaseJsonContext : JsonSerializerContext
{
}
