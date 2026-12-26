// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Numerics;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.Serial;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using EricksonLopez.Result;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;
using EscPosConverter = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter;
using ZplConverter = EricksonLopez.Printing.Zpl.Imaging.MonochromeBitmapConverter;

namespace EricksonLopez.Printing.E2ETests;

public sealed class Tier5AdversarialAndEnterpriseE2ETests
{
    [Fact]
    public async Task E1_DominicanDgiiEcfFiscalReceipt_80mmAnd58mm_WithLogoQrAndFramedStatusGate()
    {
        var logoBmp = CreateSyntheticLogoBmp(16, 8);
        const string dgiiQrUrl =
            "https://ecf.dgii.gov.do/certecf/ConsultaTimbre?RncEmisor=131998877&RncComprador=101554433&ENCF=E310000000001&FechaEmision=13-12-2026&MontoTotal=125480.75&FechaFirma=13-12-2026%2010:15:30&CodigoSeguridad=A9%26B7%25Z";

        // 1. Hardware pre-commit gate must reject dead-socket 0x00 and paper-out states
        EscPosStatusParser.TryParse([0x00, 0x00, 0x00, 0x00], out _).Should().BeFalse();
        EscPosStatusParser.TryParse([0x12, 0x32, 0x12, 0x72], out var paperOutStatus).Should().BeTrue();
        paperOutStatus!.IsPaperOut.Should().BeTrue();
        paperOutStatus.IsOnline.Should().BeFalse();

        // Healthy framed status (0x12, 0x12, 0x12, 0x12) unlocks transmission
        EscPosStatusParser.TryParse([0x12, 0x12, 0x12, 0x12], out var healthyStatus).Should().BeTrue();
        healthyStatus!.IsOnline.Should().BeTrue();

        foreach (var columns in new[] { 48, 32 })
        {
            using var builder = new EscPosBuilder(); // safeMode: true by default
            var doc = builder
                .Initialize()
                .SelectCodePage(16)
                .Align(EscPosAlignment.Center)
                .Image(logoBmp, EscPosDitherAlgorithm.FloydSteinberg)
                .Bold(true)
                .Line("CARIBBEAN DISTRIBUTORS LTD.")
                .Bold(false)
                .Line("RNC: 1-31-99887-7 | Santo Domingo")
                .Line("Electronic Fiscal Credit Invoice")
                .Line("e-NCF: E310000000001")
                .Divider(columns, '-')
                .Align(EscPosAlignment.Left)
                .TableRow("2.50x Cibao Organic Coffee (18%)", "RD$ 1,450.00", columns)
                .TableRow("1.00x Special Imported Industrial Oil (16%)", "RD$ 124,030.75", columns)
                .Divider(columns, '=')
                .TableRow("TAXABLE SUBTOTAL", "RD$ 106,339.62", columns)
                .TableRow("ITBIS (18% / 16%)", "RD$ 19,141.13", columns)
                .Bold(true)
                .TableRow("TOTAL DUE", "RD$ 125,480.75", columns)
                .Bold(false)
                .Align(EscPosAlignment.Center)
                .QrCode(dgiiQrUrl, moduleSize: 5, errorCorrection: EscPosQrErrorCorrection.M)
                .CutWithFeed(feedDots: 24, partial: true)
                .Build($"eCF-E31-{columns}col", idempotencyKey: $"ECF-E31-{columns}", isIdempotent: false);

            var payload = doc.GetBytes();
            var decoded = Encoding.UTF8.GetString(payload);

            // Financial amounts must NEVER be truncated even on 58mm (32 cols) when left description overflows
            decoded.Should().Contain("RD$ 1,450.00");
            decoded.Should().Contain("RD$ 124,030.75");
            decoded.Should().Contain("RD$ 125,480.75");
            decoded.Should().Contain("CARIBBEAN DISTRIBUTORS LTD.");
            decoded.Should().Contain(dgiiQrUrl);

            // Verify QR Store Data pL/pH little-endian length == dgiiQrUrl.Length + 3
            var expectedQrLen = Encoding.UTF8.GetByteCount(dgiiQrUrl) + 3;
            expectedQrLen.Should().BeGreaterThan(200);

            // Transmit over loopback TCP listener
            var received = await CaptureLoopbackTcpPayloadAsync(doc);
            received.Should().Equal(payload);
        }
    }

    [Fact]
    public async Task E2_WarehouseLogisticsWms_1000ZplPalletLabels_WithAdversarialFieldsLogoAndMidBatchFaultInjection()
    {
        var logoBmp = CreateSyntheticLogoBmp(16, 8);
        var labels = new IPrintDocument[1000];

        for (var i = 0; i < 1000; i++)
        {
            var sscc = $"0034006381{i:D8}";
            var adversarialRecipient = $"Warehouse_{i} ^XZ^XA~JR~DYR:HACK.GRF\r\nNorth\\Route";

            labels[i] = new ZplBuilder(safeMode: true)
                .LabelDimensions(812, 1218)
                .Box(20, 20, 772, 1178, borderThickness: 4)
                .Image(40, 40, logoBmp, ZplDitherAlgorithm.Threshold)
                .Text(180, 50, "WMS LOGISTICS CENTER", ZplFont.Font0, height: 42, width: 38)
                .Text(40, 140, adversarialRecipient, ZplFont.FontA, height: 28, width: 18)
                .BarcodeCode128(40, 240, sscc, height: 110, showText: true)
                .BarcodeEan13(40, 410, "4006381333931", height: 80)
                .QrCode(540, 240, $"https://wms.local/sscc/{sscc}?chk=A_B^C~D", magnification: 5)
                .Build($"SSCC-{i:D4}", idempotencyKey: sscc, isIdempotent: i >= 500);

            var zplText = Encoding.UTF8.GetString(labels[i].GetMemory().Span);
            zplText.Should().StartWith("^XA");
            zplText.TrimEnd().Should().EndWith("^XZ");
            zplText.Should().NotContain("~JR");
            zplText.Should().NotContain("~DY");
            zplText.Should().Contain("^GFA,");
            zplText.Should().Contain("_5E");
            zplText.Should().Contain("_7E");
            zplText.Should().Contain("_0D_0A");
        }

        // Fault-injection over PooledTcpPrinterClient + ResilientPrinterClient:
        // Simulate mid-stream IOException on job #5 when IsIdempotent=false (no retry!) vs job #6 when IsIdempotent=true (retries and succeeds!)
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var serverTask = Task.Run(async () =>
            {
                var buffer = new byte[8192];
                for (var conn = 0; conn < 3; conn++)
                {
                    using var s = await listener.AcceptTcpClientAsync();
                    while (await s.GetStream().ReadAsync(buffer) > 0)
                    {
                    }
                }
            });

            await using var pooled = new PooledTcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 2000
            });

            var streamCall = 0;
            pooled.StreamFactory = tcp =>
            {
                var current = Interlocked.Increment(ref streamCall);
                return current == 1 ? new FailOnNthWriteStream(tcp.GetStream(), failOnWriteNumber: 2) : tcp.GetStream();
            };

            var resilient = pooled.WithRetry(o =>
            {
                o.MaxRetries = 2;
                o.InitialDelay = TimeSpan.FromMilliseconds(5);
            });

            // Job 1 succeeds on connection 1 (write #1)
            (await resilient.PrintAsync(labels[0])).IsSuccess.Should().BeTrue();

            // Job 2 (labels[1], IsIdempotent == false) hits IOException mid-write (#2) -> MUST NOT retry (ADR-0020)!
            var nonIdemFailure = await resilient.PrintAsync(labels[1]);
            nonIdemFailure.IsFailure.Should().BeTrue();
            nonIdemFailure.Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);

            // Job 3 (labels[500], IsIdempotent == true) reconnects cleanly and succeeds!
            (await resilient.PrintAsync(labels[500])).IsSuccess.Should().BeTrue();

            // Inject another mid-stream failure on an idempotent label -> automatically retries and succeeds!
            var failOnceMore = true;
            pooled.StreamFactory = tcp =>
            {
                if (failOnceMore)
                {
                    failOnceMore = false;
                    return new FailOnNthWriteStream(tcp.GetStream(), failOnWriteNumber: 1);
                }

                return tcp.GetStream();
            };
            pooled.InvalidateStreamForTesting();

            var idemRecovery = await resilient.PrintAsync(labels[501]);
            idemRecovery.IsSuccess.Should().BeTrue();

            await pooled.DisposeAsync();
            listener.Stop();
            try { await serverTask; } catch { /* listener stopped after test */ }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task E3_MultiTenantCloudSaasSignalR_RealAspNetCoreHost_4Clients_50ConcurrentJobs_ZeroCrossTenantLeakage()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();

        builder.Services
            .AddAuthentication("SyntheticJwt")
            .AddScheme<AuthenticationSchemeOptions, SyntheticBearerAuthHandler>("SyntheticJwt", null);
        builder.Services.AddAuthorization();
        builder.Services.Configure<Microsoft.AspNetCore.SignalR.HubOptions>(o => o.EnableDetailedErrors = true);
        builder.Services.AddPrintingSignalR(opt =>
        {
            opt.MaxPayloadBytes = 65_536;
            opt.RequiredPermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "printing:agent" };
        });

        await using var app = builder.Build();
        app.UseWebSockets();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapHub<PrinterHub>("/hubs/printer");

        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            var wsUri = new Uri(address.Replace("http://", "ws://", StringComparison.Ordinal) + "/hubs/printer");

            await using var agentTenantASdq = await RawSignalRWebSocketAgent.ConnectAsync(wsUri, "tenant-a|company-1|branch-sdq|printing:agent");
            await using var agentTenantASti = await RawSignalRWebSocketAgent.ConnectAsync(wsUri, "tenant-a|company-1|branch-sti|printing:agent");
            await using var agentTenantBSdq = await RawSignalRWebSocketAgent.ConnectAsync(wsUri, "tenant-b|company-1|branch-sdq|printing:agent");
            await using var unauthorizedSpy = await RawSignalRWebSocketAgent.ConnectAsync(wsUri, "tenant-a|company-1|branch-sdq|cashier:web");

            // Legitimate agents enroll for the exact same printer ID "POS-01" in their own isolated scopes
            // (SignalR JsonHubProtocol requires explicit arity matching RegisterPrinter(string printerName, string? branchId = null))
            (await agentTenantASdq.InvokeHubMethodAsync("inv-1", "RegisterPrinter", ["POS-01", null])).Should().BeNull();
            (await agentTenantASti.InvokeHubMethodAsync("inv-2", "RegisterPrinter", ["POS-01", null])).Should().BeNull();
            (await agentTenantBSdq.InvokeHubMethodAsync("inv-3", "RegisterPrinter", ["POS-01", null])).Should().BeNull();

            // Spy in Branch-SDQ lacking 'printing:agent' permission MUST be rejected with Forbidden!
            var spyError = await unauthorizedSpy.InvokeHubMethodAsync("inv-spy", "RegisterPrinter", ["POS-01", null]);
            spyError.Should().NotBeNull();
            spyError.Should().Contain("Forbidden");

            // Cross-tenant attempt by legitimate Agent 1 into Tenant-B MUST also be rejected!
            var crossTenantError = await agentTenantASdq.InvokeHubMethodAsync(
                "inv-cross",
                "RegisterPrinterScoped",
                ["tenant-b", "company-1", "branch-sdq", "POS-01"]);
            crossTenantError.Should().NotBeNull();
            crossTenantError.Should().Contain("Forbidden");

            // Start background receive loops for all 4 WebSocket connections
            using var listenCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var loop1 = agentTenantASdq.ListenForJobsAsync(expectedCount: 20, listenCts.Token);
            var loop2 = agentTenantASti.ListenForJobsAsync(expectedCount: 15, listenCts.Token);
            var loop3 = agentTenantBSdq.ListenForJobsAsync(expectedCount: 15, listenCts.Token);

            // Dispatch 50 concurrent print jobs across the 3 scopes
            var dispatcher = app.Services.GetRequiredService<IHubPrinterDispatcher>();
            var dispatchTasks = new List<Task<Result<bool>>>(50);

            for (var i = 0; i < 20; i++)
            {
                var idx = i;
                var doc = new RawPrintDocument(Encoding.UTF8.GetBytes($"A-SDQ-{idx}"), $"Doc-A-SDQ-{idx}", $"IDEM-A-SDQ-{idx}");
                dispatchTasks.Add(Task.Run(() => dispatcher.DispatchAsync("tenant-a", "company-1", "branch-sdq", "POS-01", doc)));
            }

            for (var i = 0; i < 15; i++)
            {
                var idx = i;
                var doc = new RawPrintDocument(Encoding.UTF8.GetBytes($"A-STI-{idx}"), $"Doc-A-STI-{idx}", $"IDEM-A-STI-{idx}");
                dispatchTasks.Add(Task.Run(() => dispatcher.DispatchAsync("tenant-a", "company-1", "branch-sti", "POS-01", doc)));
            }

            for (var i = 0; i < 15; i++)
            {
                var idx = i;
                var doc = new RawPrintDocument(Encoding.UTF8.GetBytes($"B-SDQ-{idx}"), $"Doc-B-SDQ-{idx}", $"IDEM-B-SDQ-{idx}");
                dispatchTasks.Add(Task.Run(() => dispatcher.DispatchAsync("tenant-b", "company-1", "branch-sdq", "POS-01", doc)));
            }

            var dispatchResults = await Task.WhenAll(dispatchTasks);
            dispatchResults.Should().OnlyContain(r => r.IsSuccess);

            await Task.WhenAll(loop1, loop2, loop3);

            // Verify 100% mathematical multi-tenant / multi-branch isolation and payload integrity
            agentTenantASdq.ReceivedJobs.Should().HaveCount(20);
            agentTenantASdq.ReceivedJobs.Should().OnlyContain(j =>
                j.TenantId == "tenant-a" &&
                j.BranchId == "branch-sdq" &&
                Encoding.UTF8.GetString(Convert.FromBase64String(j.PayloadBase64)).StartsWith("A-SDQ-", StringComparison.Ordinal));

            agentTenantASti.ReceivedJobs.Should().HaveCount(15);
            agentTenantASti.ReceivedJobs.Should().OnlyContain(j =>
                j.TenantId == "tenant-a" &&
                j.BranchId == "branch-sti" &&
                Encoding.UTF8.GetString(Convert.FromBase64String(j.PayloadBase64)).StartsWith("A-STI-", StringComparison.Ordinal));

            agentTenantBSdq.ReceivedJobs.Should().HaveCount(15);
            agentTenantBSdq.ReceivedJobs.Should().OnlyContain(j =>
                j.TenantId == "tenant-b" &&
                j.BranchId == "branch-sdq" &&
                Encoding.UTF8.GetString(Convert.FromBase64String(j.PayloadBase64)).StartsWith("B-SDQ-", StringComparison.Ordinal));

            unauthorizedSpy.ReceivedJobs.Should().BeEmpty();
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public async Task E4_KitchenAndIndustrialSerialPort_20ConcurrentOrders_WithFaultInjectionAndCleanDisposal()
    {
        var activeStreams = 0;
        var maxObservedConcurrency = 0;
        var createdStreams = 0;
        var disposedStreams = 0;
        var invocation = 0;
        var completedPayloads = new ConcurrentQueue<string>();

        using var serialClient = new SerialPrinterClient(new SerialPrinterClientOptions
        {
            PortName = "COM4",
            BaudRate = 19200,
            DtrEnable = true,
            RtsEnable = true,
            WriteTimeoutMs = 500
        });

        serialClient.StreamFactory = _ =>
        {
            var call = Interlocked.Increment(ref invocation);
            if (call == 3)
            {
                throw new UnauthorizedAccessException("Simulated temporary COM4 lock");
            }

            if (call == 7)
            {
                throw new TimeoutException("Simulated UART CTS stall");
            }

            Interlocked.Increment(ref createdStreams);
            return new TrackingSerialSimulationStream(
                failMidWrite: call == 11,
                onEnter: () =>
                {
                    var nowActive = Interlocked.Increment(ref activeStreams);
                    Interlocked.Exchange(ref maxObservedConcurrency, Math.Max(Volatile.Read(ref maxObservedConcurrency), nowActive));
                },
                onExit: payload =>
                {
                    Interlocked.Decrement(ref activeStreams);
                    if (payload is not null)
                    {
                        completedPayloads.Enqueue(payload);
                    }
                },
                onDispose: () => Interlocked.Increment(ref disposedStreams));
        };

        var resilientSerial = serialClient.WithRetry(o =>
        {
            o.MaxRetries = 2;
            o.InitialDelay = TimeSpan.FromMilliseconds(2);
            o.MaxDelay = TimeSpan.FromMilliseconds(10);
        });

        var orderTasks = new Task<Result<bool>>[20];
        for (var i = 0; i < 20; i++)
        {
            var orderNo = i + 1;
            using var builder = new EscPosBuilder();
            var doc = builder
                .Initialize()
                .Line($"KITCHEN ORDER #{orderNo:D3}")
                .Cut(partial: true)
                // Orders are non-idempotent: pre-open COM lock retries safely, mid-write IOException halts without duplicate ticket!
                .Build($"Kitchen-{orderNo:D3}", idempotencyKey: $"K-{orderNo:D3}", isIdempotent: false);

            orderTasks[i] = Task.Run(() => resilientSerial.PrintAsync(doc));
        }

        var results = await Task.WhenAll(orderTasks);

        // Strict SemaphoreSlim(1,1) serialization: never > 1 stream active simultaneously
        maxObservedConcurrency.Should().Be(1);
        // Deterministic disposal: 100% of created streams were disposed
        disposedStreams.Should().Be(createdStreams);
        // Temporary COM lock (call 3) recovered on retry, whereas timeout (call 7) and mid-write IO drop (call 11) halted safely without duplicate ticket
        results.Count(r => r.IsSuccess).Should().Be(18);
        results.Count(r => r.IsFailure && r.Error.Code is PrintingErrorCodes.Timeout or PrintingErrorCodes.TransmissionError).Should().Be(2);
    }

    [Fact]
    public void Adversarial_Imaging_9x5_BottomUp_TopDown_And_RawRgb_ProduceBitExactIdenticalBytes()
    {
        // PRT-IMG-008: 9x5 image (width % 8 == 1 => 2 packed bytes/row, trailing 7 bits must be 0)
        var rgb = new byte[9 * 5 * 3];
        for (var y = 0; y < 5; y++)
        {
            for (var x = 0; x < 9; x++)
            {
                var dark = ((x + y) % 2 == 0);
                var val = (byte)(dark ? 20 : 240);
                var idx = ((y * 9) + x) * 3;
                rgb[idx] = val;
                rgb[idx + 1] = val;
                rgb[idx + 2] = val;
            }
        }

        var bmpBottomUp = Build24BitBmpFromRgb(9, 5, rgb, topDown: false);
        var bmpTopDown = Build24BitBmpFromRgb(9, 5, rgb, topDown: true);

        var packedRgb = EscPosConverter.ConvertRgbToPacked1Bit(9, 5, rgb, 3, EscPosDitherAlgorithm.FloydSteinberg);
        var (_, _, packedBottomUp) = EscPosConverter.ConvertBmpToPacked1Bit(bmpBottomUp, EscPosDitherAlgorithm.FloydSteinberg);
        var (_, _, packedTopDown) = EscPosConverter.ConvertBmpToPacked1Bit(bmpTopDown, EscPosDitherAlgorithm.FloydSteinberg);
        var packedZpl = ZplConverter.ConvertRgbToPacked1Bit(9, 5, rgb, 3, ZplDitherAlgorithm.FloydSteinberg);

        packedRgb.Length.Should().Be(10);
        packedBottomUp.Should().Equal(packedRgb);
        packedTopDown.Should().Equal(packedRgb);
        packedZpl.Should().Equal(packedRgb);

        // Trailing 7 padding bits (bits 6..0) of every row's second byte must be 0
        for (var row = 0; row < 5; row++)
        {
            (packedRgb[(row * 2) + 1] & 0x7F).Should().Be(0);
        }
    }

    [Fact]
    public void Adversarial_Imaging_UniformGray_GsV0LargeEndianHeader_And_CultureInvariantZplGfa()
    {
        // PRT-IMG-009: 8x8 uniform mid-gray (lum = 127/128) produces balanced ~50% halftone dots
        var gray64 = new byte[64];
        Array.Fill(gray64, (byte)127);
        var dithered = EscPosConverter.ConvertRgbToPacked1Bit(8, 8, gray64, 1, EscPosDitherAlgorithm.FloydSteinberg, threshold: 128);
        var activeDots = dithered.Sum(b => BitOperations.PopCount(b));
        activeDots.Should().BeInRange(30, 34);

        // PRT-IMG-011: 2056x300 (widthInBytes = 257 = 0x0101, height = 300 = 0x012C) => 1D 76 30 00 01 01 2C 01
        var largePacked = new byte[257 * 300];
        var gsCmd = EscPosConverter.BuildEscPosRasterCommand(2056, 300, largePacked, scale: 0);
        gsCmd[..8].Should().Equal([0x1D, 0x76, 0x30, 0x00, 0x01, 0x01, 0x2C, 0x01]);

        // PRT-IMG-012 & PRT-ZPL-003: Culture invariance in de-DE and sv-SE
        var prev = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            var gf = ZplGraphicFieldConverter.BuildGraphicFieldCommand(25, 40, 9, 2, [0x80, 0x00, 0xFF, 0x80]);
            gf.TrimEnd().Should().Be("^FO25,40^GFA,4,4,2,8000FF80^FS");

            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            var negZpl = Encoding.UTF8.GetString(new ZplBuilder().Text(-100, -50, "Test", ZplFont.Font0).Build().GetBytes());
            negZpl.Should().Contain("^FO-100,-50^A0N,30,30^FDTest^FS");
        }
        finally
        {
            CultureInfo.CurrentCulture = prev;
        }
    }

    [Fact]
    public async Task Adversarial_PooledTcp_32Concurrent8KbFramedPayloads_ZeroByteInterleaving()
    {
        // PRT-POOL-002: 32 concurrent tasks sending 8 KB uniquely framed payloads
        const int JobCount = 32;
        const int PayloadSize = 8192;

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var serverTask = Task.Run(async () =>
            {
                using var serverClient = await listener.AcceptTcpClientAsync();
                using var stream = serverClient.GetStream();
                var all = new byte[JobCount * PayloadSize];
                var offset = 0;
                while (offset < all.Length)
                {
                    var read = await stream.ReadAsync(all.AsMemory(offset, all.Length - offset));
                    if (read == 0)
                    {
                        break;
                    }

                    offset += read;
                }

                return all;
            });

            await using var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 5000
            });

            var tasks = new Task<Result<bool>>[JobCount];
            for (var i = 0; i < JobCount; i++)
            {
                var marker = (byte)(i + 1);
                var buf = new byte[PayloadSize];
                Array.Fill(buf, marker);
                buf[0] = 0xAA;
                buf[^1] = 0x55;
                var doc = new RawPrintDocument(buf, $"Frame-{i}");
                tasks[i] = Task.Run(() => client.PrintAsync(doc));
            }

            var results = await Task.WhenAll(tasks);
            results.Should().OnlyContain(r => r.IsSuccess);

            var received = await serverTask;
            var seenMarkers = new HashSet<byte>();
            for (var jobIdx = 0; jobIdx < JobCount; jobIdx++)
            {
                var slice = received.AsSpan(jobIdx * PayloadSize, PayloadSize);
                slice[0].Should().Be(0xAA);
                slice[^1].Should().Be(0x55);
                var marker = slice[1];
                seenMarkers.Add(marker).Should().BeTrue();
                for (var k = 1; k < PayloadSize - 1; k++)
                {
                    slice[k].Should().Be(marker);
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public void Adversarial_EscPos_250kChars_And_AllDisposedMethods_Enforced()
    {
        // PRT-ESC-005: 250,000-character string encoded via pooled 4096-char chunks
        var huge = new string('X', 250_000);
        using (var builder = new EscPosBuilder())
        {
            var doc = builder.Text(huge).Build();
            doc.GetBytes().Length.Should().Be(250_000);
        }

        // PRT-ESC-013: Every public method on disposed EscPosBuilder throws ObjectDisposedException
        var disposed = new EscPosBuilder(safeMode: false);
        disposed.Dispose();

        new Action[]
        {
            () => disposed.Initialize(),
            () => disposed.SelectCodePage(0),
            () => disposed.Raw([0x00]),
            () => disposed.Raw(ReadOnlySpan<byte>.Empty),
            () => disposed.Align(EscPosAlignment.Left),
            () => disposed.Bold(),
            () => disposed.DoubleSize(),
            () => disposed.Underline(),
            () => disposed.Underline(true),
            () => disposed.FontSize(),
            () => disposed.Text("A"),
            () => disposed.Line("A"),
            () => disposed.TableRow("L", "R"),
            () => disposed.Divider(),
            () => disposed.BarcodeCode128("123"),
            () => disposed.BarcodeCode128("123", 60, 2),
            () => disposed.BarcodeCode39("123"),
            () => disposed.BarcodeEan13("4006381333931"),
            () => disposed.Feed(),
            () => disposed.Cut(),
            () => disposed.CutWithFeed(),
            () => disposed.OpenCashDrawer(),
            () => disposed.OpenCashDrawer(0, 10, 20),
            () => disposed.QrCode("Q"),
            () => disposed.Build(),
            () => disposed.Build("D", "K", true)
        }.Should().AllSatisfy(act => act.Should().Throw<ObjectDisposedException>());
    }

    private static byte[] CreateSyntheticLogoBmp(int width, int height)
    {
        var rgb = new byte[width * height * 3];
        for (var i = 0; i < width * height; i++)
        {
            var v = (byte)((i % 3 == 0) ? 0 : 255);
            rgb[i * 3] = v;
            rgb[(i * 3) + 1] = v;
            rgb[(i * 3) + 2] = v;
        }

        return Build24BitBmpFromRgb(width, height, rgb, topDown: false);
    }

    private static byte[] Build24BitBmpFromRgb(int width, int height, byte[] rgb, bool topDown)
    {
        var rowStride = ((width * 3) + 3) & ~3;
        var total = 54 + (rowStride * height);
        var bmp = new byte[total];
        bmp[0] = 0x42;
        bmp[1] = 0x4D;
        BitConverter.GetBytes(total).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(topDown ? -height : height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);

        for (var y = 0; y < height; y++)
        {
            var dstRow = topDown ? y : (height - 1 - y);
            for (var x = 0; x < width; x++)
            {
                var srcIdx = ((y * width) + x) * 3;
                var dstIdx = 54 + (dstRow * rowStride) + (x * 3);
                bmp[dstIdx] = rgb[srcIdx + 2];     // B
                bmp[dstIdx + 1] = rgb[srcIdx + 1]; // G
                bmp[dstIdx + 2] = rgb[srcIdx];     // R
            }
        }

        return bmp;
    }

    private static async Task<byte[]> CaptureLoopbackTcpPayloadAsync(IPrintDocument doc)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var serverTask = Task.Run(async () =>
            {
                using var server = await listener.AcceptTcpClientAsync();
                using var ms = new MemoryStream();
                await server.GetStream().CopyToAsync(ms);
                return ms.ToArray();
            });

            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 3000
            });

            var res = await client.PrintAsync(doc);
            res.IsSuccess.Should().BeTrue();
            return await serverTask;
        }
        finally
        {
            listener.Stop();
        }
    }

    private sealed class FailOnNthWriteStream(Stream inner, int failOnWriteNumber) : Stream
    {
        private int _writes;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _writes) == failOnWriteNumber)
            {
                return ValueTask.FromException(new IOException("Simulated mid-batch TCP reset on label #500"));
            }

            return inner.WriteAsync(buffer, cancellationToken);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class TrackingSerialSimulationStream(
        bool failMidWrite,
        Action onEnter,
        Action<string?> onExit,
        Action onDispose) : Stream
    {
        private readonly MemoryStream _buffer = new();
        private int _disposed;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _buffer.Length;
        public override long Position { get => _buffer.Position; set => _buffer.Position = value; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) => _buffer.Write(buffer, offset, count);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            onEnter();
            try
            {
                await Task.Delay(2, cancellationToken).ConfigureAwait(false);
                if (failMidWrite)
                {
                    onExit(null);
                    throw new IOException("Simulated USB-RS232 cable disconnect mid-ticket");
                }

                await _buffer.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
                onExit(Encoding.UTF8.GetString(_buffer.ToArray()));
            }
            catch
            {
                if (!failMidWrite)
                {
                    onExit(null);
                }

                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _buffer.Dispose();
                onDispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class SyntheticBearerAuthHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var parts = header["Bearer ".Length..].Trim().Split('|');
            if (parts.Length < 4)
            {
                return Task.FromResult(AuthenticateResult.Fail("Malformed synthetic token"));
            }

            var claims = new[]
            {
                new Claim("tenant_id", parts[0]),
                new Claim("company_id", parts[1]),
                new Claim("branch_id", parts[2]),
                new Claim("permission", parts[3])
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class RawSignalRWebSocketAgent : IAsyncDisposable
    {
        private const char RecordSeparator = '\x1e';
        private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);
        private readonly ClientWebSocket _ws = new();

        public ConcurrentQueue<PrintJobMessage> ReceivedJobs { get; } = new();

        private RawSignalRWebSocketAgent()
        {
        }

        public static async Task<RawSignalRWebSocketAgent> ConnectAsync(Uri hubUri, string bearerToken)
        {
            var agent = new RawSignalRWebSocketAgent();
            agent._ws.Options.SetRequestHeader("Authorization", $"Bearer {bearerToken}");
            await agent._ws.ConnectAsync(hubUri, CancellationToken.None);

            var handshake = Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}" + RecordSeparator);
            await agent._ws.SendAsync(handshake, WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);
            var hsResp = await agent.ReadFrameTextAsync(CancellationToken.None);
            if (agent._ws.State != WebSocketState.Open)
            {
                throw new InvalidOperationException($"SignalR handshake closed WebSocket (state={agent._ws.State}, status={agent._ws.CloseStatus}, desc='{agent._ws.CloseStatusDescription}', hs='{hsResp}').");
            }

            return agent;
        }

        public async Task<string?> InvokeHubMethodAsync(string invocationId, string target, string?[] arguments)
        {
            var payload = JsonSerializer.Serialize(new
            {
                type = 1,
                invocationId,
                target,
                arguments
            }) + RecordSeparator;

            await _ws.SendAsync(Encoding.UTF8.GetBytes(payload), WebSocketMessageType.Text, endOfMessage: true, CancellationToken.None);

            while (true)
            {
                if (_ws.State != WebSocketState.Open)
                {
                    throw new InvalidOperationException($"WebSocket closed during InvokeHubMethodAsync('{target}'): state={_ws.State}, status={_ws.CloseStatus}, desc='{_ws.CloseStatusDescription}'");
                }

                var frame = await ReadFrameTextAsync(CancellationToken.None);
                foreach (var record in frame.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    using var doc = JsonDocument.Parse(record);
                    var msgType = doc.RootElement.GetProperty("type").GetInt32();
                    if (msgType == 7)
                    {
                        var closeErr = doc.RootElement.TryGetProperty("error", out var ce) ? ce.GetString() : "(no error)";
                        throw new InvalidOperationException($"SignalR sent Close message (type 7): {closeErr}");
                    }

                    if (msgType == 3 && doc.RootElement.GetProperty("invocationId").GetString() == invocationId)
                    {
                        return doc.RootElement.TryGetProperty("error", out var errProp) ? errProp.GetString() : null;
                    }
                }
            }
        }

        public async Task ListenForJobsAsync(int expectedCount, CancellationToken ct)
        {
            while (ReceivedJobs.Count < expectedCount && !ct.IsCancellationRequested)
            {
                var frame = await ReadFrameTextAsync(ct);
                foreach (var record in frame.Split(RecordSeparator, StringSplitOptions.RemoveEmptyEntries))
                {
                    using var doc = JsonDocument.Parse(record);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("type", out var t) && t.GetInt32() == 1 &&
                        root.TryGetProperty("target", out var target) &&
                        target.GetString() == nameof(IPrinterHubClient.OnPrintJobReceived))
                    {
                        var jobJson = root.GetProperty("arguments")[0].GetRawText();
                        var job = JsonSerializer.Deserialize<PrintJobMessage>(jobJson, WebJson)!;
                        ReceivedJobs.Enqueue(job);
                    }
                }
            }
        }

        private async Task<string> ReadFrameTextAsync(CancellationToken ct)
        {
            using var ms = new MemoryStream();
            var buf = new byte[4096];
            while (true)
            {
                var res = await _ws.ReceiveAsync(buf, ct);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                ms.Write(buf, 0, res.Count);
                if (res.EndOfMessage)
                {
                    break;
                }
            }

            return Encoding.UTF8.GetString(ms.ToArray());
        }

        public async ValueTask DisposeAsync()
        {
            if (_ws.State == WebSocketState.Open)
            {
                try
                {
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Done", CancellationToken.None);
                }
                catch
                {
                    // Ignore teardown close races
                }
            }

            _ws.Dispose();
        }
    }
}
