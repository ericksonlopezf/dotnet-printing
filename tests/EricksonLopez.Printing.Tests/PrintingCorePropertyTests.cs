// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing;
using Xunit;

namespace EricksonLopez.Printing.Tests;

public sealed class PrintingCorePropertyTests
{
    private static readonly Random Rng = new(919191);

    [Fact]
    public void Property_RawPrintDocument_GetMemory_IsZeroCopyProjection_ForAnyByteArray()
    {
        // Law: For any byte array B, GetMemory().Span.SequenceEqual(B) is true,
        // and GetBytes() returns B.
        for (var i = 0; i < 50; i++)
        {
            var len = Rng.Next(0, 1024);
            var buffer = new byte[len];
            Rng.NextBytes(buffer);

            var doc = new RawPrintDocument(buffer, $"Doc_{i}");

            doc.GetBytes().Should().BeSameAs(buffer);
            doc.GetMemory().Length.Should().Be(len);
            doc.GetMemory().Span.SequenceEqual(buffer).Should().BeTrue();
        }
    }

    [Fact]
    public void Property_RawPrintDocument_IsEmpty_EquivalenceLaw()
    {
        // Law: For any byte array B, doc.IsEmpty == (B.Length == 0)
        for (var len = 0; len < 50; len++)
        {
            var buffer = new byte[len];
            var doc = new RawPrintDocument(buffer);

            doc.IsEmpty.Should().Be(len == 0);
        }
    }

    [Fact]
    public async Task Property_RawPrintDocument_WriteToAsync_StreamsByteForByte_IntoAnyDestinationStream()
    {
        // Law: For any payload B, WriteToAsync copies exactly B into destination stream
        for (var i = 0; i < 30; i++)
        {
            var len = Rng.Next(1, 2048);
            var buffer = new byte[len];
            Rng.NextBytes(buffer);

            var doc = new RawPrintDocument(buffer);
            using var ms = new MemoryStream();

            await doc.WriteToAsync(ms);

            ms.ToArray().Should().Equal(buffer);
        }
    }

    [Theory]
    [InlineData("POS-001", true)]
    [InlineData("POS-002", false)]
    [InlineData(null, true)]
    [InlineData(null, false)]
    public void Property_RawPrintDocument_IdempotencyMetadata_PreservedVerbatim(string? key, bool isIdempotent)
    {
        // Law: IdempotencyKey and IsIdempotent are preserved unconditionally
        var buffer = new byte[] { 0x1B, 0x40 };
        var doc = new RawPrintDocument(buffer, "Receipt", key, isIdempotent);

        doc.IdempotencyKey.Should().Be(key);
        doc.IsIdempotent.Should().Be(isIdempotent);
    }
}
