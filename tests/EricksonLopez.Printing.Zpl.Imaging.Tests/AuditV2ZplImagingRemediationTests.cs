// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Text;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.Zpl.Imaging.Tests;

public sealed class AuditV2ZplImagingRemediationTests
{
    [Fact]
    public void INV_ZPL_17_SafeModeBuilder_GraphicFieldAndImage_SucceedWithoutThrowingNotSupportedException()
    {
        var bmp = CreateBmpHeader(2, 2, 24, 40, 1, 0);
        var doc = new ZplBuilder(safeMode: true)
            .GraphicField(20, 30, 8, 1, [0xA5])
            .Image(20, 50, 8, 1, [0, 0, 255, 255, 0, 0, 255, 255], bytesPerPixel: 1)
            .Image(20, 70, bmp)
            .Build();

        var zpl = Encoding.UTF8.GetString(doc.GetBytes());
        zpl.Should().Contain("^FO20,30^GFA,1,1,1,A5^FS");
        zpl.Should().Contain("^FO20,50^GFA,1,1,1,CC^FS");
        zpl.Should().Contain("^FO20,70^GFA,2,2,1,");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ConvertBmpToPacked1Bit_NonRgbCompression_And_InvalidHeaderFields_ThrowExpectedExceptions(int compression)
    {
        var compressed = CreateBmpHeader(2, 2, 24, 40, 1, compression);
        var actCompressed = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(compressed);
        actCompressed.Should().Throw<NotSupportedException>().WithMessage("*compression*");

        var badHeader39 = CreateBmpHeader(2, 2, 24, 39, 1, 0);
        var badPlanes2 = CreateBmpHeader(2, 2, 24, 40, 2, 0);
        var valid40 = CreateBmpHeader(2, 2, 24, 40, 1, 0);

        var actH39 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(badHeader39);
        var actP2 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(badPlanes2);
        var actBadAlgBmp = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(valid40, (ZplDitherAlgorithm)99);
        var actBadAlgRgb = () => MonochromeBitmapConverter.ConvertRgbToPacked1Bit(8, 1, new byte[8], 1, (ZplDitherAlgorithm)99);

        actH39.Should().Throw<InvalidDataException>();
        actP2.Should().Throw<InvalidDataException>();
        actBadAlgBmp.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("algorithm");
        actBadAlgRgb.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("algorithm");
    }

    [Fact]
    public void ConvertRgbaToPacked1Bit_AlphaCompositing_And_FloydSteinbergPrecision_AreVerified()
    {
        byte[] rgba =
        [
            0, 0, 0, 0,
            0, 0, 0, 255,
            0, 0, 0, 128,
            0, 0, 0, 127
        ];

        var packed = MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(4, 1, rgba, ZplDitherAlgorithm.Threshold, threshold: 128);
        packed.Should().Equal([0x60]);

        var bmp32 = CreateBmpHeader(2, 1, 32, 40, 1, 0);
        bmp32[54] = 0; bmp32[55] = 0; bmp32[56] = 0; bmp32[57] = 0;
        bmp32[58] = 0; bmp32[59] = 0; bmp32[60] = 0; bmp32[61] = 255;

        var (_, _, withAlpha) = MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp32, ZplDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true);
        withAlpha.Should().Equal([0x40]);

        var bmp24 = CreateBmpHeader(1, 1, 24, 40, 1, 0);
        var (_, _, packed24) = MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp24, ZplDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true);
        packed24.Should().Equal([0x80]);

        // Isolated Floyd-Steinberg weight tests (7/16, 3/16, 5/16, 1/16) and BGR channel check
        byte[] iso3 = [255, 120, 255, 108, 255, 255];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(3, 2, iso3, 1, ZplDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x40, 0x00]);

        byte[] iso1 = [120, 203, 218, 122];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 2, iso1, 1, ZplDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x80, 0x00]);

        // Pure Red (R=255,G=0,B=0) vs Pure Blue (R=0,G=0,B=255) at threshold=50
        byte[] redRgb = [255, 0, 0];
        byte[] blueRgb = [0, 0, 255];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, redRgb, 3, ZplDitherAlgorithm.Threshold, threshold: 50).Should().Equal([0x00]);
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, blueRgb, 3, ZplDitherAlgorithm.Threshold, threshold: 50).Should().Equal([0x80]);
    }

    [Fact]
    public void ZplGraphicFieldConverter_ZplAsciiRleCompression_CompressesRunsTrailingFillsAndDuplicateRows()
    {
        // Row 0: 8 bytes all 0x00 => 16 '0' hex chars => ","
        // Row 1: 8 bytes all 0x00 => duplicate previous row => ":"
        // Row 2: 8 bytes all 0xFF => 16 'F' hex chars => "!"
        // Row 3: 0xAA, 0xAA, 0x00..0x00 => "AAAA000000000000" => 4 'A's ("JA") + 12 trailing '0's (",") => "JA,"
        byte[] raster = new byte[32];
        for (var i = 16; i < 24; i++)
        {
            raster[i] = 0xFF;
        }

        raster[24] = 0xAA;
        raster[25] = 0xAA;

        var compressed = ZplGraphicFieldConverter.BuildGraphicFieldCommand(10, 20, width: 64, height: 4, raster, useCompression: true);
        compressed.Should().StartWith("^FO10,20^GFA,32,32,8,,:!JA,");
        compressed.TrimEnd().Should().EndWith("^FS");

        // Large horizontal run >= 425 hex chars ('A' repeated 425 times + 'B'): 425 = 400 ('z') + 20 ('g') + 5 ('K') => "zgKA"
        var wideRowBytes = 213; // 426 hex chars per row
        var wideRaster = new byte[wideRowBytes];
        Array.Fill(wideRaster, (byte)0xAA);
        wideRaster[^1] = 0xAB; // 425 'A's followed by 1 'B'
        var wideCmd = ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, wideRowBytes * 8, 1, wideRaster, useCompression: true);
        wideCmd.Should().Contain(",zgKAB^FS");

        // Dimension overflow guard (> int.MaxValue / 2 bytes)
        var actOverflow = () => ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, 65536, 200000, [0x00], useCompression: false);
        actOverflow.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("height").WithMessage("*exceed*");

        // Exact 400 ('z') and exact 20 ('g') RLE boundary runs + exact threshold / BGR / bottom-up Floyd-Steinberg checks
        var row401 = new byte[201];
        Array.Fill(row401, (byte)0xAA);
        row401[^1] = 0xAB; // 401 'A's + 1 'B' => 400 ('z') + 1 ('G') = "zGAB"
        ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, 201 * 8, 1, row401, useCompression: true)
            .Should().Contain(",zGAB^FS");

        var row21 = new byte[11];
        Array.Fill(row21, (byte)0xAA);
        row21[^1] = 0xAB; // 21 'A's + 1 'B' => 20 ('g') + 1 ('G') = "gGAB"
        ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, 11 * 8, 1, row21, useCompression: true)
            .Should().Contain(",gGAB^FS");

        var row20Exact = new byte[10];
        Array.Fill(row20Exact, (byte)0xAA); // exact 20 'A's => remaining becomes 0 => "gA"
        ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, 80, 1, row20Exact, useCompression: true)
            .Should().Contain(",gA^FS");

        var row400Exact = new byte[200];
        Array.Fill(row400Exact, (byte)0xAA); // exact 400 'A's => remaining == 400 => "zA" (not "ygA")
        ZplGraphicFieldConverter.BuildGraphicFieldCommand(0, 0, 1600, 1, row400Exact, useCompression: true)
            .Should().Contain(",zA^FS");

        // Threshold BMP BGR channel order + blue weight 114 + multi-row y * widthInBytes indexing
        var redBmp = CreateBmpHeader(1, 1, 24, 40, 1, 0);
        redBmp[54] = 0; redBmp[55] = 0; redBmp[56] = 255; // BGR pure Red (lum = 76)
        var blueBmp = CreateBmpHeader(1, 1, 24, 40, 1, 0);
        blueBmp[54] = 255; blueBmp[55] = 0; blueBmp[56] = 0; // BGR pure Blue (lum = 29)
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(redBmp, ZplDitherAlgorithm.Threshold, threshold: 50).PackedRaster.Should().Equal([0x00]);
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(blueBmp, ZplDitherAlgorithm.Threshold, threshold: 50).PackedRaster.Should().Equal([0x80]);
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(blueBmp, ZplDitherAlgorithm.Threshold, threshold: 25).PackedRaster.Should().Equal([0x00]);

        var bmp1x3 = CreateBmpHeader(1, 3, 24, 40, 1, 0); // bottom-up 3 rows: row0(bottom)=black, row1(mid)=white, row2(top)=black
        bmp1x3[58] = 255; bmp1x3[59] = 255; bmp1x3[60] = 255;
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp1x3, ZplDitherAlgorithm.Threshold).PackedRaster.Should().Equal([0x80, 0x00, 0x80]);

        // Negative error (-119) 1/16 bottom-right Floyd-Steinberg test killing (error * 1) / 16 ==> error / 1
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 2, [136, 52, 37, 138], 1, ZplDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x40, 0x80]);

        // Floyd-Steinberg RGB vs BGR, threshold==oldPixel boundary, 1/16 diagonal kernel, bottom-up vs top-down, and error messages
        byte[] redRgb = [255, 0, 0];
        byte[] blueRgb = [0, 0, 255];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, redRgb, 3, ZplDitherAlgorithm.FloydSteinberg, threshold: 50).Should().Equal([0x00]);
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, blueRgb, 3, ZplDitherAlgorithm.FloydSteinberg, threshold: 50).Should().Equal([0x80]);

        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(redBmp, ZplDitherAlgorithm.FloydSteinberg, threshold: 50).PackedRaster.Should().Equal([0x00]);
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(blueBmp, ZplDitherAlgorithm.FloydSteinberg, threshold: 50).PackedRaster.Should().Equal([0x80]);

        // Exact oldPixel == threshold (128 < 128 is false => white 0x00; if mutated to <= => black 0x80!)
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, [128], 1, ZplDitherAlgorithm.FloydSteinberg, threshold: 128).Should().Equal([0x00]);

        // 1/16 bottom-right error propagation + pool clearing
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 2, [120, 203, 218, 122], 1, ZplDitherAlgorithm.FloydSteinberg).Should().Equal([0x80, 0x00]);
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 1, [130, 130], 1, ZplDitherAlgorithm.FloydSteinberg).Should().Equal([0x40]);
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(3, 2, [255, 120, 255, 110, 255, 255], 1, ZplDitherAlgorithm.FloydSteinberg).Should().Equal([0x40, 0x00]);

        // Bottom-up 1x2 BMP vs top-down
        var bottomUp1x2 = CreateBmpHeader(1, 2, 24, 40, 1, 0);
        bottomUp1x2[58] = 255; bottomUp1x2[59] = 255; bottomUp1x2[60] = 255;
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bottomUp1x2, ZplDitherAlgorithm.FloydSteinberg).PackedRaster.Should().Equal([0x00, 0x80]);

        // 32-bit default alpha false vs true
        var transparentBmp32 = CreateBmpHeader(1, 1, 32, 40, 1, 0);
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(transparentBmp32).PackedRaster.Should().Equal([0x80]);
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(transparentBmp32, ZplDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true).PackedRaster.Should().Equal([0x00]);

        var actDib = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(CreateBmpHeader(1, 1, 24, 12, 1, 0));
        var actPlanes = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(CreateBmpHeader(1, 1, 24, 40, 2, 0));
        var actAlgRgb = () => MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, [0], 1, (ZplDitherAlgorithm)99);
        var actAlgBmp = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(redBmp, (ZplDitherAlgorithm)99);
        actDib.Should().Throw<InvalidDataException>().WithMessage("*DIB*");
        actPlanes.Should().Throw<InvalidDataException>().WithMessage("*planes*");
        actAlgRgb.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*dithering*");
        actAlgBmp.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*dithering*");
    }

    [Fact]
    public void ConvertRgbToPacked1Bit_BlueChannelMultiByteWidthAndMultiRowDithering_ProducesExactPackedRaster()
    {
        // Pure Blue RGB [0, 0, 255] has luminance (255 * 114) / 1000 = 29 >= 25 (white 0x00, whereas B=0 gives 0 < 25 black 0x80)
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, [0, 0, 255], 3, ZplDitherAlgorithm.Threshold, threshold: 25)
            .Should().Equal([0x00]);

        // 16x2 Threshold raster (widthInBytes = 2, height = 2) with black pixel at (x = 9, y = 1) => byte index 2 + 1 = 3, bit 6 (0x40)
        var threshold16x2 = new byte[16 * 2];
        Array.Fill(threshold16x2, (byte)255);
        threshold16x2[16 + 9] = 0;
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(16, 2, threshold16x2, 1, ZplDitherAlgorithm.Threshold, threshold: 128)
            .Should().Equal([0x00, 0x00, 0x00, 0x40]);

        // 16x3 RGB Floyd-Steinberg raster (exact ArrayPool 16-element bucket, widthInBytes = 2, bytesPerPixel = 3)
        var fsRgb16x3 = new byte[16 * 3 * 3];
        Array.Fill(fsRgb16x3, (byte)255);
        var targetOffset = ((1 * 16) + 9) * 3;
        fsRgb16x3[targetOffset] = 0;
        fsRgb16x3[targetOffset + 1] = 0;
        fsRgb16x3[targetOffset + 2] = 0;
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(16, 3, fsRgb16x3, 3, ZplDitherAlgorithm.FloydSteinberg, threshold: 128)
            .Should().Equal([0x00, 0x00, 0x00, 0x40, 0x00, 0x00]);

        // 3x2 bottom-left (error * 3) / 16 weight precision (115 + (40 * 3) / 16 = 122 < 128 => black 0x80)
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(3, 2, [255, 40, 255, 115, 255, 255], 1, ZplDitherAlgorithm.FloydSteinberg, threshold: 128)
            .Should().Equal([0x40, 0x80]);

        // 2x3 multi-row error buffer clearing across row swaps
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 3, [120, 255, 255, 255, 255, 100], 1, ZplDitherAlgorithm.FloydSteinberg, threshold: 128)
            .Should().Equal([0x80, 0x00, 0x40]);
    }

    private static byte[] CreateBmpHeader(int width, int height, short bitsPerPixel, int headerSize, short planes, int compression)
    {
        var rowStride = (width * (bitsPerPixel / 8) + 3) & ~3;
        var total = 54 + (rowStride * Math.Abs(height));
        var bmp = new byte[total];
        bmp[0] = 0x42;
        bmp[1] = 0x4D;
        BitConverter.GetBytes(total).CopyTo(bmp, 2);
        BitConverter.GetBytes(54).CopyTo(bmp, 10);
        BitConverter.GetBytes(headerSize).CopyTo(bmp, 14);
        BitConverter.GetBytes(width).CopyTo(bmp, 18);
        BitConverter.GetBytes(height).CopyTo(bmp, 22);
        BitConverter.GetBytes(planes).CopyTo(bmp, 26);
        BitConverter.GetBytes(bitsPerPixel).CopyTo(bmp, 28);
        BitConverter.GetBytes(compression).CopyTo(bmp, 30);
        return bmp;
    }
}
