// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.Zpl.Tests;

public sealed class AuditV2ZplRemediationTests
{
    [Theory]
    [InlineData('^')]
    [InlineData('~')]
    [InlineData('\n')]
    [InlineData(',')]
    public void SEC_ZPL_01_Text_InvalidCharFont_ThrowsArgumentOutOfRangeException(char maliciousFont)
    {
        var builder = new ZplBuilder(safeMode: true);

        var act = () => builder.Text(10, 10, "SafeText", font: maliciousFont);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("font");
    }

    [Fact]
    public void ZplBuilder_InvalidFontAndOrientationEnums_ThrowArgumentOutOfRangeException()
    {
        var builder = new ZplBuilder();

        var actFontEnum = () => builder.Text(10, 10, "Text", font: (ZplFont)999);
        var actTextOri = () => builder.Text(10, 10, "Text", orientation: (ZplOrientation)99);
        var actBc128Ori = () => builder.BarcodeCode128(10, 10, "123", orientation: (ZplOrientation)99);
        var actBc39Ori = () => builder.BarcodeCode39(10, 10, "123", orientation: (ZplOrientation)99);
        var actEanOri = () => builder.BarcodeEan13(10, 10, "123456789012", orientation: (ZplOrientation)99);
        var actQrOri = () => builder.QrCode(10, 10, "https://example.com", orientation: (ZplOrientation)99);
        var actQrEcc = () => builder.QrCode(10, 10, "https://example.com", 4, ZplOrientation.Normal, errorCorrection: 'X');

        actFontEnum.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("font");
        actTextOri.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orientation");
        actBc128Ori.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orientation");
        actBc39Ori.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orientation");
        actEanOri.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orientation");
        actQrOri.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("orientation");
        actQrEcc.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("errorCorrection");
    }

    [Fact]
    public void SEC_ZPL_02_TextAndQrCode_WithEmbeddedControls_HexEscapeAndSupportCustomQrEcc()
    {
        var doc = new ZplBuilder()
            .Text(10, 10, "Line1\r\nLine2\x7F")
            .QrCode(10, 80, "https://a.test?x=1\ny=2", magnification: 5, orientation: ZplOrientation.Normal, errorCorrection: 'H')
            .QrCode(10, 180, "PLAIN-QR", magnification: 3, orientation: ZplOrientation.Normal, errorCorrection: 'L')
            .Build("EscapedLabel", "IDEM-ZPL-1", isIdempotent: true);

        doc.DocumentName.Should().Be("EscapedLabel");
        doc.IdempotencyKey.Should().Be("IDEM-ZPL-1");
        doc.IsIdempotent.Should().BeTrue();

        var zpl = Encoding.UTF8.GetString(doc.GetMemory().Span);
        zpl.Should().Contain("^FH_^FDLine1_0D_0ALine2_7F^FS");
        zpl.Should().Contain("^FO10,80^BQN,2,5^FH_^FDHA,https://a.test?x=1_0Ay=2^FS");
        zpl.Should().Contain("^FO10,180^BQN,2,3^FDLA,PLAIN-QR^FS");
    }

    [Fact]
    public void ZplSanitizer_StripControlInjectionSequences_HandlesSurrogatesAndPrefixChangeDirectives()
    {
        // maxLength = 5 lands inside surrogate pair at index 4 -> truncates cleanly at 4
        var truncated = ZplSanitizer.StripControlInjectionSequences("AAAA\uD83E\uDDFE", maxLength: 5);
        truncated.Should().Be("AAAA");

        // maxLength = 6 fits the entire surrogate pair
        var full = ZplSanitizer.StripControlInjectionSequences("AAAA\uD83E\uDDFE", maxLength: 6);
        full.Should().Be("AAAA\uD83E\uDDFE");

        // Unpaired lone high and low surrogates are dropped cleanly
        var unpaired = ZplSanitizer.StripControlInjectionSequences("A\uD83EB\uDDFEC", maxLength: 32);
        unpaired.Should().Be("ABC");

        // Prefix-change directives (^CC+, ~CT+, ^CD;) strip both the directive and its delimiter argument char
        var strippedPrefix = ZplSanitizer.StripControlInjectionSequences("^CC+Hello~CT+World^CD;!", maxLength: 64);
        strippedPrefix.Should().Be("HelloWorld!");
    }

    [Theory]
    [InlineData("^CC+")]
    [InlineData("~CC+")]
    [InlineData("^CT+")]
    [InlineData("~CT+")]
    public void ZplSanitizer_ContainsHostCommandAttempt_DetectsPrefixChangeDirectives(string payload)
    {
        ZplSanitizer.ContainsHostCommandAttempt(payload).Should().BeTrue();
    }

    [Theory]
    [InlineData("ABCDEFGHIJKLM")]
    [InlineData("4006381333939")] // Invalid GS1 Modulo-10 check digit (expected 1)
    [InlineData("12345")]
    [InlineData("12345678901\n")]
    public void BarcodeEan13_And_BarcodesWithControlChars_ThrowArgumentException(string invalidEan)
    {
        var builder = new ZplBuilder();

        var act = () => builder.BarcodeEan13(10, 10, invalidEan);
        act.Should().Throw<ArgumentException>();

        var actCtrl128 = () => builder.BarcodeCode128(10, 10, "ABC\n123");
        var actDel128 = () => builder.BarcodeCode128(10, 10, "ABC\u007F123");
        actCtrl128.Should().Throw<ArgumentException>();
        actDel128.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task ZplPrintDocument_ConcurrentGetBytesGetMemoryAndWriteToAsync_AreIdenticalAndBomFree()
    {
        var doc = new ZplBuilder().Text(10, 10, "Concurrent-ZPL-Payload").Build();
        var tasks = new Task<byte[]>[64];

        for (var i = 0; i < tasks.Length; i++)
        {
            var idx = i;
            tasks[i] = Task.Run(async () =>
            {
                if (idx % 3 == 0)
                {
                    return doc.GetBytes();
                }

                if (idx % 3 == 1)
                {
                    return doc.GetMemory().ToArray();
                }

                using var ms = new MemoryStream();
                await doc.WriteToAsync(ms);
                return ms.ToArray();
            });
        }

        var results = await Task.WhenAll(tasks);
        results[0][0].Should().Be((byte)'^');
        foreach (var r in results)
        {
            r.Should().Equal(results[0]);
        }

        var builder = new ZplBuilder(safeMode: true);
        var actNullTrusted = () => builder.AppendTrustedGraphicField(null!);
        actNullTrusted.Should().Throw<ArgumentNullException>();

        // Exercise remaining ZplSanitizer edge branches: empty span, standalone '^'/'~' before non-letter, 2-letter custom directive, whitespace barcode
        ZplSanitizer.StripControlInjectionSequences(ReadOnlySpan<char>.Empty).Should().BeEmpty();
        ZplSanitizer.StripControlInjectionSequences("A ^9 ~! ^XYB").Should().Be("A 9 ! B");
        ZplSanitizer.StripControlInjectionSequences("A ^Q! B").Should().Be("A ! B");
        ZplSanitizer.SanitizeBarcodeData("   ").Should().BeEmpty();
    }

    [Fact]
    public void ZplBuilderAndSanitizer_FastPathIdentity_Boundaries_And_ExceptionMessages_AreExact()
    {
        // Fast-path single-string allocation in EscapeForFieldHex when no delimiter/control character is present (avoids StringBuilder allocation)
        var cleanSpan = "Clean-ASCII-Text-0123456789   ".AsSpan();
        _ = ZplSanitizer.EscapeForFieldHex(cleanSpan); // JIT warmup
        var allocBefore = GC.GetAllocatedBytesForCurrentThread();
        var cleanEscaped = ZplSanitizer.EscapeForFieldHex(cleanSpan);
        var allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        cleanEscaped.Should().Be("Clean-ASCII-Text-0123456789   ");
        allocDelta.Should().BeLessThanOrEqualTo(120);
        ZplSanitizer.EscapeForFieldHex("A\u007FB").Should().Be("A_7FB");
        ZplSanitizer.EscapeForFieldHex("A\u001FB").Should().Be("A_1FB");

        // StripControlInjectionSequences exact maxLength, leading newline, trailing '^', lone trailing high surrogate, and all 6 prefix directives
        ZplSanitizer.StripControlInjectionSequences("\nHelloWorld", maxLength: 5).Should().Be("Hello");
        ZplSanitizer.StripControlInjectionSequences("X^").Should().Be("X");
        ZplSanitizer.StripControlInjectionSequences("X\uD83D").Should().Be("X");
        ZplSanitizer.StripControlInjectionSequences("A\uD83D\uDE00B").Should().Be("A\uD83D\uDE00B");
        ZplSanitizer.StripControlInjectionSequences("^CC+1~CC+2^CT+3~CT+4^CD+5~CD+6~CC").Should().Be("123456");

        // ContainsHostCommandAttempt trailing '^' and SanitizeBarcodeData printable ASCII boundaries (0x20 space and 0x7D '}')
        ZplSanitizer.ContainsHostCommandAttempt("Trailing^").Should().BeFalse();
        ZplSanitizer.SanitizeBarcodeData("A }~^B", maxLength: 4).Should().Be("A }B");

        // ZplBuilder default IsIdempotent false, space allowed in BarcodeCode128, weighted EAN-13 check digit, and non-empty exception messages
        var b = new ZplBuilder();
        b.Build().IsIdempotent.Should().BeFalse();
        b.BarcodeCode128(10, 10, "CODE 128 SPACE").BarcodeEan13(10, 80, "2100000000005").Build().IsEmpty.Should().BeFalse();

        var actBadCharFont = () => b.Text(0, 0, "A", 30, 30, font: '^');
        var actBadEnumFont = () => b.Text(0, 0, "A", (ZplFont)999);
        var actBadOrient = () => b.Text(0, 0, "A", ZplFont.Font0, 30, 30, (ZplOrientation)999);
        var actBadEanLen = () => b.BarcodeEan13(0, 0, "123");
        var actBadEanChk = () => b.BarcodeEan13(0, 0, "2100000000009");
        var actBadEanCtrl = () => b.BarcodeEan13(0, 0, "21000000000\n");
        var actBadQrEcc = () => b.QrCode(0, 0, "Q", 4, ZplOrientation.Normal, 'Z');

        actBadCharFont.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*alphanumeric*");
        actBadEnumFont.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*font*");
        actBadOrient.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*orientation*");
        actBadEanLen.Should().Throw<ArgumentException>().WithMessage("*12 or 13*");
        actBadEanChk.Should().Throw<ArgumentException>().WithMessage("*check digit*");
        actBadEanCtrl.Should().Throw<ArgumentException>().WithMessage("*control*");
        actBadQrEcc.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*error correction*");
    }
}
