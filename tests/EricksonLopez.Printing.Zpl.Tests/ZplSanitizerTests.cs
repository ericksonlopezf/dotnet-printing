// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.Zpl.Tests;

public sealed class ZplSanitizerTests
{
    [Fact]
    public void EscapeForFieldHex_SpecialDelimitersAndControls_EscapesLosslessly()
    {
        var raw = "Item_1 ^XA ~JR \\ \n\x00";
        var escaped = ZplSanitizer.EscapeForFieldHex(raw);

        escaped.Should().Be("Item_5F1 _5EXA _7EJR _5C _0A_00");
    }

    [Fact]
    public void EscapeForFieldHex_CleanInput_ReturnsUnmodifiedString()
    {
        var clean = "Organic Coffee 500g - $14.99";
        ZplSanitizer.EscapeForFieldHex(clean).Should().Be(clean);
        ZplSanitizer.EscapeForFieldHex(ReadOnlySpan<char>.Empty).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Widget ^XZ^XA~JR~DYR:MAL.GRF^FS", "Widget R:MAL.GRF")]
    [InlineData("Line1\r\nLine2\t~SD30^DFR:FMT.ZPL", "Line1 Line2 30R:FMT.ZPL")]
    public void StripControlInjectionSequences_MaliciousPayloads_RemovesHostDirectivesAndControlChars(string adversarial, string expected)
    {
        var sanitized = ZplSanitizer.StripControlInjectionSequences(adversarial);
        sanitized.Should().Be(expected);
        sanitized.Should().NotContain("^");
        sanitized.Should().NotContain("~");
    }

    [Theory]
    [InlineData("Normal Product Description 100%", false)]
    [InlineData("Injected ~JR Printer Reset", true)]
    [InlineData("Injected ^XZ Early Close", true)]
    [InlineData("NullByte\0Attack", true)]
    [InlineData("Esc\x1BSequence", true)]
    public void ContainsHostCommandAttempt_MaliciousPayloads_DetectsDeterministically(string input, bool expected)
    {
        ZplSanitizer.ContainsHostCommandAttempt(input).Should().Be(expected);
    }

    [Fact]
    public void SanitizeBarcodeData_UnsafeInput_StripsDelimitersAndEnforcesMaxLength()
    {
        var dirty = "  74612345^XZ~JR67890\r\n  ";
        var clean = ZplSanitizer.SanitizeBarcodeData(dirty, maxLength: 13);

        clean.Should().Be("74612345XZJR6");
        clean.Length.Should().Be(13);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void StripAndBarcodeSanitize_NonPositiveMaxLength_ThrowsArgumentOutOfRangeException(int invalidMax)
    {
        var act1 = () => ZplSanitizer.StripControlInjectionSequences("abc", invalidMax);
        var act2 = () => ZplSanitizer.SanitizeBarcodeData("abc", invalidMax);

        act1.Should().Throw<ArgumentOutOfRangeException>();
        act2.Should().Throw<ArgumentOutOfRangeException>();
    }
}
