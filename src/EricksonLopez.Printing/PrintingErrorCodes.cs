// Copyright © Erickson Lopez. MIT License.

namespace EricksonLopez.Printing;

/// <summary>Provides standard error code constants produced by the printing infrastructure.</summary>
public static class PrintingErrorCodes
{
    /// <summary>Represents an error code indicating a raw network socket or serial transmission failure.</summary>
    public const string TransmissionError = "Printer.TransmissionError";

    /// <summary>Represents an error code indicating a socket connection failure.</summary>
    public const string SocketError = "Printer.SocketError";

    /// <summary>Represents an error code indicating that a printer operation timed out.</summary>
    public const string Timeout = "Printer.Timeout";

    /// <summary>Represents an error code indicating that a printer operation was canceled by the caller.</summary>
    public const string Canceled = "Printer.Canceled";

    /// <summary>Represents an error code indicating that client options or parameters are invalid.</summary>
    public const string InvalidOptions = "Printer.InvalidOptions";

    /// <summary>Represents an error code indicating that access to a serial port was denied.</summary>
    public const string SerialAccessDenied = "Printer.SerialAccessDenied";

    /// <summary>Represents an error code indicating an invalid serial port name or communication parameter.</summary>
    public const string InvalidPortName = "Printer.InvalidPortName";

    /// <summary>Represents an error code indicating that a serial port is in an invalid operational state.</summary>
    public const string SerialInvalidState = "Printer.SerialInvalidState";

    /// <summary>Represents an error code indicating an invalid printer identifier or scope name.</summary>
    public const string InvalidPrinterName = "Printer.InvalidName";

    /// <summary>Represents an error code indicating that a print payload exceeds the configured size ceiling.</summary>
    public const string PayloadTooLarge = "Printer.PayloadTooLarge";

    /// <summary>Represents an error code indicating a remote dispatch transport failure.</summary>
    public const string DispatchError = "Printer.DispatchError";
}
