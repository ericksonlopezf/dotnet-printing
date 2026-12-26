// Copyright © Erickson Lopez. MIT License.
using System;
using AwesomeAssertions;
using Xunit;

namespace EricksonLopez.Printing.EscPos.Status.Tests;

public sealed class AuditV2EscPosStatusRemediationTests
{
    [Theory]
    [InlineData(0x12, true)]
    [InlineData(0x16, true)]
    [InlineData(0x7E, true)]
    [InlineData(0x00, false)]
    [InlineData(0xFF, false)]
    [InlineData(0x13, false)] // Bit 0 must be 0
    [InlineData(0x10, false)] // Bit 1 must be 1
    [InlineData(0x02, false)] // Bit 4 must be 1
    [InlineData(0x92, false)] // Bit 7 must be 0
    public void IsValidStatusByte_VerifiesFixedEpsonFramingMask(byte candidate, bool expected)
    {
        EscPosStatusParser.IsValidStatusByte(candidate).Should().Be(expected);
    }

    [Theory]
    [InlineData(0x00, 0x12, 0x12, 0x12)]
    [InlineData(0x12, 0x00, 0x12, 0x12)]
    [InlineData(0x12, 0x12, 0x00, 0x12)]
    [InlineData(0x12, 0x12, 0x12, 0x00)]
    [InlineData(0xFF, 0xFF, 0xFF, 0xFF)]
    public void TryParse_RejectsUnframedOrDeadSocketBytesOnEveryPosition(byte b1, byte b2, byte b3, byte b4)
    {
        var ok = EscPosStatusParser.TryParse(b1, b2, b3, b4, out var status);

        ok.Should().BeFalse();
        status.Should().BeNull();
    }

    [Fact]
    public void TryParse_ValidStatusFrames_DecodesHealthyAndAllErrorAndSensorFlagsExhaustively()
    {
        EscPosStatusParser.TryParse(0x12, 0x12, 0x12, 0x12, out var healthy).Should().BeTrue();
        healthy.Should().NotBeNull();
        healthy!.IsOnline.Should().BeTrue();
        healthy.HasError.Should().BeFalse();
        healthy.HasRecoverableError.Should().BeFalse();
        healthy.HasAutoRecoverableError.Should().BeFalse();
        healthy.HasUnrecoverableError.Should().BeFalse();
        healthy.HasCutterError.Should().BeFalse();

        // Recoverable mechanical error (bit 2 = 0x04 on byte 3)
        EscPosStatusParser.TryParse(0x12, 0x12, 0x16, 0x12, out var recov).Should().BeTrue();
        recov!.HasRecoverableError.Should().BeTrue();
        recov.HasError.Should().BeTrue();
        recov.IsOnline.Should().BeFalse();

        // Auto-recoverable / printhead overheat error (bit 6 = 0x40 on byte 3)
        EscPosStatusParser.TryParse(0x12, 0x12, 0x52, 0x12, out var autoRecov).Should().BeTrue();
        autoRecov!.HasAutoRecoverableError.Should().BeTrue();
        autoRecov.HasError.Should().BeTrue();
        autoRecov.IsOnline.Should().BeFalse();

        // Unrecoverable error (bit 5 = 0x20 on byte 3)
        EscPosStatusParser.TryParse(0x12, 0x12, 0x32, 0x12, out var unrecov).Should().BeTrue();
        unrecov!.HasUnrecoverableError.Should().BeTrue();
        unrecov.HasError.Should().BeTrue();
        unrecov.IsOnline.Should().BeFalse();

        // Cutter error (bit 3 = 0x08 on byte 3)
        EscPosStatusParser.TryParse(0x12, 0x12, 0x1A, 0x12, out var cutter).Should().BeTrue();
        cutter!.HasCutterError.Should().BeTrue();
        cutter.HasError.Should().BeTrue();
        cutter.IsOnline.Should().BeFalse();

        // Drawer open & near-end leave printer online
        EscPosStatusParser.TryParse(0x16, 0x12, 0x12, 0x1E, out var drawerNearEnd).Should().BeTrue();
        drawerNearEnd!.IsDrawerOpen.Should().BeTrue();
        drawerNearEnd.IsPaperNearEnd.Should().BeTrue();
        drawerNearEnd.IsOnline.Should().BeTrue();

        // Offline bit in byte 1, cover open / paper out / error in byte 2, paper out in byte 4
        EscPosStatusParser.TryParse(0x1A, 0x12, 0x12, 0x12, out var offline1).Should().BeTrue();
        offline1!.IsOnline.Should().BeFalse();

        EscPosStatusParser.TryParse(0x12, 0x16, 0x12, 0x12, out var cover).Should().BeTrue();
        cover!.IsCoverOpen.Should().BeTrue();
        cover.IsOnline.Should().BeFalse();

        EscPosStatusParser.TryParse(0x12, 0x32, 0x12, 0x12, out var paper2).Should().BeTrue();
        paper2!.IsPaperOut.Should().BeTrue();
        paper2.IsOnline.Should().BeFalse();

        EscPosStatusParser.TryParse(0x12, 0x52, 0x12, 0x12, out var err2).Should().BeTrue();
        err2!.HasError.Should().BeTrue();
        err2.IsOnline.Should().BeFalse();

        EscPosStatusParser.TryParse(0x12, 0x12, 0x12, 0x72, out var paper4).Should().BeTrue();
        paper4!.IsPaperOut.Should().BeTrue();
        paper4.IsOnline.Should().BeFalse();

        // Span overload boundary checks (length 3 vs length 4 vs length 5)
        ReadOnlySpan<byte> shortSpan = [0x12, 0x12, 0x12];
        EscPosStatusParser.TryParse(shortSpan, out var shortRes).Should().BeFalse();
        shortRes.Should().BeNull();

        ReadOnlySpan<byte> validSpan = [0x16, 0x16, 0x1A, 0x7E, 0x00];
        EscPosStatusParser.TryParse(validSpan, out var spanRes).Should().BeTrue();
        spanRes!.IsDrawerOpen.Should().BeTrue();
        spanRes.IsCoverOpen.Should().BeTrue();
        spanRes.HasCutterError.Should().BeTrue();
        spanRes.IsPaperNearEnd.Should().BeTrue();
        spanRes.IsPaperOut.Should().BeTrue();
    }
}
