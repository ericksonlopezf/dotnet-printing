// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Imaging.Tests;

public sealed class Milestone6ImagingRemediationRegressionTests
{
    private static byte[] CreateSampleBmp(int width = 8, int height = 8)
    {
        // 24bpp BMP creation
        int rowBytes = (width * 3 + 3) & ~3;
        int imageSize = rowBytes * height;
        int fileSize = 54 + imageSize;

        byte[] bmp = new byte[fileSize];
        bmp[0] = 0x42; // 'B'
        bmp[1] = 0x4D; // 'M'
        BitConverter.GetBytes(fileSize).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(40).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes((short)1).CopyTo(bmp, 26);
        BitConverter.GetBytes((short)24).CopyTo(bmp, 28);
        BitConverter.GetBytes(imageSize).CopyTo(bmp, 34);

        for (int i = 54; i < fileSize; i++)
        {
            bmp[i] = (byte)(i % 256);
        }

        return bmp;
    }

    [Fact]
    public void EscPosBuilder_DefaultConstructor_SafeModeTrue_ImageExtension_SucceedsWithoutDisablingSafeMode()
    {
        // Defect: new EscPosBuilder() defaults to safeMode = true. Calling builder.Image(bmp)
        // previously called builder.Raw() which threw NotSupportedException.
        // Remediated: Image() now routes through trusted internal AppendRawRaster, succeeding with safeMode = true.
        using var builder = new EscPosBuilder(); // safeMode defaults to true

        var bmpBytes = CreateSampleBmp(16, 16);

        var act = () => builder.Image(bmpBytes);
        act.Should().NotThrow();

        var doc = builder.Build();
        doc.GetBytes().Should().NotBeEmpty();
    }

    [Fact]
    public void EscPosBuilder_DefaultConstructor_SafeModeTrue_RasterImageExtension_SucceedsWithoutDisablingSafeMode()
    {
        using var builder = new EscPosBuilder(); // safeMode defaults to true

        byte[] rasterData = [0xAA, 0x55, 0xAA, 0x55];

        var act = () => builder.RasterImage(16, 2, rasterData);
        act.Should().NotThrow();

        var doc = builder.Build();
        doc.GetBytes().Should().NotBeEmpty();
    }

    [Fact]
    public void EscPosBuilder_SafeModeTrue_DirectRawCall_StillThrowsNotSupportedException()
    {
        // Security verification: safeMode protection is preserved for untrusted direct caller raw bytes.
        using var builder = new EscPosBuilder();

        var act = () => builder.Raw(new byte[] { 0x1B, 0x70 });
        act.Should().Throw<NotSupportedException>().WithMessage("*safe mode*");
    }
}
