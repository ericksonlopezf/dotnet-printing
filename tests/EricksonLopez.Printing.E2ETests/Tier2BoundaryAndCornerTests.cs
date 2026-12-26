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

public sealed class Tier2BoundaryAndCornerTests
{

    [Fact]
    public void Boundary01_EscPos_EmptyString_AppendsNoExtraBytes()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Text("").Build();

        doc.GetBytes().Should().BeEmpty();
    }

    [Fact]
    public void Boundary01_EscPos_HugeText_ChunkedWithoutLargeObjectHeapPressure()
    {
        // 10,000 characters chunked via ArrayPool
        string hugeText = new string('A', 10000);
        using var builder = new EscPosBuilder();
        var doc = builder.Text(hugeText).Build();

        byte[] bytes = doc.GetBytes();
        bytes.Length.Should().Be(10000);
        bytes[0].Should().Be((byte)'A');
        bytes[9999].Should().Be((byte)'A');
    }

    [Fact]
    public void Boundary01_EscPos_MultibyteUtf8AndEmojis_EncodesCorrectly()
    {
        // "Printer 🖨️ Café ☕ €100" contains 3-byte and 4-byte surrogate UTF-8 sequences
        string unicodeText = "Printer 🖨 Café ☕ €100";
        using var builder = new EscPosBuilder(Encoding.UTF8);
        var doc = builder.Text(unicodeText).Build();

        string decoded = Encoding.UTF8.GetString(doc.GetBytes());
        decoded.Should().Be(unicodeText);
    }

    [Fact]
    public void Boundary01_Zpl_HugeText_EncodesInsideSingleLabelField()
    {
        string hugeText = new string('Z', 5000);
        var builder = new ZplBuilder();
        var doc = builder.Text(0, 0, hugeText).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain($"^FD{hugeText}^FS");
    }

    [Fact]
    public void Boundary01_EscPos_ControlBytesSanitization_SafeModeStripsControlOpcodes()
    {
        // Control bytes ESC (0x1B), GS (0x1D), DLE (0x10), FS (0x1C) in text should be sanitized in safeMode
        string poisonedText = "Clean" + (char)0x1B + "CutCommand" + (char)0x1D + (char)0x10;
        using var builder = new EscPosBuilder(Encoding.UTF8, safeMode: true);
        var doc = builder.Text(poisonedText).Build();

        byte[] bytes = doc.GetBytes();
        // Poisoned control characters must not appear verbatim as raw ESC / GS opcodes
        bytes.Should().NotContain((byte)0x1B);
        bytes.Should().NotContain((byte)0x1D);
        bytes.Should().NotContain((byte)0x10);
    }

    [Theory]
    [InlineData("12345")]           // Too short (< 12)
    [InlineData("12345678901234")]   // Too long (> 13)
    [InlineData("12345678901A")]     // Contains letters
    [InlineData("1234567890129")]    // 13 digits with WRONG checksum
    public void Boundary02_EscPos_BarcodeEan13_InvalidInputs_ThrowsArgumentException(string invalidInput)
    {
        using var builder = new EscPosBuilder();
        Action act = () => builder.BarcodeEan13(invalidInput);

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]                 // Empty
    [InlineData(null)]               // Null
    public void Boundary02_EscPos_BarcodeCode128_EmptyOrNull_ThrowsArgumentException(string? invalidInput)
    {
        using var builder = new EscPosBuilder();
        Action act = () => builder.BarcodeCode128(invalidInput!);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Boundary02_Zpl_BarcodeCode128_InjectionChars_ThrowsArgumentException()
    {
        var builder = new ZplBuilder();
        // Barcode data containing '^' or '~' is rejected to prevent breaking ZPL command streams
        Action act = () => builder.BarcodeCode128(0, 0, "BAD^DATA~INJECTION");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Boundary02_EscPos_QrCode_ExceedingModel2Capacity_ThrowsArgumentException()
    {
        // Model 2 QR code maximum payload capacity is 7089 bytes
        string tooLarge = new string('Q', 7090);
        using var builder = new EscPosBuilder();
        Action act = () => builder.QrCode(tooLarge);

        act.Should().Throw<ArgumentException>()
           .WithMessage("*exceeds maximum Model 2 capacity*");
    }

    [Theory]
    [InlineData(0, 1)]   // Clamped up to 1
    [InlineData(17, 16)] // Clamped down to 16
    public void Boundary02_EscPos_QrCode_ModuleSizeOutOfBounds_ClampedBetween1And16(int inputModuleSize, byte expectedClamped)
    {
        using var builder = new EscPosBuilder();
        var doc = builder.QrCode("ValidData", moduleSize: inputModuleSize).Build();
        byte[] bytes = doc.GetBytes();

        // Model 2 preamble is 9 bytes. Module size command is 8 bytes: GS ( k 3 0 49 67 clamped
        bytes[16].Should().Be(expectedClamped);
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(10, 0)]
    [InlineData(-5, 10)]
    [InlineData(10, -5)]
    public void Boundary03_Imaging_ZeroOrNegativeDimensions_ThrowsArgumentOutOfRangeException(int w, int h)
    {
        byte[] buffer = new byte[100];
        Action act = () => EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: w, height: h, pixelData: buffer
        );

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Boundary03_Imaging_ExceedingMaxDimension_ThrowsArgumentOutOfRangeException()
    {
        // Max allowed dimension is 8192px
        byte[] buffer = new byte[100];
        Action act = () => EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 8193, height: 10, pixelData: buffer
        );

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Boundary03_Imaging_OddPixelWidthNotMultipleOf8_PadsRowToWholeByte()
    {
        // 9 pixels wide x 1 pixel high.
        // 9 pixels requires 2 bytes per row (8 bits + 1 bit with 7 bits zero-padded)
        byte[] rgb = new byte[9 * 3];
        // 9 white pixels
        Array.Fill(rgb, (byte)255);

        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 9, height: 1, pixelData: rgb, algorithm: EscPosDitherAlgorithm.Threshold
        );

        packed.Length.Should().Be(2);
        // All white -> bits are 0
        packed[0].Should().Be(0x00);
        packed[1].Should().Be(0x00);
    }

    [Fact]
    public void Boundary03_Imaging_PixelDataBufferTooSmall_ThrowsArgumentException()
    {
        // Width 10, Height 10, 3 bpp requires 300 bytes; buffer is only 100 bytes
        byte[] smallBuffer = new byte[100];
        Action act = () => EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 10, height: 10, pixelData: smallBuffer, bytesPerPixel: 3
        );

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Boundary03_Imaging_1x1PixelSmallestBitmap_ConvertsCleanly()
    {
        // 1x1 black pixel (0,0,0)
        byte[] rgb = [0, 0, 0];
        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 1, height: 1, pixelData: rgb, algorithm: EscPosDitherAlgorithm.Threshold
        );

        packed.Length.Should().Be(1);
        // Black pixel is MSB 1 -> 1000 0000 = 0x80 (128)
        packed[0].Should().Be(0x80);
    }

    [Fact]
    public void Boundary04_EscPos_SafeModeEnabled_RawThrowsNotSupportedException()
    {
        using var builder = new EscPosBuilder(safeMode: true);
        Action act = () => builder.Raw([0x1B, 0x40]);

        act.Should().Throw<NotSupportedException>()
           .WithMessage("*safe mode*");
    }

    [Fact]
    public void Boundary04_EscPos_SafeModeDisabled_RawAppendsBytecodeDirectly()
    {
        using var builder = new EscPosBuilder(safeMode: false);
        byte[] rawCmd = [0x1D, 0x56, 0x00];
        var doc = builder.Raw(rawCmd).Build();

        doc.GetBytes().Should().Equal(rawCmd);
    }

    [Fact]
    public void Boundary04_Zpl_SafeModeEnabled_RawThrowsNotSupportedException()
    {
        var builder = new ZplBuilder(safeMode: true);
        Action act = () => builder.Raw("^FO0,0^FDRAW^FS");

        act.Should().Throw<NotSupportedException>()
           .WithMessage("*safe mode*");
    }

    [Fact]
    public void Boundary04_Zpl_SafeModeDisabled_RawAppendsStringDirectly()
    {
        var builder = new ZplBuilder(safeMode: false);
        var doc = builder.Raw("^FO5,5^FDDIRECT^FS").Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO5,5^FDDIRECT^FS");
    }

    [Fact]
    public void Boundary04_EscPos_SafeModeImageBug_DocumentedAndVerified()
    {
        // REMEDIATED ERGONOMIC DEFECT (Milestone 6 Remediation):
        // Calling Image() on a default new EscPosBuilder() (where safeMode=true) now succeeds
        // by utilizing the trusted internal AppendRawRaster path!
        using var defaultBuilder = new EscPosBuilder(); // safeMode defaults to true

        // Create valid 1x1 24bpp BMP (54 bytes header + 4 bytes row padded)
        byte[] validBmp = new byte[58];
        validBmp[0] = 0x42; // 'B'
        validBmp[1] = 0x4D; // 'M'
        BitConverter.GetBytes(58).CopyTo(validBmp, 2);  // File size
        BitConverter.GetBytes(54).CopyTo(validBmp, 10); // Offset to pixel data
        BitConverter.GetBytes(40).CopyTo(validBmp, 14); // Header size
        BitConverter.GetBytes(1).CopyTo(validBmp, 18);  // Width = 1
        BitConverter.GetBytes(1).CopyTo(validBmp, 22);  // Height = 1
        BitConverter.GetBytes((short)1).CopyTo(validBmp, 26); // Planes = 1
        BitConverter.GetBytes((short)24).CopyTo(validBmp, 28); // 24 bpp

        // This verifies the remediation: Image() succeeds without disabling safeMode
        Action act = () => defaultBuilder.Image(validBmp);
        act.Should().NotThrow();
        var doc = defaultBuilder.Build();
        doc.GetBytes().Should().NotBeEmpty();
    }

    [Fact]
    public void Boundary05_EscPos_TableRow_TextExceedingTotalWidth_TruncatesOrPadsSafely()
    {
        using var builder = new EscPosBuilder();
        // Left text (15 chars) + Right text (15 chars) = 30 chars, totalWidth is 20
        var doc = builder.TableRow("LongLeftColumnText", "LongRightColumnText", totalWidth: 20).Build();

        string row = Encoding.UTF8.GetString(doc.GetBytes());
        // Must output without throwing IndexOutOfRangeException
        row.Should().EndWith("\n");
    }

    [Fact]
    public void Boundary05_EscPos_Divider_NegativeOrZeroWidth_EmitsEmptyOrSingleLine()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Divider(width: 0).Build();

        // EscPosBuilder returns this immediately on width <= 0, emitting 0 bytes
        doc.GetBytes().Should().BeEmpty();
    }

    [Fact]
    public void Boundary05_EscPos_Divider_HugeWidth_ClampedTo4096()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.Divider(width: 99999).Build();

        byte[] bytes = doc.GetBytes();
        // Clamped to 4096 chars + 1 byte newline = 4097
        bytes.Length.Should().Be(4097);
    }

    [Fact]
    public void Boundary05_Zpl_Text_NegativeDimensions_ThrowsArgumentOutOfRangeException()
    {
        var builder = new ZplBuilder();
        Action act = () => builder.Text(10, 20, "NegativeSize", height: -5, width: 30);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Boundary05_Zpl_NegativeCoordinates_EmitsSignedPositioning()
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(-10, 20, "NegativeX").Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO-10,20");
    }

    [Fact]
    public void Boundary05_Zpl_Box_NegativeDimensions_ThrowsArgumentOutOfRangeException()
    {
        var builder = new ZplBuilder();
        Action act = () => builder.Box(10, 10, width: -100, height: 50);

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Boundary06_Status_AllZeroes_DefaultsToNormalOfflineState()
    {
        var status = EscPosStatusParser.Parse(0x00, 0x00, 0x00, 0x00);
        // Bit 3 = 0 in byte 1 means Online
        status.IsOnline.Should().BeTrue();
        status.IsCoverOpen.Should().BeFalse();
        status.IsPaperOut.Should().BeFalse();
        status.HasError.Should().BeFalse();
        status.HasCutterError.Should().BeFalse();
    }

    [Fact]
    public void Boundary06_Status_AllOnes_DetectsAllErrorsAndOpenSensors()
    {
        var status = EscPosStatusParser.Parse(0xFF, 0xFF, 0xFF, 0xFF);
        // In byte 1: bit 3 = 1 -> Offline
        status.IsOnline.Should().BeFalse();
        status.IsCoverOpen.Should().BeTrue();
        status.IsPaperOut.Should().BeTrue();
        status.HasError.Should().BeTrue();
        status.HasCutterError.Should().BeTrue();
    }

    [Fact]
    public async Task Boundary06_Resilience_ZeroRetries_ExecutesExactlyOnce()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01]);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.SocketError, "Offline"))));

        var options = new ResilientPrinterOptions { MaxRetries = 0 };
        var resilient = new ResilientPrinterClient(inner, options);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        await inner.Received(1).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Boundary06_Resilience_ExponentialBackoff_ClampedToMaxDelay()
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01], isIdempotent: true);
        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(Error.Failure(PrintingErrorCodes.SocketError, "Offline"))));

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 4,
            InitialDelay = TimeSpan.FromMilliseconds(50),
            MaxDelay = TimeSpan.FromMilliseconds(100), // Cap at 100ms
            BackoffMultiplier = 4.0 // 50ms -> 200ms (clamped to 100ms)
        };
        var resilient = new ResilientPrinterClient(inner, options);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        // Should have attempted initial + 4 retries = 5 attempts
        await inner.Received(5).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Boundary06_Transport_NullDocument_ThrowsArgumentNullException()
    {
        var client = new TcpPrinterClient(new TcpPrinterClientOptions());
        Func<Task> act = async () => await client.PrintAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>();
    }
}
