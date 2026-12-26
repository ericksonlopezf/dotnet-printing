// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.Benchmarks;

[MemoryDiagnoser]
public class PrintingHotPathBenchmarks
{
    private const int ImageSize = 256;

    private string _chunk250Kb = string.Empty;
    private byte[] _rawBytes = [];
    private RawPrintDocument _rawDoc = null!;
    private IPrintDocument _zplDoc = null!;
    private string _zplString = string.Empty;
    private byte[] _statusFrame = [];
    private byte[] _bmp256 = [];
    private byte[] _packed256 = [];
    private HubPrinterDispatcher _dispatcher = null!;
    private ScopedPrintJobRequest _scopedRequest = null!;

    [GlobalSetup]
    public void Setup()
    {
        _chunk250Kb = new string('A', 250 * 1024);
        _rawBytes = Encoding.UTF8.GetBytes("RECEIPT-001\nTOTAL: $42.00\n");
        _rawDoc = new RawPrintDocument(_rawBytes, "Receipt", "bench-doc-1", isIdempotent: true);

        _zplDoc = new ZplBuilder(safeMode: true)
            .LabelDimensions(812, 1218)
            .Text(40, 40, "SHIPPING LABEL #10023")
            .Build("ZebraLabel", "bench-zpl-1", isIdempotent: true);
        _zplString = Encoding.UTF8.GetString(_zplDoc.GetMemory().Span);

        _statusFrame = [0x12, 0x12, 0x12, 0x12];
        _bmp256 = CreateSynthetic24BitBmp(ImageSize, ImageSize);
        (_, _, _packed256) = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertBmpToPacked1Bit(_bmp256, EscPosDitherAlgorithm.Threshold);

        var hubContext = new BenchmarkHubContext();
        var options = Options.Create(new PrinterHubOptions
        {
            MaxPayloadBytes = 512_000,
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:agent" }
        });
        _dispatcher = new HubPrinterDispatcher(hubContext, TimeProvider.System, options, logger: null);
        _scopedRequest = new ScopedPrintJobRequest(
            TenantId: "tenant-bench",
            CompanyId: "company-bench",
            BranchId: "branch-bench",
            PrinterId: "FrontDesk",
            Document: _rawDoc,
            IdempotencyKey: "job-bench-01");
    }

    [Benchmark(Description = "BM-ESC-01: EscPosBuilder Standard POS Receipt")]
    public int EscPosStandardReceipt()
    {
        using var builder = new EscPosBuilder();
        var doc = builder
            .Initialize()
            .Align(EscPosAlignment.Center)
            .Bold(true)
            .Line("ERICKSON LOPEZ POS")
            .Bold(false)
            .Divider(32)
            .Align(EscPosAlignment.Left)
            .TableRow("1x Espresso", "$3.50", 32)
            .TableRow("1x Croissant", "$4.00", 32)
            .Divider(32)
            .TableRow("TOTAL", "$7.50", 32)
            .QrCode("https://ericksonlopez.dev/printing")
            .Build("PosReceipt", _rawDoc.IdempotencyKey);
        return doc.GetBytes().Length;
    }

    [Benchmark(Description = "BM-ESC-02: EscPosBuilder 250KB Chunked UTF-8 (Zero LOH)")]
    public int EscPosChunked250Kb()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Text(_chunk250Kb).Build("Chunked250KB");
        return doc.GetBytes().Length;
    }

    [Benchmark(Description = "BM-ZPL-01: ZplBuilder Industrial Label + Sanitizer")]
    public int ZplIndustrialLabel()
    {
        var doc = new ZplBuilder(safeMode: true)
            .LabelDimensions(812, 1218)
            .Text(50, 50, "ORDER #90210 ^SAFE~CHECK")
            .Text(50, 120, "DESTINATION: SANTO DOMINGO")
            .Build("IndustrialLabel");
        return doc.GetBytes().Length;
    }

    [Benchmark(Description = "BM-ZPL-02A: ZplPrintDocument.WriteToAsync BEFORE (StreamWriter 4KB)")]
    public async Task ZplWriteToAsyncStreamWriterBaseline()
    {
        await using var writer = new StreamWriter(Stream.Null, Encoding.UTF8, bufferSize: 4096, leaveOpen: true);
        await writer.WriteAsync(_zplString).ConfigureAwait(false);
        await writer.FlushAsync().ConfigureAwait(false);
    }

    [Benchmark(Description = "BM-ZPL-02B: ZplPrintDocument.WriteToAsync AFTER (Cached ReadOnlyMemory)")]
    public ValueTask ZplWriteToAsyncCachedMemory()
    {
        return _zplDoc.WriteToAsync(Stream.Null);
    }

    [Benchmark(Description = "BM-DOC-01: RawPrintDocument.GetMemory() Zero-Alloc")]
    public ReadOnlyMemory<byte> RawDocumentGetMemory()
    {
        return _rawDoc.GetMemory();
    }

    [Benchmark(Description = "BM-STAT-01: EscPosStatusParser.TryParse 4-Byte Frame")]
    public bool EscPosStatusTryParse()
    {
        return EscPosStatusParser.TryParse(_statusFrame, out _);
    }

    [Benchmark(Description = "BM-IMG-01A: 256x256 BMP Threshold Dither")]
    public byte[] BmpThresholdDither256()
    {
        return EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertBmpToPacked1Bit(_bmp256, EscPosDitherAlgorithm.Threshold).PackedRaster;
    }

    [Benchmark(Description = "BM-IMG-01B: 256x256 BMP Floyd-Steinberg Pooled Dither")]
    public byte[] BmpFloydSteinbergDither256()
    {
        return EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertBmpToPacked1Bit(_bmp256, EscPosDitherAlgorithm.FloydSteinberg).PackedRaster;
    }

    [Benchmark(Description = "BM-IMG-02A: ZPL ^GFA Uncompressed 256x256")]
    public string ZplGraphicFieldUncompressed256()
    {
        return ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, ImageSize, ImageSize, _packed256, useCompression: false);
    }

    [Benchmark(Description = "BM-IMG-02B: ZPL ^GFA ZPL-II RLE Compressed 256x256")]
    public string ZplGraphicFieldRleCompressed256()
    {
        return ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, ImageSize, ImageSize, _packed256, useCompression: true);
    }

    [Benchmark(Description = "BM-SIG-01: HubPrinterDispatcher.DispatchAsync (Span Base64 + UUIDv7)")]
    public async Task<bool> HubDispatcherDispatchAsync()
    {
        var result = await _dispatcher.DispatchAsync(_scopedRequest).ConfigureAwait(false);
        return result.IsSuccess;
    }

    private static byte[] CreateSynthetic24BitBmp(int width, int height)
    {
        const int headerSize = 54;
        var rowStride = ((width * 3) + 3) & ~3;
        var pixelBytes = rowStride * height;
        var data = new byte[headerSize + pixelBytes];

        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BitConverter.TryWriteBytes(data.AsSpan(2, 4), data.Length);
        BitConverter.TryWriteBytes(data.AsSpan(10, 4), headerSize);
        BitConverter.TryWriteBytes(data.AsSpan(14, 4), 40);
        BitConverter.TryWriteBytes(data.AsSpan(18, 4), width);
        BitConverter.TryWriteBytes(data.AsSpan(22, 4), height);
        BitConverter.TryWriteBytes(data.AsSpan(26, 2), (short)1);
        BitConverter.TryWriteBytes(data.AsSpan(28, 2), (short)24);
        BitConverter.TryWriteBytes(data.AsSpan(34, 4), pixelBytes);

        for (var y = 0; y < height; y++)
        {
            var rowStart = headerSize + (y * rowStride);
            for (var x = 0; x < width; x++)
            {
                var luma = (byte)(((x + y) & 1) == 0 ? 32 : 224);
                var idx = rowStart + (x * 3);
                data[idx] = luma;
                data[idx + 1] = luma;
                data[idx + 2] = luma;
            }
        }

        return data;
    }

    private sealed class BenchmarkHubContext : IHubContext<PrinterHub, IPrinterHubClient>
    {
        private static readonly IPrinterHubClient NoOpClient = new NoOpPrinterHubClient();
        private readonly IHubClients<IPrinterHubClient> _clients = new BenchmarkHubClients(NoOpClient);
        private readonly IGroupManager _groups = new NoOpGroupManager();

        public IHubClients<IPrinterHubClient> Clients => _clients;
        public IGroupManager Groups => _groups;
    }

    private sealed class BenchmarkHubClients(IPrinterHubClient client) : IHubClients<IPrinterHubClient>
    {
        public IPrinterHubClient All => client;
        public IPrinterHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => client;
        public IPrinterHubClient Client(string connectionId) => client;
        public IPrinterHubClient Clients(IReadOnlyList<string> connectionIds) => client;
        public IPrinterHubClient Group(string groupName) => client;
        public IPrinterHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => client;
        public IPrinterHubClient Groups(IReadOnlyList<string> groupNames) => client;
        public IPrinterHubClient User(string userId) => client;
        public IPrinterHubClient Users(IReadOnlyList<string> userIds) => client;
    }

    private sealed class NoOpPrinterHubClient : IPrinterHubClient
    {
        public Task OnPrintJobReceived(PrintJobMessage job) => Task.CompletedTask;
    }

    private sealed class NoOpGroupManager : IGroupManager
    {
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
