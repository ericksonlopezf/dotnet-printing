// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Tests;

public sealed class AuditV2EscPosRemediationTests
{
    [Fact]
    public void EscPosBuilder_InvalidEnumValues_ThrowArgumentOutOfRangeException()
    {
        using var builder = new EscPosBuilder();

        var actAlign = () => builder.Align((EscPosAlignment)99);
        var actUnderline = () => builder.Underline((EscPosUnderline)99);
        var actQr = () => builder.QrCode("https://example.com", errorCorrection: (EscPosQrErrorCorrection)99);

        actAlign.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("alignment");
        actUnderline.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("underline");
        actQr.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("errorCorrection");
    }

    [Fact]
    public void EscPosBuilder_BarcodeEan13_WithUtf16TextEncoding_StillEmitsSingleByteAsciiDigits()
    {
        using var builder = new EscPosBuilder(Encoding.Unicode);
        var doc = builder.BarcodeEan13("4006381333931").Build();
        var bytes = doc.GetBytes();

        // Expected: GS w (3) + GS H (3) + GS h (3) + GS k 67 13 (4) + 13 ASCII digits = 26 bytes
        bytes.Length.Should().Be(26);
        Encoding.ASCII.GetString(bytes, 13, 13).Should().Be("4006381333931");
    }

    [Fact]
    public void EscPosBuilder_Text_SurrogateStraddling4096ChunkBoundary_And_TrailingLoneSurrogate_HandledLosslessly()
    {
        // High surrogate at index 4095, low surrogate at index 4096, plus second chunk > 4096 chars
        var payload = new string('A', 4095) + "\uD83E\uDDFE" + new string('B', 5000);
        using var builder = new EscPosBuilder();
        var doc = builder.Text(payload).Build();

        var expected = Encoding.UTF8.GetBytes(payload);
        doc.GetBytes().Should().Equal(expected);

        // Trailing lone high surrogate forces encoder flush=true on final chunk to emit UTF-8 replacement EF BF BD
        var loneSurrogate = "ABC\uD83E";
        using var builder2 = new EscPosBuilder();
        var doc2 = builder2.Text(loneSurrogate).Build();
        doc2.GetBytes().Should().Equal(Encoding.UTF8.GetBytes(loneSurrogate));
    }

    [Fact]
    public void EscPosBuilder_SelectCodePage_CutWithFeed_OpenCashDrawerOverload_And_IdempotentBuild_EmitExactOpcodes()
    {
        using var builder = new EscPosBuilder();
        var doc = builder
            .SelectCodePage(16)
            .OpenCashDrawer(pin: 1, onTime: 0x20, offTime: 0x80)
            .CutWithFeed(feedDots: 24, partial: true)
            .CutWithFeed(feedDots: 12, partial: false)
            .Build("FiscalTicket", "KEY-42", isIdempotent: true);

        doc.DocumentName.Should().Be("FiscalTicket");
        doc.IdempotencyKey.Should().Be("KEY-42");
        doc.IsIdempotent.Should().BeTrue();
        doc.GetBytes().Should().Equal(
        [
            0x1B, 0x74, 16,
            0x1B, 0x70, 0x01, 0x20, 0x80,
            0x1D, 0x56, 66, 24,
            0x1D, 0x56, 65, 12
        ]);

        var actPin = () => builder.OpenCashDrawer(pin: 2, onTime: 10, offTime: 20);
        actPin.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("pin");

        builder.Dispose();
        var actDisposedCodePage = () => builder.SelectCodePage(0);
        var actDisposedDrawer = () => builder.OpenCashDrawer(0, 10, 20);
        var actDisposedCutFeed = () => builder.CutWithFeed(10);
        var actDisposedBuild = () => builder.Build("D", "K", true);

        actDisposedCodePage.Should().Throw<ObjectDisposedException>();
        actDisposedDrawer.Should().Throw<ObjectDisposedException>();
        actDisposedCutFeed.Should().Throw<ObjectDisposedException>();
        actDisposedBuild.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void EscPosBuilder_BarcodeCode128_WithCodeSetAndWidth_FormatsAndValidatesCorrectly()
    {
        using var builder = new EscPosBuilder();
        var doc = builder.BarcodeCode128("AB{12", height: 80, width: 3, showHri: false, codeSet: 'B').Build();
        var bytes = doc.GetBytes();

        // Preamble: GS w 3 (1D 77 03), GS H 0 (1D 48 00), GS h 80 (1D 68 50), GS k 73 8 "{BAB{{12"
        bytes[..13].Should().Equal([0x1D, 0x77, 0x03, 0x1D, 0x48, 0x00, 0x1D, 0x68, 80, 0x1D, 0x6B, 0x49, 8]);
        Encoding.ASCII.GetString(bytes, 13, 8).Should().Be("{BAB{{12");

        // Already prefixed with {C is not double-prefixed
        using var builderPrefixed = new EscPosBuilder();
        var prefixedBytes = builderPrefixed.BarcodeCode128("{C1234", height: 50, width: 2, showHri: true, codeSet: 'C').Build().GetBytes();
        Encoding.ASCII.GetString(prefixedBytes, 13, 6).Should().Be("{C1234");

        using var builderSetA = new EscPosBuilder();
        var setABytes = builderSetA.BarcodeCode128("ABC", height: 50, width: 2, showHri: true, codeSet: 'A').Build().GetBytes();
        Encoding.ASCII.GetString(setABytes, 13, 5).Should().Be("{AABC");

        var actInvalidSet = () => builder.BarcodeCode128("123", 60, 2, true, codeSet: 'Z');
        actInvalidSet.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("codeSet");

        var actEmpty = () => builder.BarcodeCode128(" ", 60, 2);
        actEmpty.Should().Throw<ArgumentException>();

        var actTooLong = () => builder.BarcodeCode128(new string('1', 254), 60, 2, true, codeSet: 'B'); // "{B" + 254 = 256 > 255
        actTooLong.Should().Throw<ArgumentException>().WithParameterName("data");

        // Exact 255 encoded bytes ("{B" + 253 = 255) succeeds
        using var builderMax = new EscPosBuilder();
        builderMax.BarcodeCode128(new string('1', 253), 60, 2, true, codeSet: 'B').Build().GetBytes().Length.Should().Be(13 + 255);

        builderMax.Dispose();
        var actDisposed = () => builderMax.BarcodeCode128("123", 60, 2);
        actDisposed.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void EscPosBuilder_QrCode_Over256Bytes_EncodesLittleEndianLengthHighByteCorrectly()
    {
        var payload = new string('Q', 300); // length = 303 = 0x012F => pL = 0x2F, pH = 0x01
        using var builder = new EscPosBuilder();
        var bytes = builder.QrCode(payload).Build().GetBytes();

        // Model2 (9) + Size (8) + ECC (8) = offset 25 for Store Data header [1D 28 6B pL pH 31 50 30]
        bytes[25].Should().Be(0x1D);
        bytes[26].Should().Be(0x28);
        bytes[27].Should().Be(0x6B);
        bytes[28].Should().Be(0x2F);
        bytes[29].Should().Be(0x01);
    }

    [Fact]
    public void EscPosBuilder_PoolCaps_DisposedGuards_DefaultIdempotency_And_ExceptionMessages_AreExact()
    {
        EscPosBuilder.StreamManager.Settings.MaximumSmallPoolFreeBytes.Should().Be(16 * 1024 * 1024);
        EscPosBuilder.StreamManager.Settings.MaximumLargePoolFreeBytes.Should().Be(32 * 1024 * 1024);

        using var b = new EscPosBuilder(safeMode: false);
        b.Build().IsIdempotent.Should().BeFalse();

        var actNullRaster = () => b.AppendRawRaster(null!);
        actNullRaster.Should().Throw<ArgumentNullException>();

        var actAlign = () => b.Align((EscPosAlignment)99);
        actAlign.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*alignment*");

        var actUnderline = () => b.Underline((EscPosUnderline)99);
        actUnderline.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*underline*");

        var actSubset = () => b.BarcodeCode128("123", 60, 2, true, 'Z');
        actSubset.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*subset*");

        var actTooLong128 = () => b.BarcodeCode128(new string('1', 254), 60, 2, true, 'B');
        actTooLong128.Should().Throw<ArgumentException>().WithMessage("*255*");

        var actPin = () => b.OpenCashDrawer(pin: 2, onTime: 25, offTime: 250);
        actPin.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*pin*");

        var actQrEcc = () => b.QrCode("https://pos.local", 4, (EscPosQrErrorCorrection)0);
        actQrEcc.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*QR*");

        b.Dispose();
        var dCodePage = () => b.SelectCodePage(0);
        var dRaw = () => b.Raw([0x00]);
        var dDivider = () => b.Divider();
        var dCode128 = () => b.BarcodeCode128("123", 60, 2, true, 'B');
        var dCutFeed = () => b.CutWithFeed();
        dCodePage.Should().Throw<ObjectDisposedException>();
        dRaw.Should().Throw<ObjectDisposedException>();
        dDivider.Should().Throw<ObjectDisposedException>();
        dCode128.Should().Throw<ObjectDisposedException>();
        dCutFeed.Should().Throw<ObjectDisposedException>();
    }
}
