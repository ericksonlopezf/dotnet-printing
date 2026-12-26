// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using EricksonLopez.Printing.EscPos;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Tests;

public sealed class EscPosPropertyTests
{
    private static readonly Random Rng = new(424242);

    [Fact]
    public void Property_Feed_ClampsLinesBetween1And255_ForAnyInteger()
    {
        // Law: For any integer N (negative, zero, or above 255), Feed(N) emits [0x1B, 0x64, clamp(N, 1, 255)]
        int[] testCases = [-1000, -50, -1, 0, 1, 2, 127, 254, 255, 256, 500, 10000];

        foreach (var lines in testCases)
        {
            using var builder = new EscPosBuilder(safeMode: false);
            var doc = builder.Feed(lines).Build();
            var bytes = doc.GetBytes();

            bytes.Length.Should().Be(3);
            bytes[0].Should().Be(0x1B);
            bytes[1].Should().Be(0x64);

            var expectedClamped = (byte)Math.Clamp(lines, 1, 255);
            bytes[2].Should().Be(expectedClamped);
        }

        // Fuzz across 100 random pseudo-random integers
        for (var i = 0; i < 100; i++)
        {
            var lines = Rng.Next(-10000, 10000);
            using var builder = new EscPosBuilder(safeMode: false);
            var doc = builder.Feed(lines).Build();
            var bytes = doc.GetBytes();

            bytes[2].Should().Be((byte)Math.Clamp(lines, 1, 255));
        }
    }

    [Theory]
    [InlineData(false, (byte)0x00)]
    [InlineData(true, (byte)0x01)]
    public void Property_Cut_AlwaysEmitsGsVOpcodeWithExactPartialFlag(bool partial, byte expectedFlag)
    {
        // Law: For any pre-existing buffer content, Cut(partial) always terminates with [0x1D, 0x56, flag]
        for (var i = 0; i < 20; i++)
        {
            using var builder = new EscPosBuilder(safeMode: false);
            builder.Initialize();
            if (i % 2 == 0)
            {
                builder.Text($"Item {i}");
            }

            if (i % 3 == 0)
            {
                builder.Feed(i + 1);
            }

            var doc = builder.Cut(partial).Build();
            var bytes = doc.GetBytes();

            bytes.Length.Should().BeGreaterThanOrEqualTo(3);
            bytes[^3].Should().Be(0x1D);
            bytes[^2].Should().Be(0x56);
            bytes[^1].Should().Be(expectedFlag);
        }
    }

    [Theory]
    [InlineData(EscPosAlignment.Left, (byte)0x00)]
    [InlineData(EscPosAlignment.Center, (byte)0x01)]
    [InlineData(EscPosAlignment.Right, (byte)0x02)]
    public void Property_Align_EmitsExactOpcode_ForAnyAlignmentVariant(EscPosAlignment alignment, byte expectedByte)
    {
        // Law: Align(A) always emits exactly [0x1B, 0x61, (byte)A]
        using var builder = new EscPosBuilder(safeMode: false);
        var doc = builder.Align(alignment).Build();
        var bytes = doc.GetBytes();

        bytes.Length.Should().Be(3);
        bytes[0].Should().Be(0x1B);
        bytes[1].Should().Be(0x61);
        bytes[2].Should().Be(expectedByte);
    }

    [Fact]
    public void Property_QrCode_PayloadLengthHeader_SatisfiesByteLengthPlusThree_ForRandomPayloads()
    {
        // Law: For any arbitrary payload string S where UTF-8 length N <= 7089,
        // the QR store data opcode has header [0x1D, 0x28, 0x6B, pL, pH, 0x31, 0x50, 0x30]
        // where pL + (pH * 256) == N + 3.
        for (var i = 0; i < 50; i++)
        {
            var length = Rng.Next(1, 300);
            var sb = new StringBuilder(length);
            for (var c = 0; c < length; c++)
            {
                sb.Append((char)Rng.Next(33, 126));
            }
            var payload = sb.ToString();
            var payloadByteLength = Encoding.UTF8.GetByteCount(payload);

            using var builder = new EscPosBuilder(safeMode: false);
            var doc = builder.QrCode(payload).Build();
            var bytes = doc.GetBytes();

            // Locate store data opcode: 0x1D, 0x28, 0x6B, pL, pH, 0x31, 0x50, 0x30
            var found = false;
            for (var idx = 0; idx < bytes.Length - 8; idx++)
            {
                if (bytes[idx] == 0x1D && bytes[idx + 1] == 0x28 && bytes[idx + 2] == 0x6B
                    && bytes[idx + 5] == 0x31 && bytes[idx + 6] == 0x50 && bytes[idx + 7] == 0x30)
                {
                    var pL = bytes[idx + 3];
                    var pH = bytes[idx + 4];
                    var totalLength = pL + (pH * 256);
                    totalLength.Should().Be(payloadByteLength + 3);
                    found = true;
                    break;
                }
            }

            found.Should().BeTrue("Store data command must be present with valid pL/pH encoding.");
        }
    }

    [Fact]
    public void Property_Build_IsStrictlyDeterministic_AcrossRepetitions()
    {
        // Law: Building from an identical sequence of commands produces byte-for-byte identical output
        for (var run = 0; run < 30; run++)
        {
            using var builder1 = new EscPosBuilder(safeMode: false);
            using var builder2 = new EscPosBuilder(safeMode: false);

            builder1.Initialize().Align(EscPosAlignment.Center).Text("Deterministic POS").Feed(2).Cut();
            builder2.Initialize().Align(EscPosAlignment.Center).Text("Deterministic POS").Feed(2).Cut();

            var bytes1 = builder1.Build().GetBytes();
            var bytes2 = builder2.Build().GetBytes();

            bytes1.Should().Equal(bytes2);
        }
    }

    [Fact]
    public void Property_Ean13_CheckDigit_SatisfiesGs1Modulo10Law_ForRandom12DigitStrings()
    {
        // Law: Any valid 13-digit EAN generated by BarcodeEan13 must satisfy GS1 checksum modulo 10:
        // (Sum(odd_digits) + 3 * Sum(even_digits) + check_digit) % 10 == 0
        for (var i = 0; i < 50; i++)
        {
            var sb = new StringBuilder(12);
            for (var d = 0; d < 12; d++)
            {
                sb.Append(Rng.Next(0, 10));
            }
            var digits12 = sb.ToString();

            using var builder = new EscPosBuilder(safeMode: false);
            var doc = builder.BarcodeEan13(digits12).Build();
            var bytes = doc.GetBytes();

            // Locate GS k 67 opcode
            var eanIndex = -1;
            for (var b = 0; b < bytes.Length - 15; b++)
            {
                if (bytes[b] == 0x1D && bytes[b + 1] == 0x6B && bytes[b + 2] == 67 && bytes[b + 3] == 13)
                {
                    eanIndex = b + 4;
                    break;
                }
            }

            eanIndex.Should().BeGreaterThan(-1);
            var ean13String = Encoding.ASCII.GetString(bytes, eanIndex, 13);
            ean13String.Length.Should().Be(13);
            ean13String.Should().StartWith(digits12);

            // Verify GS1 checksum invariant
            var sum = 0;
            for (var pos = 0; pos < 12; pos++)
            {
                var val = ean13String[pos] - '0';
                sum += (pos % 2 == 0) ? val : val * 3;
            }
            var checkDigit = ean13String[12] - '0';
            ((sum + checkDigit) % 10).Should().Be(0, "EAN-13 check digit must satisfy GS1 modulo 10 invariant.");
        }
    }
}
