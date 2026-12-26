// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using EricksonLopez.Printing;
using EricksonLopez.Printing.EscPos;
using EricksonLopez.Printing.EscPos.Imaging;
using EricksonLopez.Printing.Zpl;
using EricksonLopez.Printing.Zpl.Imaging;
using EricksonLopez.Result;
using NSubstitute;
using Xunit;

namespace EricksonLopez.Printing.E2ETests;

public sealed class Tier3PairwiseCombinatorialTests
{

    [Theory]
    [InlineData(EscPosAlignment.Left, true, false, false, false)]
    [InlineData(EscPosAlignment.Center, false, true, true, false)]
    [InlineData(EscPosAlignment.Right, true, true, false, true)]
    [InlineData(EscPosAlignment.Center, true, false, true, true)]
    [InlineData(EscPosAlignment.Left, false, false, false, false)]
    public void Pairwise01_EscPos_AlignmentStyleCutMatrix_CompilesValidByteSequence(
        EscPosAlignment alignment, bool bold, bool underline, bool doubleSize, bool partialCut)
    {
        using var builder = new EscPosBuilder();
        builder.Initialize()
               .Align(alignment)
               .Bold(bold);

        if (underline)
        {
            builder.Underline(EscPosUnderline.SingleDot);
        }

        if (doubleSize)
        {
            builder.DoubleSize(true, true);
        }

        builder.Line($"MATRIX_{alignment}_{bold}_{underline}")
               .Cut(partialCut);

        var doc = builder.Build();
        byte[] bytes = doc.GetBytes();

        // Must start with ESC @
        bytes[0].Should().Be(0x1B);
        bytes[1].Should().Be(0x40);

        // Alignment opcode ESC a n
        bytes.Should().Contain([0x1B, 0x61, (byte)alignment]);

        // Cut opcode GS V m
        bytes.Should().Contain([0x1D, 0x56, (byte)(partialCut ? 1 : 0)]);
    }

    [Theory]
    [InlineData(0, 0, ZplOrientation.Normal, ZplFont.Font0, 30, 30)]
    [InlineData(100, 50, ZplOrientation.Rotated90, ZplFont.FontA, 20, 20)]
    [InlineData(250, 150, ZplOrientation.Inverted180, ZplFont.FontD, 45, 45)]
    [InlineData(400, 300, ZplOrientation.BottomUp270, ZplFont.FontH, 50, 50)]
    public void Pairwise02_Zpl_OrientationFontCoordinateMatrix_GeneratesCorrectField(
        int x, int y, ZplOrientation orientation, ZplFont font, int h, int w)
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(x, y, "FIELD_DATA", font, height: h, width: w, orientation: orientation).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        char fontChar = (char)font;
        char orientChar = (char)orientation;

        // Expect: ^FOx,y^A[fontChar][orientChar],h,w^FDFIELD_DATA^FS
        zpl.Should().Contain($"^FO{x},{y}^A{fontChar}{orientChar},{h},{w}^FDFIELD_DATA^FS");
    }

    [Theory]
    [InlineData("128", 40, true)]
    [InlineData("128", 80, false)]
    [InlineData("39", 50, true)]
    [InlineData("39", 90, false)]
    public void Pairwise03_EscPos_BarcodeCombinations_EmitsConfiguredDimensions(
        string type, int height, bool showHri)
    {
        using var builder = new EscPosBuilder();
        if (type == "128")
        {
            builder.BarcodeCode128("TEST-128", height: height, showHri: showHri);
        }
        else
        {
            builder.BarcodeCode39("TEST39", height: height, width: 2, showHri: showHri);
        }

        var doc = builder.Build();
        byte[] bytes = doc.GetBytes();

        // Height command: GS h [height]
        bytes.Should().Contain([0x1D, 0x68, (byte)height]);

        // HRI command: GS H [0 or 2]
        bytes.Should().Contain([0x1D, 0x48, (byte)(showHri ? 2 : 0)]);
    }

    [Theory]
    [InlineData(EscPosDitherAlgorithm.Threshold, 3)]
    [InlineData(EscPosDitherAlgorithm.Threshold, 4)]
    [InlineData(EscPosDitherAlgorithm.FloydSteinberg, 3)]
    [InlineData(EscPosDitherAlgorithm.FloydSteinberg, 4)]
    public void Pairwise04_Imaging_AlgorithmAndColorDepthMatrix_ProducesExactPackedBytes(
        EscPosDitherAlgorithm algorithm, int bytesPerPixel)
    {
        int width = 16;
        int height = 4;
        byte[] pixelData = new byte[width * height * bytesPerPixel];

        // Gradient luminance pattern
        for (int i = 0; i < width * height; i++)
        {
            byte val = (byte)((i * 17) % 256);
            pixelData[i * bytesPerPixel] = val;     // R
            pixelData[i * bytesPerPixel + 1] = val; // G
            pixelData[i * bytesPerPixel + 2] = val; // B
            if (bytesPerPixel == 4)
            {
                pixelData[i * bytesPerPixel + 3] = 255; // Alpha
            }
        }

        byte[] packed = EricksonLopez.Printing.EscPos.Imaging.MonochromeBitmapConverter.ConvertRgbToPacked1Bit(
            width: width, height: height, pixelData: pixelData, bytesPerPixel: bytesPerPixel, algorithm: algorithm
        );

        // 16 pixels wide = 2 bytes per row. 4 rows = 8 bytes total
        packed.Length.Should().Be(8);
    }

    [Theory]
    [InlineData(false, PrintingErrorCodes.SocketError, false, 3)]       // Offline always retried
    [InlineData(false, PrintingErrorCodes.TransmissionError, false, 1)] // Non-idempotent transmission drop ABORTS retry
    [InlineData(true, PrintingErrorCodes.TransmissionError, false, 3)]  // Idempotent doc ALLOWED to retry
    [InlineData(false, PrintingErrorCodes.TransmissionError, true, 3)]  // Config RetryOnTransmission ALLOWED to retry
    [InlineData(true, "Printer.Validation", false, 1)]                  // Validation error NEVER retried
    public async Task Pairwise05_Resilience_IdempotencyAndErrorMatrix_ExecutesExpectedAttempts(
        bool docIsIdempotent, string errorCode, bool retryOnTransmission, int expectedAttempts)
    {
        var inner = Substitute.For<IPrinterClient>();
        var doc = new RawPrintDocument([0x01], isIdempotent: docIsIdempotent);

        Error error = errorCode.Contains("Validation")
            ? Error.Validation(errorCode, "Validation failure")
            : Error.Failure(errorCode, "Hardware failure");

        inner.PrintAsync(doc, Arg.Any<CancellationToken>())
             .Returns(Task.FromResult(Result<bool>.Failure(error)));

        var options = new ResilientPrinterOptions
        {
            MaxRetries = 2, // Total attempts = 1 initial + 2 retries = 3
            InitialDelay = TimeSpan.FromMilliseconds(5),
            RetryOnTransmissionError = retryOnTransmission
        };
        var resilient = new ResilientPrinterClient(inner, options);

        var result = await resilient.PrintAsync(doc);

        result.IsFailure.Should().BeTrue();
        await inner.Received(expectedAttempts).PrintAsync(doc, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("SimpleText", "SimpleText", false)]
    [InlineData("Price^50", "Price_5E50", true)]
    [InlineData("Tilde~Code", "Tilde_7ECode", true)]
    [InlineData("Under_Score", "Under_Score", false)]
    [InlineData("Under_Score^1", "Under_5FScore_5E1", true)]
    [InlineData("All^~_Together", "All_5E_7E_5FTogether", true)]
    public void Pairwise06_Zpl_TextEscapingCombinations_EscapesCorrectly(
        string input, string expectedEscapedContent, bool expectHexPrefix)
    {
        var builder = new ZplBuilder();
        var doc = builder.Text(10, 10, input).Build();

        string zpl = Encoding.ASCII.GetString(doc.GetBytes());
        if (expectHexPrefix)
        {
            zpl.Should().Contain("^FH_");
        }
        zpl.Should().Contain(expectedEscapedContent);
    }
}
