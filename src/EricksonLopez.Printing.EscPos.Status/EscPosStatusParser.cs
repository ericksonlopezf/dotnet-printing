// Copyright © Erickson Lopez. MIT License.
using System;
using System.Diagnostics.CodeAnalysis;

namespace EricksonLopez.Printing.EscPos.Status;

/// <summary>
/// Provides parsing methods for decoding single-byte responses from ESC/POS real-time status queries.
/// </summary>
/// <remarks>
/// <para>Usage pattern (serial port or raw TCP bidirectional stream):</para>
/// <list type="number">
///   <item><description>Send <see cref="EscPosStatusCommands.QueryPrinterStatus"/>, <see cref="EscPosStatusCommands.QueryOfflineCause"/>, <see cref="EscPosStatusCommands.QueryErrorStatus"/>, and <see cref="EscPosStatusCommands.QueryPaperSensor"/> to the printer stream.</description></item>
///   <item><description>Read one byte response for each command (4 bytes total), checking that the stream did not return EOF.</description></item>
///   <item><description>Pass the four bytes to <see cref="TryParse(byte, byte, byte, byte, out EscPosPrinterStatus?)"/> to validate Epson <c>DLE EOT</c> framing bits (<c>(b &amp; 0x93) == 0x12</c>) and obtain a unified <see cref="EscPosPrinterStatus"/> model.</description></item>
/// </list>
/// </remarks>
public static class EscPosStatusParser
{
    /// <summary>
    /// Determines whether a response byte satisfies the fixed Epson <c>DLE EOT</c> protocol framing mask
    /// (bit 0 = <c>0</c>, bit 1 = <c>1</c>, bit 4 = <c>1</c>, bit 7 = <c>0</c>; i.e. <c>(response &amp; 0x93) == 0x12</c>).
    /// </summary>
    /// <param name="response">The raw single-byte response read from the printer transport.</param>
    /// <returns><see langword="true"/> if the byte matches valid Epson <c>DLE EOT</c> framing; otherwise, <see langword="false"/>.</returns>
    public static bool IsValidStatusByte(byte response) => (response & 0x93) == 0x12;

    /// <summary>
    /// Parses the single-byte response from a real-time printer status query.
    /// </summary>
    /// <param name="response">The response byte from the printer.</param>
    /// <returns>A tuple indicating whether the drawer is open and whether the printer is offline.</returns>
    public static (bool IsDrawerOpen, bool IsOffline) ParsePrinterStatusByte(byte response)
    {
        var isDrawerOpen = (response & 0x04) != 0; // Bit 2
        var isOffline = (response & 0x08) != 0;    // Bit 3
        return (isDrawerOpen, isOffline);
    }

    /// <summary>
    /// Parses the single-byte response from an offline cause status query.
    /// </summary>
    /// <param name="response">The response byte from the printer.</param>
    /// <returns>A tuple indicating whether the cover is open, a paper-out condition (paper has run out) is present, and whether an error flag is set.</returns>
    public static (bool IsCoverOpen, bool IsPaperOut, bool HasError) ParseOfflineCauseByte(byte response)
    {
        var isCoverOpen = (response & 0x04) != 0; // Bit 2
        var isPaperOut = (response & 0x20) != 0;  // Bit 5
        var hasError = (response & 0x40) != 0;    // Bit 6
        return (isCoverOpen, isPaperOut, hasError);
    }

    /// <summary>
    /// Parses the single-byte response from an error status query.
    /// </summary>
    /// <param name="response">The response byte from the printer.</param>
    /// <returns>A tuple indicating whether an autocutter error or unrecoverable error occurred.</returns>
    public static (bool HasCutterError, bool HasUnrecoverableError) ParseErrorStatusByte(byte response)
    {
        var hasCutterError = (response & 0x08) != 0;   // Bit 3
        var hasUnrecoverable = (response & 0x20) != 0; // Bit 5
        return (hasCutterError, hasUnrecoverable);
    }

    /// <summary>
    /// Parses the single-byte response from a roll paper sensor status query.
    /// </summary>
    /// <param name="response">The response byte from the printer.</param>
    /// <returns>A tuple indicating whether paper is near its end or completely exhausted.</returns>
    public static (bool IsPaperNearEnd, bool IsPaperOut) ParsePaperSensorByte(byte response)
    {
        var isPaperNearEnd = (response & 0x0C) == 0x0C; // Bits 2 and 3
        var isPaperOut = (response & 0x60) == 0x60;     // Bits 5 and 6
        return (isPaperNearEnd, isPaperOut);
    }

    /// <summary>
    /// Combines four status query response bytes into a unified <see cref="EscPosPrinterStatus"/> domain model without validating protocol framing bits.
    /// </summary>
    /// <param name="statusByte1">The response byte from the printer status query.</param>
    /// <param name="statusByte2">The response byte from the offline cause status query.</param>
    /// <param name="statusByte3">The response byte from the error status query.</param>
    /// <param name="statusByte4">The response byte from the paper sensor status query.</param>
    /// <returns>A parsed <see cref="EscPosPrinterStatus"/> instance representing the combined printer state.</returns>
    public static EscPosPrinterStatus Parse(byte statusByte1, byte statusByte2, byte statusByte3, byte statusByte4)
    {
        var (drawerOpen, offline1) = ParsePrinterStatusByte(statusByte1);
        var (coverOpen, paperOut2, error2) = ParseOfflineCauseByte(statusByte2);
        var (cutterError, unrecoverable) = ParseErrorStatusByte(statusByte3);
        var (paperNearEnd, paperOut4) = ParsePaperSensorByte(statusByte4);

        var isPaperOut = paperOut2 || paperOut4;
        var hasError = error2 || cutterError || unrecoverable;
        var isOnline = !offline1 && !coverOpen && !isPaperOut && !hasError;

        return new EscPosPrinterStatus
        {
            IsOnline = isOnline,
            IsCoverOpen = coverOpen,
            IsPaperOut = isPaperOut,
            IsPaperNearEnd = paperNearEnd,
            IsDrawerOpen = drawerOpen,
            HasError = hasError,
            HasCutterError = cutterError,
            HasUnrecoverableError = unrecoverable
        };
    }

    /// <summary>
    /// Validates fixed Epson <c>DLE EOT 1..4</c> framing bits (<c>(b &amp; 0x93) == 0x12</c>) across all four bytes and decodes the full printer status.
    /// </summary>
    /// <param name="statusByte1">The response byte from <c>DLE EOT 1</c> (printer status).</param>
    /// <param name="statusByte2">The response byte from <c>DLE EOT 2</c> (offline cause).</param>
    /// <param name="statusByte3">The response byte from <c>DLE EOT 3</c> (error cause, including recoverable bit 2 and auto-recoverable bit 6).</param>
    /// <param name="statusByte4">The response byte from <c>DLE EOT 4</c> (paper roll sensor).</param>
    /// <param name="status">When this method returns <see langword="true"/>, contains the decoded <see cref="EscPosPrinterStatus"/>; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if all four bytes carry valid Epson <c>DLE EOT</c> framing bits; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(
        byte statusByte1,
        byte statusByte2,
        byte statusByte3,
        byte statusByte4,
        [NotNullWhen(true)] out EscPosPrinterStatus? status)
    {
        if (!IsValidStatusByte(statusByte1)
            || !IsValidStatusByte(statusByte2)
            || !IsValidStatusByte(statusByte3)
            || !IsValidStatusByte(statusByte4))
        {
            status = null;
            return false;
        }

        var (drawerOpen, offline1) = ParsePrinterStatusByte(statusByte1);
        var (coverOpen, paperOut2, error2) = ParseOfflineCauseByte(statusByte2);
        var (cutterError, unrecoverable) = ParseErrorStatusByte(statusByte3);
        var recoverableError = (statusByte3 & 0x04) != 0;     // Bit 2
        var autoRecoverableError = (statusByte3 & 0x40) != 0; // Bit 6
        var (paperNearEnd, paperOut4) = ParsePaperSensorByte(statusByte4);

        var isPaperOut = paperOut2 || paperOut4;
        var hasError = error2 || cutterError || unrecoverable || recoverableError || autoRecoverableError;
        var isOnline = !offline1 && !coverOpen && !isPaperOut && !hasError;

        status = new EscPosPrinterStatus
        {
            IsOnline = isOnline,
            IsCoverOpen = coverOpen,
            IsPaperOut = isPaperOut,
            IsPaperNearEnd = paperNearEnd,
            IsDrawerOpen = drawerOpen,
            HasError = hasError,
            HasCutterError = cutterError,
            HasRecoverableError = recoverableError,
            HasAutoRecoverableError = autoRecoverableError,
            HasUnrecoverableError = unrecoverable
        };
        return true;
    }

    /// <summary>
    /// Validates and parses a 4-byte span of Epson <c>DLE EOT 1..4</c> responses into a unified <see cref="EscPosPrinterStatus"/>.
    /// </summary>
    /// <param name="statusBytes">A byte span containing at least four sequential <c>DLE EOT 1..4</c> response bytes.</param>
    /// <param name="status">When this method returns <see langword="true"/>, contains the decoded <see cref="EscPosPrinterStatus"/>; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="statusBytes"/> has length <c>&gt;= 4</c> and valid framing; otherwise, <see langword="false"/>.</returns>
    public static bool TryParse(ReadOnlySpan<byte> statusBytes, [NotNullWhen(true)] out EscPosPrinterStatus? status)
    {
        if (statusBytes.Length < 4)
        {
            status = null;
            return false;
        }

        return TryParse(statusBytes[0], statusBytes[1], statusBytes[2], statusBytes[3], out status);
    }
}
