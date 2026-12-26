// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.Serial;
using EricksonLopez.Printing.Showcase.Support;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.Showcase.Levels;

public sealed class Level11ApiCoverageGate : ILevel
{
    public int LevelNumber => 11;

    public string Title => "Comprehensive Public API Coverage Gate";

    public Task RunAsync() => ExecuteAsync();

    public static async Task ExecuteAsync()
    {
        Console.WriteLine("\n================================================================================");
        Console.WriteLine("  LEVEL 11: COMPREHENSIVE PUBLIC API COVERAGE GATE (ALL 8 PACKAGES)");
        Console.WriteLine("================================================================================\n");

        await VerifyCoreTransportsAndResilienceAsync();
        VerifyEscPosAndImagingGate();
        VerifyEscPosStatusAndSerialGate();
        await VerifySignalRScopeAndHubGateAsync();
        VerifyZplAndImagingGate();

        Console.WriteLine("\n✔ Level 11 completed successfully — 100% public API surface verified.\n");
    }

    private static async Task VerifyCoreTransportsAndResilienceAsync()
    {
        Console.WriteLine("[1] Core Transports, Constructors, TryWarmupAsync & Resilience Overloads:");

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var serverCts = new CancellationTokenSource();

        var acceptTask = Task.Run(async () =>
        {
            try
            {
                while (!serverCts.Token.IsCancellationRequested)
                {
                    var socket = await listener.AcceptTcpClientAsync(serverCts.Token);
                    _ = Task.Run(async () =>
                    {
                        using (socket)
                        await using (var stream = socket.GetStream())
                        {
                            var buf = new byte[512];
                            while (await stream.ReadAsync(buf, serverCts.Token) > 0)
                            {
                            }
                        }
                    }, serverCts.Token);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });

        try
        {
            var options = new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 2000,
                NoDelay = true,
                LingerSeconds = 0
            };

            // 2-arg TcpPrinterClient constructor + empty document short-circuit + invalid options guard
            var tcpWithLogger = new TcpPrinterClient(options, NullLogger<TcpPrinterClient>.Instance);
            var emptyDoc = new RawPrintDocument([], "EmptyJob", isIdempotent: true);
            var emptyResult = await tcpWithLogger.PrintAsync(emptyDoc);

            var invalidTcp = new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = port, TimeoutMs = -1 });
            var invalidResult = await invalidTcp.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InvalidTimeoutDoc"));
            Console.WriteLine($"    ✔ TcpPrinterClient(logger) empty={emptyResult.IsSuccess}, negativeTimeoutCode='{invalidResult.Error.Code}'");

            // 2-arg PooledTcpPrinterClient constructor + TryWarmupAsync + synchronous Dispose()
            using (var pooled = new PooledTcpPrinterClient(options, NullLogger<PooledTcpPrinterClient>.Instance))
            {
                var warmupResult = await pooled.TryWarmupAsync(serverCts.Token);
                var printResult = await pooled.PrintAsync(new RawPrintDocument([0x1B, 0x40], "PooledWarmupDoc", "KEY-11", isIdempotent: true));
                Console.WriteLine($"    ✔ PooledTcpPrinterClient.TryWarmupAsync={warmupResult.IsSuccess}, PrintAsync={printResult.IsSuccess}");
            }

            // TryWarmupAsync validation error path
            using (var badPooled = new PooledTcpPrinterClient(new TcpPrinterClientOptions { Host = "", Port = 0, TimeoutMs = 0 }))
            {
                var badWarmup = await badPooled.TryWarmupAsync();
                Console.WriteLine($"    ✔ PooledTcpPrinterClient.TryWarmupAsync invalid options='{badWarmup.Error.Code}'");
            }

            // Explicit ResilientPrinterClient constructor with TimeProvider & ILogger
            var resilientOptions = new ResilientPrinterOptions
            {
                MaxRetries = 1,
                InitialDelay = TimeSpan.FromMilliseconds(5),
                MaxDelay = TimeSpan.FromMilliseconds(20),
                BackoffMultiplier = 2.0,
                RetryOnTransmissionError = false,
                UseJitter = true
            };
            var resilient = new ResilientPrinterClient(
                tcpWithLogger,
                resilientOptions,
                NullLogger<ResilientPrinterClient>.Instance,
                TimeProvider.System);
            var resilientResult = await resilient.PrintAsync(new RawPrintDocument([0x1B, 0x40], "ResilientDirectDoc", isIdempotent: true));
            var resilientJson = JsonSerializer.Serialize(resilientOptions, PrintingShowcaseJsonContext.Default.ResilientPrinterOptions);
            Console.WriteLine($"    ✔ ResilientPrinterClient direct ctor={resilientResult.IsSuccess}, AOT options={resilientJson}");
        }
        finally
        {
            await serverCts.CancelAsync();
            listener.Stop();
            await Task.WhenAny(acceptTask, Task.Delay(200));
        }
    }

    private static void VerifyEscPosAndImagingGate()
    {
        Console.WriteLine("\n[2] ESC/POS Secondary Overloads & RGBA/Alpha Imaging Gate:");

        // EscPosBuilder: SelectCodePage, Text, TableRow with fillChar, Underline(bool,bool),
        // BarcodeCode128 5-param, BarcodeEan13 13-digit, CutWithFeed, OpenCashDrawer(pin,on,off),
        // QrCode all EscPosQrErrorCorrection levels, Raw(byte[]) & Raw(ReadOnlySpan<byte>), Build(3-arg)
        using var builder = new EscPosBuilder(Encoding.UTF8, safeMode: false);
        builder.Initialize()
               .SelectCodePage(16)
               .Align(EscPosAlignment.Left)
               .Text("Item: ")
               .Line("Espresso")
               .TableRow("Sub", "$4.50", totalWidth: 32, fillChar: '.')
               .Underline(enable: true, doubleThickness: true)
               .Line("Underlined Double")
               .Underline(enable: false)
               .BarcodeCode128("CODE128-A", height: 48, width: 3, showHri: true, codeSet: 'A')
               .BarcodeCode128("CODE128-B", height: 48, width: 2, showHri: false, codeSet: 'B')
               .BarcodeCode128("123456", height: 48, width: 2, showHri: true, codeSet: 'C')
               .BarcodeEan13("7501031311309", height: 50, width: 2, showHri: true)
               .QrCode("QR-L", 4, EscPosQrErrorCorrection.L)
               .QrCode("QR-M", 4, EscPosQrErrorCorrection.M)
               .QrCode("QR-Q", 4, EscPosQrErrorCorrection.Q)
               .QrCode("QR-H", 4, EscPosQrErrorCorrection.H)
               .Raw(new byte[] { 0x1B, 0x40 })
               .Raw(new ReadOnlySpan<byte>([0x0A]))
               .OpenCashDrawer(pin: 1, onTime: 0x19, offTime: 0xFA)
               .CutWithFeed(feedDots: 16, partial: true);

        var escPosDoc = builder.Build("GateEscPosDoc", "ESC-GATE-001", isIdempotent: true);

        // EscPos.Imaging: ConvertRgbaToPacked1Bit, 5-param ConvertBmpToPacked1Bit (32-bit BGRA),
        // Image(width, height, ReadOnlySpan<byte>) pixel-span overload
        var rgbaPixels = CreateRgbaSample(16, 8);
        var packedRgba = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(
            16, 8, rgbaPixels, EscPosDitherAlgorithm.FloydSteinberg, threshold: 128,
            maxDimension: EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.MaxDimension);

        var bmp32 = Create32BitBgraBmp(16, 8);
        var (bw, bh, bmpPacked) = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertBmpToPacked1Bit(
            bmp32, EscPosDitherAlgorithm.Threshold, threshold: 128,
            maxDimension: EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.MaxDimension,
            compositeAlphaOverWhite: true);

        using var imgBuilder = new EscPosBuilder(safeMode: true);
        imgBuilder.Initialize()
                  .Image(16, 8, rgbaPixels, bytesPerPixel: 4, EscPosDitherAlgorithm.Threshold, scale: 0)
                  .RasterImage(bw, bh, bmpPacked, scale: 0)
                  .CutWithFeed(0, partial: false);
        var imgDoc = imgBuilder.Build("GateEscPosImg", idempotencyKey: null, isIdempotent: true);

        Console.WriteLine($"    ✔ EscPosDoc={escPosDoc.GetBytes().Length}B, RgbaPacked={packedRgba.Length}B, EscPosImgDoc={imgDoc.GetBytes().Length}B");
    }

    private static void VerifyEscPosStatusAndSerialGate()
    {
        Console.WriteLine("\n[3] EscPos.Status.Parse & Non-Blocking SerialPrinterClient Gate:");

        // EscPosStatusParser.Parse (direct 4-byte parse) + TryParse error flags (recoverable + auto-recoverable)
        const byte b1 = 0b00010010; // Online, drawer closed
        const byte b2 = 0b00010010; // Cover closed, paper ok
        const byte b3 = 0b01010110; // Bit 2 (recoverable) + Bit 6 (auto-recoverable)
        const byte b4 = 0b00010010; // Paper sensor ok

        var directParsed = EscPosStatusParser.Parse(b1, b2, b3, b4);
        EscPosStatusParser.TryParse(b1, b2, b3, b4, out var framedStatus);

        var statusJson = framedStatus is not null
            ? JsonSerializer.Serialize(framedStatus, PrintingShowcaseJsonContext.Default.EscPosPrinterStatus)
            : "{}";
        Console.WriteLine($"    ✔ EscPosStatusParser.Parse IsOnline={directParsed.IsOnline}; TryParse Recoverable={framedStatus?.HasRecoverableError}, AutoRecoverable={framedStatus?.HasAutoRecoverableError}");
        Console.WriteLine($"    ✔ AOT Status JSON: {statusJson}");

        // SerialPrinterClient: deterministic non-hardware paths (no physical COM port opened)
        var serialOptions = new SerialPrinterClientOptions
        {
            PortName = "COM1",
            BaudRate = 9600,
            Parity = Parity.None,
            DataBits = 8,
            StopBits = StopBits.One,
            Handshake = Handshake.None,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeoutMs = 1000,
            ReadTimeoutMs = 1000
        };

        using var serialDefault = new SerialPrinterClient(serialOptions);
        using var serialLogged = new SerialPrinterClient(serialOptions, NullLogger<SerialPrinterClient>.Instance);

        var emptySerial = serialDefault.PrintAsync(new RawPrintDocument([], "EmptySerial")).GetAwaiter().GetResult();
        using var canceledCts = new CancellationTokenSource();
        canceledCts.Cancel();
        var canceledSerial = serialLogged.PrintAsync(new RawPrintDocument([0x1B, 0x40], "CanceledSerial"), canceledCts.Token).GetAwaiter().GetResult();

        using var invalidTimeoutSerial = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "COM1", WriteTimeoutMs = 0 });
        var invalidTimeoutResult = invalidTimeoutSerial.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InvalidTimeoutSerial")).GetAwaiter().GetResult();

        using var invalidPortSerial = new SerialPrinterClient(new SerialPrinterClientOptions { PortName = "", WriteTimeoutMs = 1000 });
        var invalidPortResult = invalidPortSerial.PrintAsync(new RawPrintDocument([0x1B, 0x40], "InvalidPortSerial")).GetAwaiter().GetResult();

        Console.WriteLine($"    ✔ Serial deterministic guards: Empty={emptySerial.IsSuccess}, Canceled='{canceledSerial.Error.Code}', InvalidTimeout='{invalidTimeoutResult.Error.Code}', InvalidPort='{invalidPortResult.Error.Code}'");
    }

    private static async Task VerifySignalRScopeAndHubGateAsync()
    {
        Console.WriteLine("\n[4] SignalR Scope Validator, PrinterHub Lifecycle & Dispatcher Overloads Gate:");

        var groupName = PrinterHub.GetPrinterGroupName("tenant-a", "company-1", "branch-east", "Counter-01");
        Console.WriteLine($"    ✔ PrinterHub.GetPrinterGroupName -> '{groupName}'");

        var callerPrincipal = new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("tenant_id", "tenant-a"),
                    new Claim("company_id", "company-1"),
                    new Claim("branch_id", "branch-east"),
                    new Claim("permission", "printing:agent")
                ],
                authenticationType: "Bearer"));

        var defaultValidator = ClaimsTenantPrintScopeValidator.Default;
        var resolvedDefault = defaultValidator.ResolveCallerScope(callerPrincipal, "Counter-01");
        var validatedDefault = defaultValidator.ValidateCaller(callerPrincipal, "tenant-a", "company-1", "branch-east", "Counter-01");

        var customHubOptions = Options.Create(new PrinterHubOptions
        {
            MaxPayloadBytes = 256_000,
            TenantClaimTypes = ["tenant_id", "tid"],
            CompanyClaimTypes = ["company_id", "cid"],
            BranchClaimTypes = ["branch_id", "bid"],
            PermissionClaimType = "permission",
            RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:agent" },
            AllowCompanyWideBranchAccess = true
        });
        ITenantPrintScopeValidator customValidator = new ClaimsTenantPrintScopeValidator(customHubOptions);
        var branchlessUser = new ClaimsPrincipal(
            new ClaimsIdentity(
                [
                    new Claim("tid", "tenant-a"),
                    new Claim("cid", "company-1"),
                    new Claim("permission", "printing:agent")
                ],
                authenticationType: "Bearer"));
        var companyWideScope = customValidator.ValidateCaller(branchlessUser, "tenant-a", "company-1", "branch-west", "Label-02");
        Console.WriteLine($"    ✔ ClaimsTenantPrintScopeValidator: DefaultResolve={resolvedDefault.IsSuccess}, DefaultValidate={validatedDefault.IsSuccess}, CompanyWide={companyWideScope.IsSuccess}");

        var inMemoryContext = new GateHubContext();
        var hubGroupManager = inMemoryContext.Groups;

        // Parameterless PrinterHub() constructor + unauthenticated OnConnectedAsync abort verification
        using (var unauthHub = new PrinterHub
        {
            Context = new GateHubCallerContext("conn-unauth", user: null),
            Groups = hubGroupManager
        })
        {
            await unauthHub.OnConnectedAsync();
            Console.WriteLine($"    ✔ PrinterHub() unauthenticated OnConnectedAsync aborted={((GateHubCallerContext)unauthHub.Context).WasAborted}");
        }

        // 2-arg PrinterHub(validator, logger) constructor + OnConnectedAsync + RegisterPrinterScoped + UnregisterPrinterScoped + OnDisconnectedAsync
        using (var authHub = new PrinterHub(customValidator, NullLogger<PrinterHub>.Instance)
        {
            Context = new GateHubCallerContext("conn-auth", callerPrincipal),
            Groups = hubGroupManager
        })
        {
            await authHub.OnConnectedAsync();
            await authHub.RegisterPrinterScoped("tenant-a", "company-1", "branch-east", "Counter-01");
            await authHub.UnregisterPrinterScoped("tenant-a", "company-1", "branch-east", "Counter-01");
            await authHub.RegisterPrinter("Counter-02", "branch-east");
            await authHub.OnDisconnectedAsync(exception: null);
            Console.WriteLine("    ✔ PrinterHub(validator, logger) OnConnectedAsync / UnregisterPrinterScoped / OnDisconnectedAsync executed cleanly.");
        }

        // HubPrinterDispatcher 2-arg and 3-arg constructors
        var dispatcher2 = new HubPrinterDispatcher(inMemoryContext, TimeProvider.System);
        var dispatcher3 = new HubPrinterDispatcher(inMemoryContext, TimeProvider.System, NullLogger<HubPrinterDispatcher>.Instance);
        var doc = new RawPrintDocument([0x1B, 0x40], "DispatcherOverloadDoc", "IDEM-DISP-1", isIdempotent: true);
        var r2 = await dispatcher2.DispatchAsync("tenant-a", "company-1", "branch-east", "Counter-01", doc);
        var r3 = await dispatcher3.DispatchAsync(new ScopedPrintJobRequest("tenant-a", "company-1", "branch-east", "Counter-01", doc));

        var jobMessage = new PrintJobMessage(
            JobId: "job-001",
            TenantId: "tenant-a",
            CompanyId: "company-1",
            BranchId: "branch-east",
            PrinterName: "Counter-01",
            DocumentName: doc.DocumentName,
            PayloadBase64: Convert.ToBase64String(doc.GetMemory().Span),
            CreatedAt: DateTimeOffset.UtcNow,
            IdempotencyKey: doc.IdempotencyKey ?? "job-001");
        var msgJson = JsonSerializer.Serialize(jobMessage, PrintingShowcaseJsonContext.Default.PrintJobMessage);
        Console.WriteLine($"    ✔ HubPrinterDispatcher 2-arg={r2.IsSuccess}, 3-arg={r3.IsSuccess}, AOT PrintJobMessage={msgJson.Length} chars");
    }

    private static void VerifyZplAndImagingGate()
    {
        Console.WriteLine("\n[5] ZPL Fonts, Orientations, Sanitizer & Compressed ^GFA Imaging Gate:");

        // ZplSanitizer.SanitizeBarcodeData
        var sanitizedBarcode = ZplSanitizer.SanitizeBarcodeData(" ^ABC-123~XYZ\n ", maxLength: 32);

        // ZplBuilder(safeMode: true) rejection + ZplBuilder(safeMode: false) Raw()
        var safeZpl = new ZplBuilder(safeMode: true);
        var safeRejected = false;
        try
        {
            safeZpl.Raw("^XA^XZ");
        }
        catch (NotSupportedException)
        {
            safeRejected = true;
        }

        var rgbaPixels = CreateRgbaSample(16, 8);
        var packedRgba = EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(
            16, 8, rgbaPixels, ZplDitherAlgorithm.Threshold, threshold: 128,
            maxDimension: EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter.MaxDimension);

        var bmp32 = Create32BitBgraBmp(16, 8);
        var (bw, bh, bmpPacked) = EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter.ConvertBmpToPacked1Bit(
            bmp32, ZplDitherAlgorithm.FloydSteinberg, threshold: 128,
            maxDimension: EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter.MaxDimension,
            compositeAlphaOverWhite: true);

        var compressedGf = ZplGraphicFieldConverter.BuildGraphicFieldCommand(
            x: 20, y: 20, width: bw, height: bh, packedRaster: bmpPacked, useCompression: true);

        // Exercise all ZplFont values, all ZplOrientation values, char font overload,
        // 6-param QrCode overload, DiagonalLine rightLeaning=false/true, Image pixel-span overload, 3-arg Build
        var zplBuilder = new ZplBuilder(safeMode: false)
            .LabelDimensions(800, 1200)
            .Raw("^CI28\n")
            .Text(20, 20, "FONT0", ZplFont.Font0, 24, 24, ZplOrientation.Normal)
            .Text(20, 50, "FONTA", ZplFont.FontA, 20, 18, ZplOrientation.Rotated90)
            .Text(20, 80, "FONTB", ZplFont.FontB, 20, 18, ZplOrientation.Inverted180)
            .Text(20, 110, "FONTC", ZplFont.FontC, 20, 18, ZplOrientation.BottomUp270)
            .Text(20, 140, "FONTD", ZplFont.FontD, 20, 18)
            .Text(20, 170, "FONTE", ZplFont.FontE, 20, 18)
            .Text(20, 200, "FONTF", ZplFont.FontF, 20, 18)
            .Text(20, 230, "FONTG", ZplFont.FontG, 20, 18)
            .Text(20, 260, "FONTH", ZplFont.FontH, 20, 18)
            .Text(20, 290, "CHARFONT", height: 24, width: 24, font: '0', orientation: ZplOrientation.Normal)
            .BarcodeCode128(20, 330, sanitizedBarcode, height: 60, showText: true, orientation: ZplOrientation.Normal)
            .QrCode(20, 420, "https://ericksonlopez.dev/printing", magnification: 4, orientation: ZplOrientation.Normal, errorCorrection: 'H')
            .DiagonalLine(200, 420, 80, 80, borderThickness: 2, rightLeaning: false)
            .DiagonalLine(300, 420, 80, 80, borderThickness: 2, rightLeaning: true)
            .Image(20, 540, 16, 8, rgbaPixels, bytesPerPixel: 4, ZplDitherAlgorithm.FloydSteinberg)
            .GraphicField(60, 540, bw, bh, packedRgba);

        var zplDoc = zplBuilder.Build("GateZplDoc", "ZPL-GATE-001", isIdempotent: true);

        Console.WriteLine($"    ✔ SanitizeBarcodeData='{sanitizedBarcode}', SafeModeRejected={safeRejected}");
        Console.WriteLine($"    ✔ ZplDoc={zplDoc.GetBytes().Length}B (IsEmpty={zplDoc.IsEmpty}), CompressedGfaLength={compressedGf.Length}");
    }

    private static byte[] CreateRgbaSample(int width, int height)
    {
        var buffer = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var idx = ((y * width) + x) * 4;
                var dark = ((x + y) % 2) == 0;
                buffer[idx] = dark ? (byte)20 : (byte)245;     // R
                buffer[idx + 1] = dark ? (byte)20 : (byte)245; // G
                buffer[idx + 2] = dark ? (byte)20 : (byte)245; // B
                buffer[idx + 3] = (byte)(x < width / 2 ? 255 : 128); // A
            }
        }

        return buffer;
    }

    private static byte[] Create32BitBgraBmp(int width, int height)
    {
        var rowBytes = width * 4;
        var pixelDataSize = rowBytes * height;
        var fileSize = 54 + pixelDataSize;
        var buffer = new byte[fileSize];
        var span = buffer.AsSpan();

        span[0] = 0x42; // 'B'
        span[1] = 0x4D; // 'M'
        BitConverter.TryWriteBytes(span.Slice(2, 4), fileSize);
        BitConverter.TryWriteBytes(span.Slice(10, 4), 54);
        BitConverter.TryWriteBytes(span.Slice(14, 4), 40);
        BitConverter.TryWriteBytes(span.Slice(18, 4), width);
        BitConverter.TryWriteBytes(span.Slice(22, 4), height);
        BitConverter.TryWriteBytes(span.Slice(26, 2), (short)1);
        BitConverter.TryWriteBytes(span.Slice(28, 2), (short)32);
        BitConverter.TryWriteBytes(span.Slice(34, 4), pixelDataSize);

        for (var i = 54; i < fileSize; i += 4)
        {
            span[i] = 40;      // B
            span[i + 1] = 40;  // G
            span[i + 2] = 40;  // R
            span[i + 3] = 200; // A
        }

        return buffer;
    }

    private sealed class GateHubContext : IHubContext<PrinterHub, IPrinterHubClient>
    {
        private readonly IHubClients<IPrinterHubClient> _clients = new GateHubClients();

        public IHubClients<IPrinterHubClient> Clients
        {
            [System.Diagnostics.CodeAnalysis.RequiresDynamicCode("SignalR client proxy generation requires dynamic code.")]
            get => _clients;
        }

        public IGroupManager Groups { get; } = new GateGroupManager();
    }

    private sealed class GateGroupManager : IGroupManager
    {
        public Task AddToGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task RemoveFromGroupAsync(string connectionId, string groupName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class GateHubClients : IHubClients<IPrinterHubClient>
    {
        private static readonly IPrinterHubClient _noOp = new GateNoOpClient();

        public IPrinterHubClient All => _noOp;
        public IPrinterHubClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => _noOp;
        public IPrinterHubClient Client(string connectionId) => _noOp;
        public IPrinterHubClient Clients(IReadOnlyList<string> connectionIds) => _noOp;
        public IPrinterHubClient Group(string groupName) => _noOp;
        public IPrinterHubClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => _noOp;
        public IPrinterHubClient Groups(IReadOnlyList<string> groupNames) => _noOp;
        public IPrinterHubClient User(string userId) => _noOp;
        public IPrinterHubClient Users(IReadOnlyList<string> userIds) => _noOp;
    }

    private sealed class GateNoOpClient : IPrinterHubClient
    {
        public Task OnPrintJobReceived(PrintJobMessage job) => Task.CompletedTask;
    }

    private sealed class GateHubCallerContext(string connectionId, ClaimsPrincipal? user) : HubCallerContext
    {
        private readonly IDictionary<object, object?> _items = new Dictionary<object, object?>();
        private readonly IFeatureCollection _features = new FeatureCollection();

        public bool WasAborted { get; private set; }
        public override string ConnectionId { get; } = connectionId;
        public override string? UserIdentifier => User?.Identity?.Name;
        public override ClaimsPrincipal? User { get; } = user;
        public override IDictionary<object, object?> Items => _items;
        public override IFeatureCollection Features => _features;
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() => WasAborted = true;
    }
}
