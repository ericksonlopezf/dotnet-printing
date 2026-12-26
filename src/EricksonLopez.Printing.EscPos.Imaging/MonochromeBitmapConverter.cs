// Copyright © Erickson Lopez. MIT License.
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;

namespace EricksonLopez.Printing.EscPos.Imaging;

/// <summary>
/// Provides conversion and dithering algorithms to transform pixel buffers and BMP images into 1-bit monochrome ESC/POS raster bit data.
/// </summary>
public static class MonochromeBitmapConverter
{
    /// <summary>
    /// Defines the default maximum allowable image dimension in pixels to prevent memory exhaustion.
    /// </summary>
    public const int MaxDimension = 8192;

    /// <summary>
    /// Converts raw RGB, RGBA (reserved alpha), or grayscale pixel data into packed 1-bit monochrome raster bytes for thermal printers.
    /// </summary>
    /// <remarks>
    /// In ESC/POS raster format, bit 1 represents a printed black dot and bit 0 represents white blank space.
    /// For 4-byte RGBA buffers requiring alpha compositing against thermal white paper, use <see cref="ConvertRgbaToPacked1Bit"/>.
    /// </remarks>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="pixelData">The raw pixel bytes in RGB, RGBA, or grayscale format.</param>
    /// <param name="bytesPerPixel">The number of bytes per pixel (1, 3, or 4). Defaults to 3.</param>
    /// <param name="algorithm">The dithering algorithm to apply. Defaults to <see cref="EscPosDitherAlgorithm.FloydSteinberg"/>.</param>
    /// <param name="threshold">The luminance threshold value between 0 and 255. Defaults to 128.</param>
    /// <param name="maxDimension">The maximum allowable pixel width or height. Defaults to <see cref="MaxDimension"/>.</param>
    /// <returns>A byte array containing packed 1-bit monochrome raster data.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is non-positive or exceeds <paramref name="maxDimension"/>, <paramref name="bytesPerPixel"/> is not 1, 3, or 4, or <paramref name="algorithm"/> is invalid.</exception>
    /// <exception cref="ArgumentException"><paramref name="pixelData"/> length is smaller than the required buffer size.</exception>
    public static byte[] ConvertRgbToPacked1Bit(
        int width,
        int height,
        ReadOnlySpan<byte> pixelData,
        int bytesPerPixel = 3,
        EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg,
        byte threshold = 128,
        int maxDimension = MaxDimension)
        => ConvertPixelBufferCore(width, height, pixelData, bytesPerPixel, algorithm, threshold, maxDimension, compositeAlpha: false);

    /// <summary>
    /// Converts 32-bit RGBA pixel data into packed 1-bit monochrome raster bytes after compositing straight alpha against thermal white (<c>255</c>).
    /// </summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="rgbaPixelData">The raw 4-bytes-per-pixel RGBA buffer.</param>
    /// <param name="algorithm">The dithering algorithm to apply. Defaults to <see cref="EscPosDitherAlgorithm.FloydSteinberg"/>.</param>
    /// <param name="threshold">The luminance threshold value between 0 and 255. Defaults to 128.</param>
    /// <param name="maxDimension">The maximum allowable pixel width or height. Defaults to <see cref="MaxDimension"/>.</param>
    /// <returns>A byte array containing packed 1-bit monochrome raster data.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/>, <paramref name="height"/>, or <paramref name="algorithm"/> is out of range.</exception>
    /// <exception cref="ArgumentException"><paramref name="rgbaPixelData"/> length is smaller than <c>width * height * 4</c>.</exception>
    public static byte[] ConvertRgbaToPacked1Bit(
        int width,
        int height,
        ReadOnlySpan<byte> rgbaPixelData,
        EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg,
        byte threshold = 128,
        int maxDimension = MaxDimension)
        => ConvertPixelBufferCore(width, height, rgbaPixelData, bytesPerPixel: 4, algorithm, threshold, maxDimension, compositeAlpha: true);

    private static byte[] ConvertPixelBufferCore(
        int width,
        int height,
        ReadOnlySpan<byte> pixelData,
        int bytesPerPixel,
        EscPosDitherAlgorithm algorithm,
        byte threshold,
        int maxDimension,
        bool compositeAlpha)
    {
        if (width <= 0 || width > maxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width and height must be positive and not exceed " + maxDimension + " pixels.");
        }

        if (height <= 0 || height > maxDimension)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Width and height must be positive and not exceed " + maxDimension + " pixels.");
        }

        if (bytesPerPixel is not (1 or 3 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(bytesPerPixel), "Supported bytesPerPixel values are 1, 3, or 4.");
        }

        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Invalid ESC/POS dithering algorithm.");
        }

        // Stryker disable once all : Checked overflow cannot occur in 64-bit integer space for bounded int dimensions
        var expectedMinLength = checked((long)width * height * bytesPerPixel);
        if (pixelData.Length < expectedMinLength)
        {
            throw new ArgumentException("Pixel data is smaller than required.", nameof(pixelData));
        }

        var widthInBytes = (width + 7) / 8;
        var output = new byte[widthInBytes * height];
        var rowStride = width * bytesPerPixel;

        if (algorithm == EscPosDitherAlgorithm.Threshold)
        {
            ApplyThresholdDither(pixelData, output, pixelOffset: 0, width, height, isTopDown: true, bytesPerPixel, rowStride, widthInBytes, threshold, isBgr: false, compositeAlpha);
            return output;
        }

        ApplyFloydSteinbergDither(pixelData, output, pixelOffset: 0, width, height, isTopDown: true, bytesPerPixel, rowStride, widthInBytes, threshold, isBgr: false, compositeAlpha);
        return output;
    }

    /// <summary>
    /// Parses an uncompressed Windows Bitmap (BMP) file (<c>BI_RGB</c>) and converts it to packed 1-bit monochrome raster bytes.
    /// </summary>
    /// <remarks>
    /// Supports uncompressed 24-bit BGR and 32-bit BGRA BMP image formats.
    /// </remarks>
    /// <param name="bmpBytes">The raw bytes of the BMP file.</param>
    /// <param name="algorithm">The dithering algorithm to apply. Defaults to <see cref="EscPosDitherAlgorithm.FloydSteinberg"/>.</param>
    /// <param name="threshold">The luminance threshold value between 0 and 255. Defaults to 128.</param>
    /// <param name="maxDimension">The maximum allowable pixel width or height. Defaults to <see cref="MaxDimension"/>.</param>
    /// <returns>A tuple containing the image width, height, and packed 1-bit monochrome raster byte array.</returns>
    /// <exception cref="ArgumentException"><paramref name="bmpBytes"/> is too small to contain a valid BMP header or lacks the 'BM' magic header.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not a defined <see cref="EscPosDitherAlgorithm"/> value.</exception>
    /// <exception cref="InvalidDataException">The BMP header contains invalid dimensions, planes, header size, or offsets.</exception>
    /// <exception cref="NotSupportedException">The BMP bit depth is not 24-bit or 32-bit, or uses non-RGB compression.</exception>
    public static (int Width, int Height, byte[] PackedRaster) ConvertBmpToPacked1Bit(
        ReadOnlySpan<byte> bmpBytes,
        EscPosDitherAlgorithm algorithm = EscPosDitherAlgorithm.FloydSteinberg,
        byte threshold = 128,
        int maxDimension = MaxDimension)
        => ConvertBmpToPacked1Bit(bmpBytes, algorithm, threshold, maxDimension, compositeAlphaOverWhite: false);

    /// <summary>
    /// Parses an uncompressed Windows Bitmap (BMP) file (<c>BI_RGB</c>) and converts it to packed 1-bit monochrome raster bytes with optional 32-bit alpha compositing over white.
    /// </summary>
    /// <param name="bmpBytes">The raw bytes of the BMP file.</param>
    /// <param name="algorithm">The dithering algorithm to apply.</param>
    /// <param name="threshold">The luminance threshold value between 0 and 255.</param>
    /// <param name="maxDimension">The maximum allowable pixel width or height.</param>
    /// <param name="compositeAlphaOverWhite"><see langword="true"/> to composite 32-bit BGRA alpha over white (<c>255</c>); <see langword="false"/> to ignore the 4th byte (<c>rgbReserved</c>).</param>
    /// <returns>A tuple containing the image width, height, and packed 1-bit monochrome raster byte array.</returns>
    /// <exception cref="ArgumentException"><paramref name="bmpBytes"/> is too small to contain a valid BMP header or lacks the 'BM' magic header.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="algorithm"/> is not a defined <see cref="EscPosDitherAlgorithm"/> value.</exception>
    /// <exception cref="InvalidDataException">The BMP header contains invalid dimensions, planes, header size, or offsets.</exception>
    /// <exception cref="NotSupportedException">The BMP bit depth is not 24-bit or 32-bit, or uses non-RGB compression.</exception>
    public static (int Width, int Height, byte[] PackedRaster) ConvertBmpToPacked1Bit(
        ReadOnlySpan<byte> bmpBytes,
        EscPosDitherAlgorithm algorithm,
        byte threshold,
        int maxDimension,
        bool compositeAlphaOverWhite)
    {
        if (!Enum.IsDefined(algorithm))
        {
            throw new ArgumentOutOfRangeException(nameof(algorithm), algorithm, "Invalid ESC/POS dithering algorithm.");
        }

        var header = ValidateBmpHeader(bmpBytes, maxDimension);
        var widthInBytes = (header.Width + 7) / 8;
        var output = new byte[widthInBytes * header.Height];
        var useAlpha = compositeAlphaOverWhite && header.BytesPerPixel == 4;

        if (algorithm == EscPosDitherAlgorithm.Threshold)
        {
            ApplyThresholdDither(bmpBytes, output, header.PixelOffset, header.Width, header.Height, header.IsTopDown, header.BytesPerPixel, header.RowStride, widthInBytes, threshold, isBgr: true, useAlpha);
        }
        else
        {
            ApplyFloydSteinbergDither(bmpBytes, output, header.PixelOffset, header.Width, header.Height, header.IsTopDown, header.BytesPerPixel, header.RowStride, widthInBytes, threshold, isBgr: true, useAlpha);
        }

        return (header.Width, header.Height, output);
    }

    /// <summary>
    /// Creates an ESC/POS raster bit image command (<c>GS v 0</c>) from packed monochrome raster data.
    /// </summary>
    /// <param name="width">The image width in pixels.</param>
    /// <param name="height">The image height in pixels.</param>
    /// <param name="packedRaster">The packed 1-bit raster data.</param>
    /// <param name="scale">The scaling factor mode (0 to 3). Defaults to 0.</param>
    /// <returns>A byte array containing the complete ESC/POS raster graphics command.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scale"/> exceeds 3, <paramref name="width"/> or <paramref name="height"/> is non-positive, or dimensions exceed 65535.</exception>
    /// <exception cref="ArgumentException"><paramref name="packedRaster"/> is smaller than the required packed byte size.</exception>
    public static byte[] BuildEscPosRasterCommand(
        int width,
        int height,
        ReadOnlySpan<byte> packedRaster,
        byte scale = 0)
    {
        if (scale > 3)
        {
            throw new ArgumentOutOfRangeException(nameof(scale), "Scale mode must be between 0 and 3.");
        }

        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }

        var widthInBytes = (width + 7) / 8;
        if (widthInBytes > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width exceeds max 16-bit raster limit.");
        }

        if (height > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height exceeds max 16-bit raster limit.");
        }

        var requiredBytes = (long)widthInBytes * height;
        if (packedRaster.Length < requiredBytes)
        {
            throw new ArgumentException("Packed raster data too small.", nameof(packedRaster));
        }

        var byteCount = (int)requiredBytes;
        var xL = (byte)(widthInBytes & 0xFF);
        // Stryker disable once Bitwise : widthInBytes is positive, so >> and >>> are bitwise equivalent
        var xH = (byte)((widthInBytes >> 8) & 0xFF);
        var yL = (byte)(height & 0xFF);
        // Stryker disable once Bitwise : height is positive, so >> and >>> are bitwise equivalent
        var yH = (byte)((height >> 8) & 0xFF);

        var header = new byte[] { 0x1D, 0x76, 0x30, scale, xL, xH, yL, yH };
        var result = new byte[header.Length + byteCount];
        header.CopyTo(result, 0);
        packedRaster[..byteCount].CopyTo(result.AsSpan(header.Length));
        return result;
    }

    private static int CalculateLuminance(ReadOnlySpan<byte> data, int offset, int bytesPerPixel, bool isBgr, bool compositeAlpha)
    {
        if (bytesPerPixel == 1)
        {
            return data[offset];
        }

        var c0 = data[offset];
        var g = data[offset + 1];
        var c2 = data[offset + 2];
        var r = isBgr ? c2 : c0;
        var b = isBgr ? c0 : c2;
        var lum = ((r * 299) + (g * 587) + (b * 114)) / 1000;

        if (compositeAlpha)
        {
            var alpha = data[offset + 3];
            return ((lum * alpha) + (255 * (255 - alpha))) / 255;
        }

        return lum;
    }

    private static void ApplyThresholdDither(
        ReadOnlySpan<byte> data,
        byte[] output,
        int pixelOffset,
        int width,
        int height,
        bool isTopDown,
        int bytesPerPixel,
        int rowStride,
        int widthInBytes,
        byte threshold,
        bool isBgr,
        bool compositeAlpha)
    {
        for (var y = 0; y < height; y++)
        {
            var srcY = isTopDown ? y : (height - 1 - y);
            var srcRowStart = pixelOffset + (srcY * rowStride);
            var rowByteOffset = y * widthInBytes;

            for (var x = 0; x < width; x++)
            {
                var pIndex = srcRowStart + (x * bytesPerPixel);
                var lum = CalculateLuminance(data, pIndex, bytesPerPixel, isBgr, compositeAlpha);
                if (lum < threshold)
                {
                    // Stryker disable once Assignment : Zero-initialized output byte has each bit index visited at most once, making |= and ^= identical
                    output[rowByteOffset + (x / 8)] |= (byte)(1 << (7 - (x % 8)));
                }
            }
        }
    }

    private static void ApplyFloydSteinbergDither(
        ReadOnlySpan<byte> data,
        byte[] output,
        int pixelOffset,
        int width,
        int height,
        bool isTopDown,
        int bytesPerPixel,
        int rowStride,
        int widthInBytes,
        byte threshold,
        bool isBgr,
        bool compositeAlpha)
    {
        var currentRowErrors = ArrayPool<int>.Shared.Rent(width);
        var nextRowErrors = ArrayPool<int>.Shared.Rent(width);
        Array.Clear(currentRowErrors, 0, width);
        Array.Clear(nextRowErrors, 0, width);

        try
        {
            for (var y = 0; y < height; y++)
            {
                var srcY = isTopDown ? y : (height - 1 - y);
                var srcRowStart = pixelOffset + (srcY * rowStride);
                var rowByteOffset = y * widthInBytes;

                for (var x = 0; x < width; x++)
                {
                    var pIndex = srcRowStart + (x * bytesPerPixel);
                    var lum = CalculateLuminance(data, pIndex, bytesPerPixel, isBgr, compositeAlpha);
                    var oldPixel = lum + currentRowErrors[x];
                    var newPixel = oldPixel < threshold ? 0 : 255;
                    var error = oldPixel - newPixel;

                    if (newPixel == 0)
                    {
                        // Stryker disable once Assignment : Zero-initialized output byte has each bit index visited at most once, making |= and ^= identical
                        output[rowByteOffset + (x / 8)] |= (byte)(1 << (7 - (x % 8)));
                    }

                    PropagateError(currentRowErrors, nextRowErrors, width, height, x, y, error);
                }

                (currentRowErrors, nextRowErrors) = (nextRowErrors, currentRowErrors);
                Array.Clear(nextRowErrors, 0, width);
            }
        }
        finally
        {
            // Stryker disable once Statement : Shared runtime pool return has no observable output effect
            ArrayPool<int>.Shared.Return(currentRowErrors);
            // Stryker disable once Statement : Shared runtime pool return has no observable output effect
            ArrayPool<int>.Shared.Return(nextRowErrors);
        }
    }

    private static void PropagateError(int[] currentRowErrors, int[] nextRowErrors, int width, int height, int x, int y, int error)
    {
        if (x + 1 < width)
        {
            currentRowErrors[x + 1] += (error * 7) / 16;
        }

        // Stryker disable once Equality,Boolean : Last-row skip optimization; nextRowErrors is never read after y == height - 1
        if (y + 1 < height)
        {
            if (x - 1 >= 0)
            {
                nextRowErrors[x - 1] += (error * 3) / 16;
            }

            nextRowErrors[x] += (error * 5) / 16;
            if (x + 1 < width)
            {
                nextRowErrors[x + 1] += (error * 1) / 16;
            }
        }
    }

    private readonly record struct BmpHeaderInfo(
        int PixelOffset,
        int Width,
        int Height,
        bool IsTopDown,
        int BytesPerPixel,
        int RowStride);

    private static BmpHeaderInfo ValidateBmpHeader(ReadOnlySpan<byte> bmpBytes, int maxDimension)
    {
        if (bmpBytes.Length < 54)
        {
            throw new ArgumentException("Invalid BMP data: header is too small.", nameof(bmpBytes));
        }

        if (bmpBytes[0] != 0x42 || bmpBytes[1] != 0x4D)
        {
            throw new ArgumentException("Invalid BMP data: missing 'BM' magic header.", nameof(bmpBytes));
        }

        var pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(bmpBytes.Slice(10, 4));
        var headerSize = BinaryPrimitives.ReadInt32LittleEndian(bmpBytes.Slice(14, 4));
        var width = BinaryPrimitives.ReadInt32LittleEndian(bmpBytes.Slice(18, 4));
        var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(bmpBytes.Slice(22, 4));
        var planes = BinaryPrimitives.ReadInt16LittleEndian(bmpBytes.Slice(26, 2));
        var bitsPerPixel = BinaryPrimitives.ReadInt16LittleEndian(bmpBytes.Slice(28, 2));
        var compression = BinaryPrimitives.ReadInt32LittleEndian(bmpBytes.Slice(30, 4));

        if (rawHeight == int.MinValue)
        {
            throw new InvalidDataException("Invalid BMP raw height: int.MinValue is not supported.");
        }

        if (pixelOffset < 54 || pixelOffset >= bmpBytes.Length)
        {
            throw new InvalidDataException($"Invalid BMP pixel offset: {pixelOffset}.");
        }

        if (headerSize < 40)
        {
            throw new InvalidDataException($"Unsupported BMP DIB header size: {headerSize}. Must be at least 40 bytes.");
        }

        if (planes != 1)
        {
            throw new InvalidDataException($"Invalid BMP color planes: {planes}. Must be 1.");
        }

        if (width <= 0 || width > maxDimension)
        {
            throw new InvalidDataException($"Unsupported BMP width: {width}. Must be between 1 and {maxDimension}.");
        }

        var height = Math.Abs(rawHeight);
        if (height == 0 || height > maxDimension)
        {
            throw new InvalidDataException($"Unsupported BMP height: {height}. Must be between 1 and {maxDimension}.");
        }

        if (bitsPerPixel is not (24 or 32))
        {
            throw new NotSupportedException($"Only 24-bit and 32-bit BMPs are supported. Found: {bitsPerPixel}-bit.");
        }

        if (compression != 0)
        {
            throw new NotSupportedException($"Unsupported BMP compression mode: {compression}. Only uncompressed BI_RGB (0) is supported.");
        }

        var bytesPerPixel = bitsPerPixel / 8;
        var rowStride = (width * bytesPerPixel + 3) & ~3;
        // Stryker disable once all : Checked overflow cannot occur in 64-bit integer space for bounded int dimensions
        var requiredDataSize = checked((long)pixelOffset + ((long)height * rowStride));
        if (bmpBytes.Length < requiredDataSize)
        {
            throw new InvalidDataException($"BMP payload length ({bmpBytes.Length}) is smaller than required image data ({requiredDataSize}).");
        }

        // Stryker disable once Equality : rawHeight cannot be 0 due to prior validation, making rawHeight <= 0 mathematically equivalent to rawHeight < 0
        return new BmpHeaderInfo(pixelOffset, width, height, rawHeight < 0, bytesPerPixel, rowStride);
    }
}
