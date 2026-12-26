// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using EricksonLopez.Printing.EscPos;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Tests;

public sealed class Milestone6EscPosRemediationRegressionTests
{
    [Fact]
    public void EscPosBuilder_DoubleSize_DoubleWidth_EmitsBit4_0x10()
    {
        // Defect: DoubleSize previously emitted 0x20 (bit 5, which is 3x width in GS !).
        // Remediated: 2x width per Epson standard is bit 4 (0x10).
        using var builder = new EscPosBuilder(safeMode: false);
        builder.DoubleSize(doubleWidth: true, doubleHeight: false);
        var bytes = builder.Build().GetBytes();

        bytes.Should().Equal([0x1D, 0x21, 0x10]);
    }

    [Fact]
    public void EscPosBuilder_DoubleSize_DoubleHeight_EmitsBit0_0x01()
    {
        using var builder = new EscPosBuilder(safeMode: false);
        builder.DoubleSize(doubleWidth: false, doubleHeight: true);
        var bytes = builder.Build().GetBytes();

        bytes.Should().Equal([0x1D, 0x21, 0x01]);
    }

    [Fact]
    public void EscPosBuilder_DoubleSize_DoubleWidthAndHeight_Emits0x11()
    {
        // 2x width (0x10) | 2x height (0x01) = 0x11
        using var builder = new EscPosBuilder(safeMode: false);
        builder.DoubleSize(doubleWidth: true, doubleHeight: true);
        var bytes = builder.Build().GetBytes();

        bytes.Should().Equal([0x1D, 0x21, 0x11]);
    }

    [Fact]
    public void EscPosBuilder_DoubleSize_NormalSize_Emits0x00()
    {
        using var builder = new EscPosBuilder(safeMode: false);
        builder.DoubleSize(doubleWidth: false, doubleHeight: false);
        var bytes = builder.Build().GetBytes();

        bytes.Should().Equal([0x1D, 0x21, 0x00]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void EscPosBuilder_Divider_ZeroOrNegativeWidth_ReturnsEarlyWithoutWriting(int width)
    {
        using var builder = new EscPosBuilder();
        builder.Divider(width: width);
        var doc = builder.Build();

        doc.GetBytes().Should().BeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void EscPosBuilder_Divider_ZeroOrNegativeWidth_ThrowsObjectDisposedException_WhenDisposed(int width)
    {
        var builder = new EscPosBuilder();
        builder.Dispose();

        var act = () => builder.Divider(width: width);
        act.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void EscPosBuilder_TableRow_ThrowsObjectDisposedException_WhenDisposed()
    {
        var builder = new EscPosBuilder();
        builder.Dispose();

        var act = () => builder.TableRow("Item", "10.00");
        act.Should().Throw<ObjectDisposedException>();
    }
}
