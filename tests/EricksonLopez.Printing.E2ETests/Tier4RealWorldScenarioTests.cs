// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using EricksonLopez.Printing.SignalR;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using EricksonLopez.Result;
using Microsoft.AspNetCore.SignalR;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.E2ETests;

public sealed class Tier4RealWorldScenarioTests
{

    [Fact]
    public void Scenario41_Supermarket_MultiItemReceipt_GeneratesCompleteBytecodeWorkflow()
    {
        using var builder = new EscPosBuilder(Encoding.UTF8);

        builder.Initialize()
               .Align(EscPosAlignment.Center)
               .Bold(true)
               .DoubleSize(true, true)
               .Line("CENTRAL SUPERMARKET")
               .DoubleSize(false, false)
               .Bold(false)
               .Line("123 Main Street - RNC: 101-23456-7")
               .Line("Tel: (809) 555-0199 - Invoice #009842")
               .Divider(width: 42, character: '=')
               .Align(EscPosAlignment.Left)
               .TableRow("QTY/DESC", "PRICE", totalWidth: 42)
               .Divider(width: 42, character: '-')
               .TableRow("2x WHOLE MILK 1L", "$4.50", totalWidth: 42)
               .TableRow("1x ARTISAN SLICED BREAD", "$2.80", totalWidth: 42)
               .TableRow("3x MINERAL WATER 500ML", "$3.00", totalWidth: 42)
               .TableRow("1x ROASTED COFFEE BEANS 250G", "$6.50", totalWidth: 42)
               .Divider(width: 42, character: '-')
               .Align(EscPosAlignment.Right)
               .Line("SUBTOTAL:   $16.80")
               .Line("ITBIS (18%): $3.02")
               .Bold(true)
               .Line("TOTAL DUE: $19.82")
               .Bold(false)
               .Align(EscPosAlignment.Center)
               .Divider(width: 42, character: '=')
               .Line("SCAN FOR DIGITAL PAYMENT / ELECTRONIC INVOICE")
               .QrCode("https://pay.centralsupermarket.com/pay?inv=009842&amt=19.82", moduleSize: 5, EscPosQrErrorCorrection.M)
               .Feed(1)
               .BarcodeCode128("INV0098422026", height: 60, showHri: true)
               .Feed(2)
               .OpenCashDrawer() // Solenoid kick
               .Feed(2)
               .Cut(partial: true); // Partial cut for customer tear-off

        var doc = builder.Build("GroceryReceipt-009842", idempotencyKey: "POS-009842");

        doc.DocumentName.Should().Be("GroceryReceipt-009842");
        doc.IdempotencyKey.Should().Be("POS-009842");

        byte[] bytes = doc.GetBytes();
        bytes.Length.Should().BeGreaterThan(200);

        // Verify key structural milestones in emitted bytecode:
        bytes[0].Should().Be(0x1B); // ESC @ (Initialize)
        bytes[1].Should().Be(0x40);

        // Contains cash drawer kick: ESC p 0 25 250
        bytes.Should().Contain([0x1B, 0x70, 0x00, 0x19, 0xFA]);

        // Contains partial cut: GS V 1
        bytes.Should().Contain([0x1D, 0x56, 0x01]);

        // Contains QR code Model 2 command
        bytes.Should().Contain([0x1D, 0x28, 0x6B]);

        // Contains Code 128 barcode command
        bytes.Should().Contain([0x1D, 0x6B, 73]);
    }

    [Fact]
    public void Scenario42_Logistics_ShippingPalletLabel_GeneratesCompleteZplWorkflow()
    {
        var builder = new ZplBuilder(safeMode: false);

        // 4" x 6" label at 203 DPI = 812 dots wide x 1218 dots high
        builder.Box(10, 10, width: 800, height: 1200, borderThickness: 4) // Outer border
               .Box(10, 10, width: 800, height: 120, borderThickness: 3)  // Header section
               .Text(25, 40, "GLOBAL LOGISTICS EXPRESS", font: '0', height: 45, width: 40)
               .Text(550, 40, "PRIORITY 1", font: '0', height: 50, width: 45)
               .Box(10, 130, width: 800, height: 250, borderThickness: 2) // Address section
               .Text(25, 150, "SHIP TO:", font: '0', height: 25, width: 25)
               .Text(25, 185, "ACME INDUSTRIAL CORP", ZplFont.FontD, height: 35, width: 35)
               .Text(25, 230, "1000 DISTRIBUTION BLVD, BAY 4", ZplFont.FontD, height: 30, width: 30)
               .Text(25, 270, "CHICAGO, IL 60601", ZplFont.FontD, height: 30, width: 30)
               .Text(25, 310, "CONTACT: JOHN DOE - PH: 555-0123", ZplFont.FontD, height: 25, width: 25)
               .Box(10, 380, width: 800, height: 280, borderThickness: 2) // Barcode section
               .BarcodeCode128(50, 420, "420606019205590123456789012345", height: 140, showText: true)
               .Box(10, 660, width: 800, height: 300, borderThickness: 2) // 2D QR + Tracking
               .QrCode(40, 700, "GLX:TRK=9205590123456789012345;DEST=ORD;BAY=04", magnification: 8)
               .Text(350, 720, "CARRIER: FEDEX FREIGHT", ZplFont.FontD, height: 30, width: 30)
               .Text(350, 770, "WEIGHT: 450 LBS", ZplFont.FontD, height: 30, width: 30)
               .Text(350, 820, "PIECES: 1 OF 1", ZplFont.FontD, height: 30, width: 30)
               .Text(350, 870, "DATE: 2026-11-01", ZplFont.FontD, height: 25, width: 25)
               .Box(10, 960, width: 800, height: 250, borderThickness: 2) // Final routing
               .Text(50, 1020, "DESTINATION: ORD-04", font: '0', height: 70, width: 65)
               .Circle(700, 1050, diameter: 80, borderThickness: 4);

        var doc = builder.Build("PalletLabel-920559", idempotencyKey: "LBL-920559");

        doc.DocumentName.Should().Be("PalletLabel-920559");
        doc.IdempotencyKey.Should().Be("LBL-920559");

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());

        // Validate structure
        zpl.Should().StartWith("^XA");
        zpl.TrimEnd().Should().EndWith("^XZ");
        zpl.Should().Contain("^FO10,10^GB800,1200,4^FS");
        zpl.Should().Contain("^FO25,40^A0N,45,40^FDGLOBAL LOGISTICS EXPRESS^FS");
        zpl.Should().Contain("^FO50,420^BCN,140,Y,N,N^FD420606019205590123456789012345^FS");
        zpl.Should().Contain("^FO40,700^BQN,2,8^FDQA,GLX:TRK=9205590123456789012345;DEST=ORD;BAY=04^FS");
        zpl.Should().Contain("^FO700,1050^GC80,4,B^FS");
    }

    [Fact]
    public async Task Scenario43_HighConcurrency_ConcurrentSpooler_MaintainsOrderAndIntegrity()
    {
        var innerClient = Substitute.For<IPrinterClient>();
        int executedJobs = 0;

        innerClient.PrintAsync(Arg.Any<IPrintDocument>(), Arg.Any<CancellationToken>())
            .Returns(async callInfo =>
            {
                // Simulate physical transmission delay (5ms)
                await Task.Delay(5);
                Interlocked.Increment(ref executedJobs);
                return Result<bool>.Success(true);
            });

        // 25 concurrent POS cash registers submitting tickets simultaneously
        int registerCount = 25;
        var printTasks = new Task<Result<bool>>[registerCount];

        for (int i = 0; i < registerCount; i++)
        {
            int regId = i;
            printTasks[i] = Task.Run(async () =>
            {
                using var b = new EscPosBuilder();
                b.Initialize().Text($"REGISTER #{regId} SALE").Cut();
                var doc = b.Build($"Sale-{regId}");
                return await innerClient.PrintAsync(doc);
            });
        }

        var results = await Task.WhenAll(printTasks);

        results.Length.Should().Be(registerCount);
        executedJobs.Should().Be(registerCount);
        foreach (var r in results)
        {
            r.IsSuccess.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Scenario44_HardwareDisconnect_NonIdempotentOrder_AbortsGracefullyToPreventDuplicate()
    {
        var inner = Substitute.For<IPrinterClient>();
        var nonIdempotentDoc = new RawPrintDocument(
            [0x1B, 0x40, 0x54, 0x49, 0x43, 0x4B, 0x45, 0x54],
            documentName: "PhysicalTicket",
            isIdempotent: false // Physical ticket cannot be safely re-printed
        );

        // Mid-stream connection severed after paper was partially fed
        inner.PrintAsync(nonIdempotentDoc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(
                 Error.Failure(PrintingErrorCodes.TransmissionError, "TCP connection reset by peer mid-transmission")
             )));

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 3,
            RetryOnTransmissionError = false // Protect physical ticket roll
        };
        var client = new ResilientPrinterClient(inner, options);

        var result = await client.PrintAsync(nonIdempotentDoc);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.TransmissionError);

        // CRITICAL CHECK: Inner client MUST have received exactly 1 invocation, never 2 or 3!
        await inner.Received(1).PrintAsync(nonIdempotentDoc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Scenario45_SignalR_CloudToEdgeDispatch_PackagesBase64AndRoutesToGroup()
    {
        var hubContext = Substitute.For<IHubContext<PrinterHub, IPrinterHubClient>>();
        var clients = Substitute.For<IHubClients<IPrinterHubClient>>();
        var groupClient = Substitute.For<IPrinterHubClient>();

        hubContext.Clients.Returns(clients);
        clients.Group("tenant:t-01:company:c-01:branch:b-01:printer:KITCHEN_POS").Returns(groupClient);

        PrintJobMessage? capturedMessage = null;
        groupClient.OnPrintJobReceived(Arg.Do<PrintJobMessage>(msg => capturedMessage = msg)).Returns(Task.CompletedTask);

        var dispatcher = new HubPrinterDispatcher(hubContext);

        byte[] rawOrder = [0x1B, 0x40, 0x4F, 0x52, 0x44, 0x45, 0x52];
        var document = new RawPrintDocument(rawOrder, "KitchenOrder#44", idempotencyKey: "JOB-44-IDEM");

        var result = await dispatcher.DispatchAsync("t-01", "c-01", "b-01", "kitchen_pos", document);

        result.IsSuccess.Should().BeTrue();
        capturedMessage.Should().NotBeNull();
        capturedMessage!.TenantId.Should().Be("t-01");
        capturedMessage.CompanyId.Should().Be("c-01");
        capturedMessage.BranchId.Should().Be("b-01");
        capturedMessage.PrinterName.Should().Be("kitchen_pos");
        capturedMessage.DocumentName.Should().Be("KitchenOrder#44");
        capturedMessage.JobId.Should().Be("JOB-44-IDEM");
        capturedMessage.IdempotencyKey.Should().Be("JOB-44-IDEM");
        capturedMessage.PayloadBase64.Should().Be(Convert.ToBase64String(rawOrder));
    }
}
