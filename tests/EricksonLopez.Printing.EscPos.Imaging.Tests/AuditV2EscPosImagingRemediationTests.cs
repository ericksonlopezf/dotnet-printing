// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Imaging.Tests;

public sealed class AuditV2EscPosImagingRemediationTests
{
    [Theory]
    [InlineData(1)] // BI_RLE8
    [InlineData(2)] // BI_RLE4
    [InlineData(3)] // BI_BITFIELDS
    public void ConvertBmpToPacked1Bit_NonRgbCompression_ThrowsNotSupportedException(int compression)
    {
        var bmp = CreateBmpHeader(width: 2, height: 2, bitsPerPixel: 32, headerSize: 40, planes: 1, compression: compression);

        var act = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp);

        act.Should().Throw<NotSupportedException>().WithMessage("*compression*");
    }

    [Fact]
    public void ConvertBmpToPacked1Bit_InvalidHeaderSizeOrPlanesOrAlgorithm_ThrowsExpectedExceptions()
    {
        var badHeader39 = CreateBmpHeader(width: 2, height: 2, bitsPerPixel: 24, headerSize: 39, planes: 1, compression: 0);
        var validHeader40 = CreateBmpHeader(width: 2, height: 2, bitsPerPixel: 24, headerSize: 40, planes: 1, compression: 0);
        var badPlanes0 = CreateBmpHeader(width: 2, height: 2, bitsPerPixel: 24, headerSize: 40, planes: 0, compression: 0);
        var badPlanes2 = CreateBmpHeader(width: 2, height: 2, bitsPerPixel: 24, headerSize: 40, planes: 2, compression: 0);

        var actHeader39 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(badHeader39);
        var actHeader40 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(validHeader40);
        var actPlanes0 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(badPlanes0);
        var actPlanes2 = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(badPlanes2);
        var actBadAlg = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(validHeader40, (EscPosDitherAlgorithm)99);

        actHeader39.Should().Throw<InvalidDataException>().WithMessage("*header size: 39*");
        actHeader40.Should().NotThrow();
        actPlanes0.Should().Throw<InvalidDataException>().WithMessage("*planes: 0*");
        actPlanes2.Should().Throw<InvalidDataException>().WithMessage("*planes: 2*");
        actBadAlg.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("algorithm");
    }

    [Fact]
    public void ConvertRgbToPacked1Bit_InvalidAlgorithmEnum_ThrowsArgumentOutOfRangeException()
    {
        var act = () => MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: 8,
            height: 1,
            pixelData: new byte[8],
            bytesPerPixel: 1,
            algorithm: (EscPosDitherAlgorithm)99);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("algorithm");
    }

    [Fact]
    public void ConvertRgbaToPacked1Bit_And_32BitBmpAlphaCompositing_CompositeOverThermalWhiteExactBoundaries()
    {
        // 4 RGBA pixels:
        // transparent black (0,0,0,0) => white (255 >= 128 => bit 0)
        // opaque black (0,0,0,255) => black (0 < 128 => bit 1)
        // semi-transparent black (0,0,0,128) => (0 + 255*127)/255 = 127 < 128 => bit 1
        // semi-transparent black (0,0,0,127) => (0 + 255*128)/255 = 128 >= 128 => bit 0
        byte[] rgba =
        [
            0, 0, 0, 0,
            0, 0, 0, 255,
            0, 0, 0, 128,
            0, 0, 0, 127
        ];

        var packed = MonochromeBitmapConverter.ConvertRgbaToPacked1Bit(4, 1, rgba, EscPosDitherAlgorithm.Threshold, threshold: 128);
        // Bits 7..4: 0, 1, 1, 0 => 0b0110_0000 = 0x60
        packed.Should().Equal([0x60]);

        // 32-bit BGRA BMP with compositeAlphaOverWhite = true vs false
        var bmp32 = CreateBmpHeader(2, 1, bitsPerPixel: 32, headerSize: 40, planes: 1, compression: 0);
        // Pixel 0: transparent black B=0,G=0,R=0,A=0; Pixel 1: opaque black B=0,G=0,R=0,A=255
        bmp32[54] = 0; bmp32[55] = 0; bmp32[56] = 0; bmp32[57] = 0;
        bmp32[58] = 0; bmp32[59] = 0; bmp32[60] = 0; bmp32[61] = 255;

        var (_, _, withoutAlpha) = MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp32, EscPosDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: false);
        var (_, _, withAlpha) = MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp32, EscPosDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true);

        withoutAlpha.Should().Equal([0xC0]); // Both pixels treated as black when alpha ignored
        withAlpha.Should().Equal([0x40]);    // Pixel 0 composites to white, Pixel 1 black

        // 24-bit BMP with compositeAlphaOverWhite = true must NOT read a 4th byte as alpha
        var bmp24 = CreateBmpHeader(1, 1, bitsPerPixel: 24, headerSize: 40, planes: 1, compression: 0);
        bmp24[54] = 0; bmp24[55] = 0; bmp24[56] = 0; bmp24[57] = 0; // pad byte = 0
        var (_, _, packed24) = MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bmp24, EscPosDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true);
        packed24.Should().Equal([0x80]);
    }

    [Fact]
    public void FloydSteinberg_Analytical3x2Matrix_KillsAllFourDiffusionWeightsAndPoolReuse()
    {
        // 3x2 image specifically chosen so each of the 4 Floyd-Steinberg weights (7/16, 3/16, 5/16, 1/16) uniquely determines a pixel's bit:
        // Row 0: [255, 0, 100] ->
        //   (0,0)=255 >= 128 => white(0), err = 0
        //   (1,0)=0 < 128 => black(1), err = 0 - 0? No! Use (1,0)=120 < 128 => black(1), err = +120!
        //   Diffusion from (1,0) with err = +120:
        //     right (2,0): + (120*7)/16 = +52 => 78 + 52 = 130 >= 128 (flips from black 78 to white 130!)
        //     bottom-left (0,1): + (120*3)/16 = +22 => 108 + 22 = 130 >= 128 (flips from black 108 to white 130!)
        //     bottom (1,1): + (120*5)/16 = +37 => 93 + 37 = 130 >= 128 (flips from black 93 to white 130!)
        //     bottom-right (2,1): + (120*1)/16 = +7 => 122 + 7 = 129 >= 128 (flips from black 122 to white 129!)
        //   Note at (2,0): oldPixel = 130 => white(0), err = 130 - 255 = -125:
        //     diffuses to (1,1): (-125*3)/16 = -23 => (1,1) becomes 130 - 23 = 107;
        //     diffuses to (2,1): (-125*5)/16 = -39 => (2,1) becomes 129 - 39 = 90.
        //   Row 1:
        //     (0,1): 130 >= 128 => white(0), err = -125 -> right (1,1): (-125*7)/16 = -54 => 107 - 54 = 53 < 128 => black(1), err = +53
        //     (1,1): 53 -> right (2,1): (+53*7)/16 = +23 => 90 + 23 = 113 < 128 => black(1).
        // Let's also test an isolated 3x2 where (2,0)=255 (err=0) and (0,1)=255 (err=0) so each weight is isolated cleanly!
        // Isolated test 1 (3/16 bottom-left): Row0=[255, 120, 255], Row1=[108, 255, 255]
        //   (1,0)=120 => black(1), err=+120 -> (2,0)=255+52=307 => white(0), err=+52 -> (1,1)=255+9=264, (2,1)=255+16=271
        //   (0,1)=108 + (120*3)/16 = 108 + 22 = 130 >= 128 => white(0)! (If 3/16 is 2/16 => 108+15=123 < 128 => black(1)!)
        byte[] iso3 = [255, 120, 255, 108, 255, 255];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(3, 2, iso3, 1, EscPosDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x40, 0x00]);

        // Isolated test 2 (1/16 bottom-right): Row0=[120, 255, 255], Row1=[255, 122, 255]
        //   (0,0)=120 => black(1), err=+120 -> (1,0)=255+52=307 => white(0), err=+52 -> (0,1)=255+37+9=301 => white(0), err=+46
        //   At (1,1): initial 122 + (120*1)/16 (+7) + (52*5)/16 (+16) + (46*7)/16 (+20) = 165 >= 128.
        //   Better: use (1,0)=203 so 203+52=255 (err=0!) and (0,1)=218 so 218+37=255 (err=0!)!
        //   WHOA: With Row0=[120, 203], Row1=[218, 122]:
        //     (0,0)=120 => black(1), err=+120!
        //     (1,0)=203 + (120*7)/16 (52) = 255 => white(0), err = 255 - 255 = 0!!
        //     (0,1)=218 + (120*5)/16 (37) = 255 => white(0), err = 255 - 255 = 0!!
        //     (1,1)=122 + (120*1)/16 (7)  = 129 >= 128 => white(0)!! (If 1/16 is mutated to 0 or -7 => 122 < 128 => black(1)!)
        byte[] iso1 = [120, 203, 218, 122];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 2, iso1, 1, EscPosDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x80, 0x00]);

        // Back-to-back call with pure light gray 130 verifies rented ArrayPool row buffers are cleared cleanly
        byte[] light = [130, 130];
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(2, 1, light, 1, EscPosDitherAlgorithm.FloydSteinberg)
            .Should().Equal([0x40]);
    }

    [Fact]
    public void BuildEscPosRasterCommand_WhenPackedRasterHasTrailingBytes_TruncatesToExactDimensions()
    {
        var cmd = MonochromeBitmapConverter.BuildEscPosRasterCommand(width: 8, height: 2, packedRaster: [0xAA, 0x55, 0xFF, 0xFF]);

        cmd.Length.Should().Be(10); // 8-byte header + 2 raster bytes
        cmd[8].Should().Be(0xAA);
        cmd[9].Should().Be(0x55);

        // Distinguish RGB vs BGR channel ordering in Floyd-Steinberg, default alpha false vs true, bottom-up vs top-down Floyd-Steinberg, and exception messages
        byte[] redRgb = [255, 0, 0];   // lum = 76 >= 50 => white (0x00)
        byte[] blueRgb = [0, 0, 255];  // lum = 29 < 50  => black (0x80)
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, redRgb, 3, EscPosDitherAlgorithm.FloydSteinberg, threshold: 50).Should().Equal([0x00]);
        MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, blueRgb, 3, EscPosDitherAlgorithm.FloydSteinberg, threshold: 50).Should().Equal([0x80]);

        var redBmp = CreateBmpHeader(1, 1, 24, 40, 1, 0);
        redBmp[54] = 0; redBmp[55] = 0; redBmp[56] = 255; // BGR for pure Red
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(redBmp, EscPosDitherAlgorithm.FloydSteinberg, threshold: 50).PackedRaster.Should().Equal([0x00]);

        var transparentBmp32 = CreateBmpHeader(1, 1, 32, 40, 1, 0); // (0,0,0,0)
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(transparentBmp32).PackedRaster.Should().Equal([0x80]); // legacy default compositeAlphaOverWhite: false
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(transparentBmp32, EscPosDitherAlgorithm.Threshold, 128, 8192, compositeAlphaOverWhite: true).PackedRaster.Should().Equal([0x00]);

        // Bottom-up 1x2 BMP (height = +2): file row 0 is bottom (black 0), file row 1 is top (white 255) => output row 0 = 0x00, row 1 = 0x80
        var bottomUp1x2 = CreateBmpHeader(1, 2, 24, 40, 1, 0);
        bottomUp1x2[58] = 255; bottomUp1x2[59] = 255; bottomUp1x2[60] = 255;
        MonochromeBitmapConverter.ConvertBmpToPacked1Bit(bottomUp1x2, EscPosDitherAlgorithm.FloydSteinberg).PackedRaster.Should().Equal([0x00, 0x80]);

        var actAlgRgb = () => MonochromeBitmapConverter.ConvertRgbToPacked1Bit(1, 1, [0, 0, 0], 3, (EscPosDitherAlgorithm)99);
        var actAlgBmp = () => MonochromeBitmapConverter.ConvertBmpToPacked1Bit(redBmp, (EscPosDitherAlgorithm)99);
        actAlgRgb.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*dithering*");
        actAlgBmp.Should().Throw<ArgumentOutOfRangeException>().WithMessage("*dithering*");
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
