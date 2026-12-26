// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using System.Text;

namespace EricksonLopez.Printing.Zpl.Imaging;

/// <summary>
/// Converts monochrome pixel buffers and bitmaps into Zebra ZPL II <c>^GF</c> (Graphic Field) hex command streams.
/// </summary>
public static class ZplGraphicFieldConverter
{
    /// <summary>
    /// Builds an uncompressed ZPL II <c>^GFA</c> command sequence from 1-bit packed monochrome raster data.
    /// </summary>
    /// <param name="x">The horizontal origin coordinate in dots.</param>
    /// <param name="y">The vertical origin coordinate in dots.</param>
    /// <param name="width">The image width in dots. Must be greater than zero.</param>
    /// <param name="height">The image height in dots. Must be greater than zero.</param>
    /// <param name="packedRaster">The 1-bit packed raster data where 1 represents a black dot and 0 represents white.</param>
    /// <returns>A formatted ZPL string representing the graphic field command sequence.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is less than or equal to zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="packedRaster"/> length is smaller than the required byte count for the specified dimensions.</exception>
    public static string BuildGraphicFieldCommand(
        int x,
        int y,
        int width,
        int height,
        ReadOnlySpan<byte> packedRaster)
        => BuildGraphicFieldCommand(x, y, width, height, packedRaster, useCompression: false);

    /// <summary>
    /// Builds a ZPL II <c>^GFA</c> command sequence from 1-bit packed monochrome raster data, with optional ZPL II ASCII RLE compression.
    /// </summary>
    /// <param name="x">The horizontal origin coordinate in dots.</param>
    /// <param name="y">The vertical origin coordinate in dots.</param>
    /// <param name="width">The image width in dots. Must be greater than zero.</param>
    /// <param name="height">The image height in dots. Must be greater than zero.</param>
    /// <param name="packedRaster">The 1-bit packed raster data where 1 represents a black dot and 0 represents white.</param>
    /// <param name="useCompression"><see langword="true"/> to apply ZPL II ASCII run-length encoding (<c>G..Y</c>, <c>g..z</c>, <c>,</c>, <c>!</c>, <c>:</c>); <see langword="false"/> for raw uppercase hexadecimal.</param>
    /// <returns>A formatted ZPL string representing the graphic field command sequence.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="width"/> or <paramref name="height"/> is less than or equal to zero.</exception>
    /// <exception cref="ArgumentException"><paramref name="packedRaster"/> length is smaller than the required byte count for the specified dimensions.</exception>
    public static string BuildGraphicFieldCommand(
        int x,
        int y,
        int width,
        int height,
        ReadOnlySpan<byte> packedRaster,
        bool useCompression)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Height must be positive.");
        }

        var rowBytes = (width + 7) / 8;
        var totalBytesLong = (long)rowBytes * height;
        if (totalBytesLong > int.MaxValue / 2)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Graphic field dimensions exceed maximum ZPL II hexadecimal payload capacity.");
        }

        var totalBytes = (int)totalBytesLong;
        if (packedRaster.Length < totalBytes)
        {
            throw new ArgumentException(
                $"Packed raster data length ({packedRaster.Length}) is smaller than required ({totalBytes}) for {width}x{height} image.",
                nameof(packedRaster));
        }

        var hex = Convert.ToHexString(packedRaster[..totalBytes]);
        var payload = useCompression ? CompressHexZplRle(hex.AsSpan(), rowBytes * 2, height) : hex;

        var sb = new StringBuilder(payload.Length + 64);
        sb.Append(CultureInfo.InvariantCulture, $"^FO{x},{y}");
        sb.Append(CultureInfo.InvariantCulture, $"^GFA,{totalBytes},{totalBytes},{rowBytes},{payload}");
        sb.AppendLine("^FS");

        return sb.ToString();
    }

    private static string CompressHexZplRle(ReadOnlySpan<char> hex, int rowHexLength, int height)
    {
        var sb = new StringBuilder(hex.Length);
        ReadOnlySpan<char> previousRow = default;

        for (var y = 0; y < height; y++)
        {
            var row = hex.Slice(y * rowHexLength, rowHexLength);
            if (!previousRow.IsEmpty && row.SequenceEqual(previousRow))
            {
                sb.Append(':');
                continue;
            }

            previousRow = row;
            CompressSingleHexRow(sb, row);
        }

        return sb.ToString();
    }

    private static void CompressSingleHexRow(StringBuilder sb, ReadOnlySpan<char> row)
    {
        var idx = 0;
        while (idx < row.Length)
        {
            var ch = row[idx];
            var run = 1;
            while (idx + run < row.Length && row[idx + run] == ch)
            {
                run++;
            }

            if (idx + run == row.Length && ch is '0' or 'F')
            {
                sb.Append(ch == '0' ? ',' : '!');
                break;
            }

            AppendRunCount(sb, run);
            sb.Append(ch);
            idx += run;
        }
    }

    private static void AppendRunCount(StringBuilder sb, int count)
    {
        if (count <= 1)
        {
            return;
        }

        var remaining = count;
        while (remaining >= 400)
        {
            sb.Append('z');
            remaining -= 400;
        }

        if (remaining >= 20)
        {
            var twenties = remaining / 20;
            sb.Append((char)('f' + twenties));
            remaining %= 20;
        }

        if (remaining > 0)
        {
            sb.Append((char)('F' + remaining));
        }
    }
}
