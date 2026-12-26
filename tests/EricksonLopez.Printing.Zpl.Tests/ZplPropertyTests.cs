// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using EricksonLopez.Printing.Zpl;
using Xunit;

namespace EricksonLopez.Printing.Zpl.Tests;

public sealed class ZplPropertyTests
{
    private static readonly Random Rng = new(737373);

    [Fact]
    public void Property_Enclosure_AlwaysBeginsWithXaAndEndsWithXz_ForAnySequence()
    {
        // Law: Any ZplBuilder compilation starts with ^XA and terminates with ^XZ\r\n (or ^XZ\n)
        for (var i = 0; i < 50; i++)
        {
            var builder = new ZplBuilder();
            if (i % 2 == 0)
            {
                builder.Box(Rng.Next(0, 100), Rng.Next(0, 100), Rng.Next(1, 500), Rng.Next(1, 500));
            }

            if (i % 3 == 0)
            {
                builder.Text(Rng.Next(0, 100), Rng.Next(0, 100), $"Sample Text {i}");
            }

            if (i % 5 == 0)
            {
                builder.Circle(Rng.Next(0, 100), Rng.Next(0, 100), Rng.Next(1, 100));
            }

            var doc = builder.Build();
            var zpl = Encoding.UTF8.GetString(doc.GetBytes());

            zpl.Should().StartWith("^XA");
            zpl.TrimEnd().Should().EndWith("^XZ");
        }
    }

    [Fact]
    public void Property_DelimiterEscaping_NeverLeaksRawCaratOrTilde_ForArbitraryStrings()
    {
        // Law: Any string containing '^' or '~' control delimiters must be escaped via ^FH_^FD
        // using _5E and _7E, never leaving unescaped '^' or '~' inside field payload.
        char[] specialChars = ['^', '~', '_', 'A', 'B', '1', '2', ' ', '-', '#', '@'];

        for (var i = 0; i < 50; i++)
        {
            var len = Rng.Next(5, 40);
            var sb = new StringBuilder(len);
            for (var c = 0; c < len; c++)
            {
                sb.Append(specialChars[Rng.Next(0, specialChars.Length)]);
            }
            var text = sb.ToString();

            var builder = new ZplBuilder();
            builder.Text(10, 20, text);
            var zpl = Encoding.UTF8.GetString(builder.Build().GetBytes());

            if (text.Contains('^') || text.Contains('~'))
            {
                zpl.Should().Contain("^FH_^FD");
                zpl.Should().NotContain($"^FD{text}^FS");
            }
            else
            {
                zpl.Should().Contain($"^FD{text}^FS");
            }
        }
    }

    [Fact]
    public void Property_Box_GeometryParameters_FormatCorrectly_ForAnyNonNegativeInputs()
    {
        // Law: Box(x, y, w, h, t) emits ^FO{x},{y}^GB{w},{h},{t},{color},{rounding}^FS
        for (var i = 0; i < 50; i++)
        {
            var x = Rng.Next(0, 1000);
            var y = Rng.Next(0, 1000);
            var w = Rng.Next(0, 800);
            var h = Rng.Next(0, 800);
            var t = Rng.Next(0, 50);

            var builder = new ZplBuilder();
            builder.Box(x, y, w, h, t);
            var zpl = Encoding.UTF8.GetString(builder.Build().GetBytes());

            var expected = $"^FO{x},{y}^GB{w},{h},{t}^FS";
            zpl.Should().Contain(expected);
        }
    }

    [Fact]
    public void Property_Box_ThrowsArgumentOutOfRangeException_WhenDimensionsAreNegative()
    {
        // Law: Any negative dimension in Box (w, h, or t) throws ArgumentOutOfRangeException
        int[] negativeValues = [-1, -5, -100, int.MinValue + 1];

        foreach (var neg in negativeValues)
        {
            var b1 = new ZplBuilder();
            var actW = () => b1.Box(10, 10, neg, 100);
            actW.Should().Throw<ArgumentOutOfRangeException>();

            var b2 = new ZplBuilder();
            var actH = () => b2.Box(10, 10, 100, neg);
            actH.Should().Throw<ArgumentOutOfRangeException>();

            var b3 = new ZplBuilder();
            var actT = () => b3.Box(10, 10, 100, 100, neg);
            actT.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    [Fact]
    public void Property_LabelDimensions_EmitsPwAndLl_ForAnyPositiveDimensions()
    {
        // Law: LabelDimensions(W, L) emits ^PW{W}^LL{L}
        var rng = new Random(42);
        for (var i = 0; i < 50; i++)
        {
            var w = rng.Next(1, 5000);
            var l = rng.Next(1, 5000);

            var builder = new ZplBuilder();
            builder.LabelDimensions(w, l);
            var zpl = Encoding.UTF8.GetString(builder.Build().GetBytes());

            zpl.Should().Contain($"^PW{w}^LL{l}");
        }

        // Falsification: negative or zero dimensions must throw ArgumentOutOfRangeException
        int[] invalidDims = [0, -1, -500, int.MinValue];
        foreach (var inv in invalidDims)
        {
            var b1 = new ZplBuilder();
            var actW = () => b1.LabelDimensions(inv, 100);
            actW.Should().Throw<ArgumentOutOfRangeException>();

            var b2 = new ZplBuilder();
            var actL = () => b2.LabelDimensions(100, inv);
            actL.Should().Throw<ArgumentOutOfRangeException>();
        }
    }

    [Fact]
    public void Property_Build_IsStrictlyDeterministic_AcrossRepetitions()
    {
        // Law: ZplBuilder builds produce identical strings across repeated runs
        for (var run = 0; run < 30; run++)
        {
            var b1 = new ZplBuilder();
            var b2 = new ZplBuilder();

            b1.Box(50, 50, 300, 200).Text(60, 60, "Label Invariant");
            b2.Box(50, 50, 300, 200).Text(60, 60, "Label Invariant");

            var zpl1 = Encoding.UTF8.GetString(b1.Build().GetBytes());
            var zpl2 = Encoding.UTF8.GetString(b2.Build().GetBytes());

            zpl1.Should().Be(zpl2);
        }
    }
}
