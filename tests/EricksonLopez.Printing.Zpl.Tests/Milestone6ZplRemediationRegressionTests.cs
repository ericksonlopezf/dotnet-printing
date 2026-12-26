// Copyright © Erickson Lopez. MIT License.
using System;
using System.Text;
using AwesomeAssertions;
using EricksonLopez.Printing.Zpl;
using Xunit;

namespace EricksonLopez.Printing.Zpl.Tests;

public sealed class Milestone6ZplRemediationRegressionTests
{
    [Fact]
    public void ZplBuilder_LabelDimensions_EmitsPwAndLlCommands()
    {
        // Feature: ZplBuilder was missing LabelDimensions(width, length) emitting ^PW and ^LL.
        // Remediated: LabelDimensions(width, length) correctly formats and emits both commands.
        var builder = new ZplBuilder();
        builder.LabelDimensions(width: 800, length: 1200);

        var doc = builder.Build();
        var zpl = Encoding.UTF8.GetString(doc.GetBytes());

        zpl.Should().Contain("^PW800^LL1200");
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(-1, 100)]
    [InlineData(-500, 100)]
    public void ZplBuilder_LabelDimensions_InvalidWidth_ThrowsArgumentOutOfRangeException(int invalidWidth, int length)
    {
        var builder = new ZplBuilder();
        var act = () => builder.LabelDimensions(invalidWidth, length);
        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("width");
    }

    [Theory]
    [InlineData(100, 0)]
    [InlineData(100, -1)]
    [InlineData(100, -500)]
    public void ZplBuilder_LabelDimensions_InvalidLength_ThrowsArgumentOutOfRangeException(int width, int invalidLength)
    {
        var builder = new ZplBuilder();
        var act = () => builder.LabelDimensions(width, invalidLength);
        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("length");
    }

    [Fact]
    public void ZplBuilder_LabelDimensions_FluentChaining_ProducesValidZpl()
    {
        var builder = new ZplBuilder();
        builder
            .LabelDimensions(812, 1218)
            .Box(10, 10, 400, 200)
            .Text(20, 20, "Remediated Label");

        var doc = builder.Build();
        var zpl = Encoding.UTF8.GetString(doc.GetBytes());

        zpl.Should().StartWith("^XA");
        zpl.Should().Contain("^PW812^LL1218");
        zpl.Should().Contain("^FO10,10^GB400,200,2^FS");
        zpl.Should().Contain("^FDRemediated Label^FS");
        zpl.Should().EndWith("^XZ" + Environment.NewLine);
    }
}
