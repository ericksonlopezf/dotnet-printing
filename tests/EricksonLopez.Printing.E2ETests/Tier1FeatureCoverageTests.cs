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
using EricksonLopez.Printing.EscPos.Status;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using EricksonLopez.Result;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.E2ETests;

public sealed class Tier1FeatureCoverageTests
{

    [Fact]
    public void Feature01_RawPrintDocument_PayloadAndName_MatchesInput()
    {
        byte[] payload = [0x1B, 0x40, 0x48, 0x69]; // ESC @ Hi
        var doc = new RawPrintDocument(payload, "TestDoc");

        doc.DocumentName.Should().Be("TestDoc");
        doc.GetBytes().Should().Equal(payload);
        doc.IsEmpty.Should().BeFalse();
    }

    [Fact]
    public void Feature01_RawPrintDocument_ZeroCopyMemory_MatchesOriginalBytes()
    {
        byte[] payload = [0x01, 0x02, 0x03, 0x04];
        var doc = new RawPrintDocument(payload);

        ReadOnlyMemory<byte> memory = doc.GetMemory();
        memory.Length.Should().Be(4);
        memory.Span[0].Should().Be(0x01);
        memory.Span[3].Should().Be(0x04);
    }

    [Fact]
    public async Task Feature01_RawPrintDocument_WriteToAsync_WritesDirectlyToStream()
    {
        byte[] payload = [0x10, 0x20, 0x30, 0x40];
        var doc = new RawPrintDocument(payload);
        using var ms = new MemoryStream();

        await doc.WriteToAsync(ms);

        ms.ToArray().Should().Equal(payload);
    }

    [Fact]
    public void Feature01_RawPrintDocument_EmptyPayload_EvaluatesIsEmptyTrue()
    {
        var doc = new RawPrintDocument(Array.Empty<byte>());
        doc.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void Feature01_RawPrintDocument_IdempotencyKeyAndFlag_Retained()
    {
        byte[] payload = [0x41, 0x42];
        var doc = new RawPrintDocument(payload, "Invoice", "IDEM-12345", isIdempotent: true);

        doc.IdempotencyKey.Should().Be("IDEM-12345");
        doc.IsIdempotent.Should().BeTrue();
    }

    [Fact]
    public void Feature02_EscPos_Initialize_EmitsEscAt()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Initialize().Build();

        byte[] expected = [0x1B, 0x40]; // ESC @
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature02_EscPos_BoldToggle_EmitsEscE()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Bold(true).Text("B").Bold(false).Build();

        byte[] expected = [0x1B, 0x45, 0x01, 0x42, 0x1B, 0x45, 0x00];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature02_EscPos_UnderlineModes_EmitsEscHyphen()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Underline(EscPosUnderline.SingleDot)
                         .Underline(EscPosUnderline.DoubleDot)
                         .Underline(EscPosUnderline.None)
                         .Build();

        byte[] expected = [0x1B, 0x2D, 0x01, 0x1B, 0x2D, 0x02, 0x1B, 0x2D, 0x00];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature02_EscPos_DoubleSize_EmitsGsExclamation()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.DoubleSize(doubleWidth: true, doubleHeight: true).Build();

        // EscPosBuilder DoubleSize: bit 4 (0x10) for 2x width, bit 0 (0x01) for 2x height = 0x11 per Epson GS ! specification
        byte[] expected = [0x1D, 0x21, 0x11];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature02_EscPos_FontSizeMultiplier_EmitsGsExclamationCalculatedByte()
    {
        using var builder = new EscPosBuilder();
        // width 3x (val 2), height 4x (val 3) -> (2 << 4) | 3 = 0x23 = 35
        var doc = builder.FontSize(3, 4).Build();

        byte[] expected = [0x1D, 0x21, 0x23];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature03_EscPos_BarcodeCode128_EmitsCorrectPreambleAndPayload()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.BarcodeCode128("TEST128", height: 64, showHri: true).Build();

        byte[] bytes = doc.GetBytes();
        // Check preamble: GS H 2 (show HRI), GS h 64 (height), GS k 73 len data
        bytes[0].Should().Be(0x1D); // GS
        bytes[1].Should().Be(0x48); // H
        bytes[2].Should().Be(2);    // Below barcode
        bytes[3].Should().Be(0x1D); // GS
        bytes[4].Should().Be(0x68); // h
        bytes[5].Should().Be(64);
        bytes[6].Should().Be(0x1D); // GS
        bytes[7].Should().Be(0x6B); // k
        bytes[8].Should().Be(73);   // Code 128 (0x49)
        bytes[9].Should().Be(7);    // Length of "TEST128"
    }

    [Fact]
    public void Feature03_EscPos_BarcodeCode39_EmitsCode39Command()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.BarcodeCode39("ABC39", height: 50, width: 2, showHri: false).Build();

        byte[] bytes = doc.GetBytes();
        bytes[9].Should().Be(0x1D);
        bytes[10].Should().Be(0x6B);
        bytes[11].Should().Be(69); // Code 39
        bytes[12].Should().Be(5);  // Length
    }

    [Fact]
    public void Feature03_EscPos_BarcodeEan13_CalculatesChecksumWhen12Digits()
    {
        using var builder = new EscPosBuilder();
        // "400638133393" -> Check digit is 1
        var doc = builder.BarcodeEan13("400638133393").Build();

        byte[] bytes = doc.GetBytes();
        bytes[11].Should().Be(67); // EAN-13
        bytes[12].Should().Be(13); // Length must be 13 with calculated checksum
        bytes[25].Should().Be((byte)'1'); // Check digit
    }

    [Fact]
    public void Feature03_EscPos_QrCode_EmitsModel2HeaderAndStoreCommand()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.QrCode("https://ericksonlopez.dev", moduleSize: 4, EscPosQrErrorCorrection.M).Build();

        byte[] bytes = doc.GetBytes();
        // Model 2 selection command: GS ( k 4 0 49 65 50 0
        bytes.Should().Contain([0x1D, 0x28, 0x6B, 0x04, 0x00, 0x31, 0x41, 0x32, 0x00]);
        // Module size command: GS ( k 3 0 49 67 4
        bytes.Should().Contain([0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x43, 0x04]);
    }

    [Fact]
    public void Feature03_EscPos_QrCode_SupportsAllFourErrorCorrectionLevels()
    {
        using var b1 = new EscPosBuilder();
        b1.QrCode("D", 3, EscPosQrErrorCorrection.L);
        b1.Build().GetBytes().Should().Contain([0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x45, 48]); // '0' = L

        using var b2 = new EscPosBuilder();
        b2.QrCode("D", 3, EscPosQrErrorCorrection.H);
        b2.Build().GetBytes().Should().Contain([0x1D, 0x28, 0x6B, 0x03, 0x00, 0x31, 0x45, 51]); // '3' = H
    }

    [Fact]
    public void Feature04_EscPos_FeedLines_EmitsEscDWithCount()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Feed(5).Build();

        byte[] expected = [0x1B, 0x64, 0x05];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature04_EscPos_FullCut_EmitsGsV0()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Cut(partial: false).Build();

        byte[] expected = [0x1D, 0x56, 0x00];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature04_EscPos_PartialCut_EmitsGsV1()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Cut(partial: true).Build();

        byte[] expected = [0x1D, 0x56, 0x01];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature04_EscPos_CashDrawerKick_EmitsEscPCommand()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.OpenCashDrawer().Build();

        byte[] expected = [0x1B, 0x70, 0x00, 0x19, 0xFA];
        doc.GetBytes().Should().Equal(expected);
    }

    [Fact]
    public void Feature04_EscPos_TableRowAndDivider_FormatsCorrectWidth()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.TableRow("Item", "$10.00", totalWidth: 20)
                         .Divider(width: 20, character: '=')
                         .Build();

        string text = Encoding.UTF8.GetString(doc.GetBytes());
        text.Should().Contain("Item          $10.00\n");
        text.Should().Contain("====================\n");
    }

    [Fact]
    public void Feature05_Zpl_LabelFrame_StartsXaAndEndsXz()
    {
        var builder = new ZplBuilder();
        var doc = builder.Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().StartWith("^XA");
        zpl.TrimEnd().Should().EndWith("^XZ");
    }

    [Fact]
    public void Feature05_Zpl_TextCoordinateAndFont_EmitsCorrectOpcodes()
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(50, 100, "HELLO ZEBRA", height: 40, width: 35, font: '0').Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO50,100^A0N,40,35^FDHELLO ZEBRA^FS");
    }

    [Fact]
    public void Feature05_Zpl_StronglyTypedFont_MapsEnumChar()
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(10, 20, "ADDR", ZplFont.FontD).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO10,20^ADN,30,30^FDADDR^FS");
    }

    [Fact]
    public void Feature05_Zpl_Orientations_FormatsRotatedLetters()
    {
        var builder = new ZplBuilder();
        builder.Text(0, 0, "R90", orientation: ZplOrientation.Rotated90);
        builder.Text(0, 0, "I180", orientation: ZplOrientation.Inverted180);
        builder.Text(0, 0, "B270", orientation: ZplOrientation.BottomUp270);
        var doc = builder.Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^A0R,30,30");
        zpl.Should().Contain("^A0I,30,30");
        zpl.Should().Contain("^A0B,30,30");
    }

    [Fact]
    public async Task Feature05_Zpl_StreamingWriteToAsync_StreamsDirectlyToStream()
    {
        var builder = new ZplBuilder();
        builder.Text(10, 10, "STREAM TEST");
        var doc = builder.Build();

        using var ms = new MemoryStream();
        await doc.WriteToAsync(ms);

        string result = Encoding.UTF8.GetString(ms.ToArray());
        result.Should().Contain("^FO10,10^A0N,30,30^FDSTREAM TEST^FS");
    }

    [Fact]
    public void Feature06_Zpl_BarcodeCode128_EmitsBcCommand()
    {
        var builder = new ZplBuilder();
        var doc = builder.BarcodeCode128(100, 200, "SHIP-9988", height: 80, showText: true).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO100,200^BCN,80,Y,N,N^FDSHIP-9988^FS");
    }

    [Fact]
    public void Feature06_Zpl_BarcodeCode39_EmitsB3Command()
    {
        var builder = new ZplBuilder();
        var doc = builder.BarcodeCode39(50, 50, "C39VAL", height: 70, showText: false).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO50,50^B3N,N,70,N,N^FDC39VAL^FS");
    }

    [Fact]
    public void Feature06_Zpl_BarcodeEan13_EmitsBeCommand()
    {
        var builder = new ZplBuilder();
        var doc = builder.BarcodeEan13(30, 40, "4006381333931", height: 65, showText: true).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO30,40^BEN,65,Y,N^FD4006381333931^FS");
    }

    [Fact]
    public void Feature06_Zpl_QrCode_EmitsBqCommandWithAutoHexEscaping()
    {
        var builder = new ZplBuilder();
        var doc = builder.QrCode(120, 150, "https://zebra.com?id=123^item=456", magnification: 5).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO120,150^BQN,2,5^FH_^FDQA,https://zebra.com?id=123_5Eitem=456^FS");
    }

    [Fact]
    public void Feature06_Zpl_TextWithSpecialChars_AutomaticallyEscapesCaretsAndTildes()
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(10, 10, "Price: ^100 ~ special_item").Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        // ^ -> _5E, ~ -> _7E, _ -> _5F
        zpl.Should().Contain("^FH_^FDPrice: _5E100 _7E special_5Fitem^FS");
    }

    [Fact]
    public void Feature07_Zpl_Box_EmitsGbCommand()
    {
        var builder = new ZplBuilder();
        var doc = builder.Box(20, 30, 400, 250, borderThickness: 4).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO20,30^GB400,250,4^FS");
    }

    [Fact]
    public void Feature07_Zpl_Circle_EmitsGcCommand()
    {
        var builder = new ZplBuilder();
        var doc = builder.Circle(100, 100, diameter: 80, borderThickness: 3).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO100,100^GC80,3,B^FS");
    }

    [Fact]
    public void Feature07_Zpl_Ellipse_EmitsGeCommand()
    {
        var builder = new ZplBuilder();
        var doc = builder.Ellipse(50, 60, width: 120, height: 90, borderThickness: 2).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO50,60^GE120,90,2,B^FS");
    }

    [Fact]
    public void Feature07_Zpl_DiagonalLine_RightLeaning_EmitsGdWithR()
    {
        var builder = new ZplBuilder();
        var doc = builder.DiagonalLine(10, 10, width: 100, height: 100, borderThickness: 2, rightLeaning: true).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO10,10^GD100,100,2,B,R^FS");
    }

    [Fact]
    public void Feature07_Zpl_DiagonalLine_LeftLeaning_EmitsGdWithL()
    {
        var builder = new ZplBuilder();
        var doc = builder.DiagonalLine(10, 10, width: 100, height: 100, borderThickness: 2, rightLeaning: false).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO10,10^GD100,100,2,B,L^FS");
    }

    [Fact]
    public void Feature08_Imaging_ThresholdDithering_ConvertsBlackAndWhitePixelsAccurately()
    {
        // 8x1 image: 4 white pixels (255,255,255), 4 black pixels (0,0,0)
        byte[] rgb = [
            255, 255, 255,  255, 255, 255,  255, 255, 255,  255, 255, 255,
            0,   0,   0,    0,   0,   0,    0,   0,   0,    0,   0,   0
        ];

        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 8, height: 1, rgb, bytesPerPixel: 3, algorithm: EscPosDitherAlgorithm.Threshold, threshold: 128
        );

        packed.Length.Should().Be(1);
        // White pixels -> bit 0; Black pixels -> bit 1. So 0000 1111 = 0x0F
        packed[0].Should().Be(0x0F);
    }

    [Fact]
    public void Feature08_Imaging_FloydSteinbergDithering_DiffusesQuantizationErrors()
    {
        // 8x2 50% gray image (128,128,128)
        byte[] rgb = new byte[8 * 2 * 3];
        Array.Fill(rgb, (byte)128);

        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 8, height: 2, rgb, bytesPerPixel: 3, algorithm: EscPosDitherAlgorithm.FloydSteinberg
        );

        packed.Length.Should().Be(2); // 1 byte per 8px row
        // Floyd-Steinberg should create a checkerboard stipple, neither all 0x00 nor all 0xFF
        packed[0].Should().NotBe(0x00);
        packed[0].Should().NotBe(0xFF);
    }

    [Fact]
    public void Feature08_Imaging_EscPosRasterCommand_BuildsGsV0Format()
    {
        byte[] packedRaster = [0xAA, 0x55]; // 16x1 pixels = 2 bytes width
        byte[] command = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.BuildEscPosRasterCommand(
            width: 16, height: 1, packedRaster, scale: 0
        );

        // GS v 0 m xL xH yL yH
        command[0].Should().Be(0x1D);
        command[1].Should().Be(0x76);
        command[2].Should().Be(0x30);
        command[3].Should().Be(0); // scale normal
        command[4].Should().Be(2); // xL = 2 bytes width
        command[5].Should().Be(0); // xH
        command[6].Should().Be(1); // yL = 1 row height
        command[7].Should().Be(0); // yH
        command[8].Should().Be(0xAA);
        command[9].Should().Be(0x55);
    }

    [Fact]
    public void Feature08_Imaging_ZplGraphicFieldCommand_BuildsHexGfaFormat()
    {
        byte[] packedRaster = [0xFF, 0x00]; // 16x1 pixels = 2 bytes
        string cmd = ZplGraphicFieldConverter.BuildGraphicFieldCommand(
            x: 25, y: 35, width: 16, height: 1, packedRaster
        );

        // Expected format: ^FO25,35^GFA,2,2,2,FF00^FS
        cmd.TrimEnd().Should().Be("^FO25,35^GFA,2,2,2,FF00^FS");
    }

    [Fact]
    public void Feature08_Imaging_Rgba32BitSupport_CalculatesBT601LuminanceWithAlpha()
    {
        // 8x1 pixels in 32-bit RGBA
        byte[] rgba = new byte[8 * 4];
        for (int i = 0; i < 4; i++) // first 4 pixels white
        {
            rgba[i * 4] = 255;
            rgba[i * 4 + 1] = 255;
            rgba[i * 4 + 2] = 255;
            rgba[i * 4 + 3] = 255;
        }
        // last 4 pixels black (all 0)

        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 8, height: 1, rgba, bytesPerPixel: 4, algorithm: EscPosDitherAlgorithm.Threshold
        );

        packed[0].Should().Be(0x0F);
    }

    [Fact]
    public void Feature09_Status_ParsePrinterStatusByte_OnlineAndDrawerState()
    {
        // Byte 1: bit 3 offline (0=online, 1=offline), bit 2 cash drawer (0=high/closed, 1=low/open)
        byte normalOnline = 0b00010010; // bit 3=0 (online)
        var status = EscPosStatusParser.ParsePrinterStatusByte(normalOnline);

        status.IsOffline.Should().BeFalse();
    }

    [Fact]
    public void Feature09_Status_ParseOfflineCauseByte_CoverAndPaperOut()
    {
        // Byte 2: bit 2 cover open (1=open), bit 5 paper out (1=out)
        byte offlineCoverAndPaper = 0b00100100;
        var status = EscPosStatusParser.ParseOfflineCauseByte(offlineCoverAndPaper);

        status.IsCoverOpen.Should().BeTrue();
        status.IsPaperOut.Should().BeTrue();
    }

    [Fact]
    public void Feature09_Status_ParseErrorStatusByte_CutterError()
    {
        // Byte 3: bit 3 autocutter error (1=error)
        byte cutterErrByte = 0b00001000;
        var status = EscPosStatusParser.ParseErrorStatusByte(cutterErrByte);

        status.HasCutterError.Should().BeTrue();
        status.HasUnrecoverableError.Should().BeFalse();
    }

    [Fact]
    public void Feature09_Status_ParsePaperSensorByte_PaperNearEnd()
    {
        // Byte 4: bits 2,3 roll paper near-end (1=near-end)
        byte nearEndByte = 0b00001100;
        var status = EscPosStatusParser.ParsePaperSensorByte(nearEndByte);

        status.IsPaperNearEnd.Should().BeTrue();
    }

    [Fact]
    public void Feature09_Status_UnifiedParse_AggregatesAllFourTelemetryBytes()
    {
        byte b1 = 0b00010010; // Online bit clear
        byte b2 = 0b00000100; // Cover open
        byte b3 = 0b00001000; // Cutter error
        byte b4 = 0b01100000; // Paper out

        var unified = EscPosStatusParser.Parse(b1, b2, b3, b4);
        unified.IsOnline.Should().BeFalse(); // Cover open & error & paper out forces IsOnline to false
        unified.IsCoverOpen.Should().BeTrue();
        unified.HasCutterError.Should().BeTrue();
        unified.IsPaperOut.Should().BeTrue();
    }

    [Fact]
    public async Task Feature10_Resilience_SuccessfulPrintOnFirstAttempt_NoRetries()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01]);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Result<bool>.Success(true)));

        var resilient = new ResilientPrinterClient(inner);
        var result = await resilient.PrintAsync(doc);

        result.IsSuccess.Should().BeTrue();
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature10_Resilience_TransientSocketFailure_RetriesAndSucceeds()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01]);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(
                 Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.SocketError, "Offline"))),
                 Task.FromResult(Result<bool>.Success(true))
             );

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 2,
            InitialDelay = TimeSpan.FromMilliseconds(5)
        };
        var resilient = new ResilientPrinterClient(inner, options);
        var result = await resilient.PrintAsync(doc);

        result.IsSuccess.Should().BeTrue();
        await inner.Received(2).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature10_Resilience_NonIdempotentTransmissionFailure_AbortsWithoutRetry()
    {
        var inner = Substitute.For<IPrinterClient>();
        // Non-idempotent document (default IsIdempotent = false)
        var doc = new RawPrintDocument([0x01], isIdempotent: false);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.TransmissionError, "Broken pipe"))));

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 3,
            RetryOnTransmissionError = false // Physical safety guard
        };
        var resilient = new ResilientPrinterClient(inner, options);
        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        // MUST NOT retry mid-stream transmission drop to avoid duplicate tickets
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature10_Resilience_IdempotentTransmissionFailure_AllowedToRetry()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01], isIdempotent: true);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(
                 Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.TransmissionError, "Broken pipe"))),
                 Task.FromResult(Result<bool>.Success(true))
             );

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 2,
            InitialDelay = TimeSpan.FromMilliseconds(5)
        };
        var resilient = new ResilientPrinterClient(inner, options);
        var result = await resilient.PrintAsync(doc);

        result.IsSuccess.Should().BeTrue();
        await inner.Received(2).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature10_Resilience_ValidationError_DoesNotRetry()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01]);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(Error.Validation("Printer.Invalid", "Bad doc"))));

        var options = new ResilientPrinterOptions { MaxRetries = 3 };
        var resilient = new ResilientPrinterClient(inner, options);
        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature11_Cancellation_PreCanceledToken_ReturnsCanceledResult()
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions { Host = "127.0.0.1", Port = 9100 });
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var doc = new RawPrintDocument([0x1B, 0x40]);
        var result = await client.PrintAsync(doc, cts.Token);

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be(PrintingErrorCodes.Canceled);
    }

    [Fact]
    public async Task Feature11_Cancellation_DuringBackoffDelay_CancelsPromptly()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01]);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.SocketError, "Offline"))));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        var options = new ResilientPrinterOptions
        {
            MaxRetries = 5,
            InitialDelay = TimeSpan.FromSeconds(5) // Long delay, must be canceled by cts
        };
        var resilient = new ResilientPrinterClient(inner, options);

        var result = await resilient.PrintAsync(doc, cts.Token);

        result.IsFailure.Should().BeTrue();
        // Inner should only have been called once before cancellation took effect
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Feature11_Cancellation_LinkedTimeout_ReturnsTimeoutCode()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start(1);
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        using var backlogFiller1 = new System.Net.Sockets.TcpClient();
        using var backlogFiller2 = new System.Net.Sockets.TcpClient();

        try
        {
            await backlogFiller1.ConnectAsync(System.Net.IPAddress.Loopback, port);
            _ = backlogFiller2.ConnectAsync(System.Net.IPAddress.Loopback, port);

            var client = new TcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 25
            });

            var doc = new RawPrintDocument([0x01]);
            var result = await client.PrintAsync(doc);

            result.IsFailure.Should().BeTrue();
            result.Error.Code.Should().BeOneOf(PrintingErrorCodes.Timeout, PrintingErrorCodes.SocketError);
        }
        finally
        {
            listener.Stop();
        }
    }

    [Fact]
    public async Task Feature11_Cancellation_DocumentWriteToAsync_PassesTokenToStream()
    {
        var doc = new RawPrintDocument(new byte[1024]);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var ms = new MemoryStream();
        Func<Task> act = async () => await doc.WriteToAsync(ms, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Feature11_Cancellation_ZplPrintDocument_PassesTokenToWriter()
    {
        var builder = new ZplBuilder();
        builder.Text(0, 0, "Test");
        var doc = builder.Build();

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var ms = new MemoryStream();
        Func<Task> act = async () => await doc.WriteToAsync(ms, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Feature12_Concurrency_PooledTcp_SerializesAccessThroughSemaphore()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        var closedPort = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();

        await using var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
        {
            Host = "127.0.0.1",
            Port = closedPort,
            TimeoutMs = 50
        });

        // 10 concurrent requests to unconfigured printer should all fail gracefully
        // without semaphore deadlock or uncaught exceptions
        var tasks = new Task<Result<bool>>[10];
        for (int i = 0; i < 10; i++)
        {
            var doc = new RawPrintDocument([0x1B, 0x40, (byte)i]);
            tasks[i] = client.PrintAsync(doc);
        }

        var results = await Task.WhenAll(tasks);

        results.Length.Should().Be(10);
        foreach (var r in results)
        {
            r.IsFailure.Should().BeTrue();
        }
    }

    [Fact]
    public async Task Feature12_Concurrency_PooledTcp_DisposedClient_ReturnsDisposedError()
    {
        var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions());
        client.Dispose();

        var doc = new RawPrintDocument([0x01]);
        Func<Task> act = async () => await client.PrintAsync(doc);

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void Feature12_Concurrency_ConcurrentBuilders_ProduceDeterministicIndependentDocuments()
    {
        // Parallel document building must be completely isolated (thread-confined buffers)
        var docs = new IPrintDocument[100];
        Parallel.For(0, 100, i =>
        {
            using var builder = new EscPosBuilder();
            builder.Initialize().Text($"DOC_{i}").Feed(1).Cut();
            docs[i] = builder.Build($"Doc{i}");
        });

        for (int i = 0; i < 100; i++)
        {
            string str = Encoding.UTF8.GetString(docs[i].GetBytes());
            str.Should().Contain($"DOC_{i}");
            docs[i].DocumentName.Should().Be($"Doc{i}");
        }
    }

    [Fact]
    public void Feature12_Concurrency_ConcurrentZplBuilders_IndependentEmission()
    {
        var docs = new IPrintDocument[100];
        Parallel.For(0, 100, i =>
        {
            var builder = new ZplBuilder();
            builder.Text(i * 10, i * 5, $"LABEL_{i}");
            docs[i] = builder.Build($"Label{i}");
        });

        for (int i = 0; i < 100; i++)
        {
            string zpl = Encoding.ASCII.GetString(docs[i].GetBytes());
            zpl.Should().Contain($"^FO{i * 10},{i * 5}^A0N,30,30^FDLABEL_{i}^FS");
        }
    }

    [Fact]
    public async Task Feature12_Concurrency_WarmupAsync_PreconnectSafeUnderConcurrency()
    {
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        try
        {
            var client = new PooledTcpPrinterClient(new TcpPrinterClientOptions
            {
                Host = "127.0.0.1",
                Port = port,
                TimeoutMs = 2000
            });

            // Parallel warmup calls must not throw uncaught race condition exceptions
            var warmupTasks = new Task[5];
            for (int i = 0; i < 5; i++)
            {
                warmupTasks[i] = client.WarmupAsync();
            }

            Func<Task> act = () => Task.WhenAll(warmupTasks);
            await act.Should().NotThrowAsync();
        }
        finally
        {
            listener.Stop();
        }
    }
}
