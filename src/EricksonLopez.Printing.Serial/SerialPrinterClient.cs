// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.IO.Ports;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing.Serial;

/// <summary>
/// Provides a printer client implementation that transmits raw byte streams to POS receipt and thermal printers over serial COM, RS-232, or virtual COM ports.
/// </summary>
public sealed class SerialPrinterClient : IPrinterClient, IDisposable
{
    private static readonly Action<ILogger, string, Exception?> _logEmptyDocument =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            PrintingEventIds.SerialPrintSuccess,
            "Empty print document '{DocumentName}' skipped.");

    private static readonly Action<ILogger, int, string, Exception?> _logInvalidTimeout =
        LoggerMessage.Define<int, string>(
            LogLevel.Error,
            PrintingEventIds.SerialPrintFailed,
            "Invalid WriteTimeoutMs {WriteTimeoutMs} configured for serial port '{PortName}'");

    private static readonly Action<ILogger, string, string, int, Exception?> _logPrintStarted =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Information,
            PrintingEventIds.SerialPrintStarted,
            "Initiating print job '{DocumentName}' to serial printer at port {PortName} (Baud: {BaudRate})");

    private static readonly Action<ILogger, string, string, Exception?> _logPrintSuccess =
        LoggerMessage.Define<string, string>(
            LogLevel.Information,
            PrintingEventIds.SerialPrintSuccess,
            "Successfully completed print job '{DocumentName}' to serial printer at port {PortName}");

    private static readonly Action<ILogger, string, string, Exception?> _logAccessDenied =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            PrintingEventIds.SerialPrintFailed,
            "Access denied to serial port '{PortName}': {Message}");

    private static readonly Action<ILogger, string, string, Exception?> _logIoError =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            PrintingEventIds.SerialPrintFailed,
            "Serial I/O error communicating with printer on '{PortName}': {Message}");

    private static readonly Action<ILogger, string, string, Exception?> _logTimeoutException =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            PrintingEventIds.SerialPrintFailed,
            "Timeout communicating with serial printer on '{PortName}': {Message}");

    private static readonly Action<ILogger, string, int, Exception?> _logWriteTimeout =
        LoggerMessage.Define<string, int>(
            LogLevel.Warning,
            PrintingEventIds.SerialPrintFailed,
            "Timeout communicating with serial printer on '{PortName}' after {WriteTimeoutMs}ms");

    private static readonly Action<ILogger, string, string, Exception?> _logInvalidPortName =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            PrintingEventIds.SerialPrintFailed,
            "Invalid serial port parameter '{PortName}': {Message}");

    private static readonly Action<ILogger, string, string, Exception?> _logInvalidState =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            PrintingEventIds.SerialPrintFailed,
            "Serial port invalid state on '{PortName}': {Message}");

    private readonly SerialPrinterClientOptions _options;
    private readonly ILogger<SerialPrinterClient>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private int _disposeState;

    private bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    /// <summary>
    /// Initializes a new instance of the <see cref="SerialPrinterClient"/> class with the specified options.
    /// </summary>
    /// <param name="options">The serial connection configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public SerialPrinterClient(SerialPrinterClientOptions options)
        : this(options, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SerialPrinterClient"/> class with the specified options and optional logger.
    /// </summary>
    /// <param name="options">The serial connection configuration options.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public SerialPrinterClient(SerialPrinterClientOptions options, ILogger<SerialPrinterClient>? logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    internal Func<SerialPrinterClientOptions, Stream>? StreamFactory { get; set; }

    internal static SerialPort CreateConfiguredSerialPort(SerialPrinterClientOptions options)
    {
        var serialPort = new SerialPort(
            options.PortName,
            options.BaudRate,
            options.Parity,
            options.DataBits,
            options.StopBits)
        {
            Handshake = options.Handshake,
            DtrEnable = options.DtrEnable,
            RtsEnable = options.RtsEnable,
            WriteTimeout = options.WriteTimeoutMs,
            ReadTimeout = options.ReadTimeoutMs
        };

        return serialPort;
    }

    /// <inheritdoc />
    /// <exception cref="ObjectDisposedException">The client has been disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public async Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(document);

        if (document.IsEmpty)
        {
            if (_logger is not null)
            {
                _logEmptyDocument(_logger, document.DocumentName, null);
            }

            return Result<bool>.Success(true);
        }

        if (_options.WriteTimeoutMs < Timeout.Infinite || _options.WriteTimeoutMs == 0)
        {
            if (_logger is not null)
            {
                _logInvalidTimeout(_logger, _options.WriteTimeoutMs, _options.PortName, null);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"WriteTimeoutMs must be positive or Timeout.Infinite (-1). Value: {_options.WriteTimeoutMs}");
        }

        var acquired = false;
        var timedOutByWriteWatchdog = false;
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            if (_logger is not null)
            {
                _logPrintStarted(_logger, document.DocumentName, _options.PortName, _options.BaudRate, null);
            }

            Stream stream;
            IDisposable? port = null;

            if (StreamFactory is not null)
            {
                stream = StreamFactory(_options);
                port = stream;
            }
            else
            {
                var serialPort = CreateConfiguredSerialPort(_options);
                try
                {
                    serialPort.Open();
                    // Stryker disable all : Kernel UART handle post-Open stream assignment requires physical serial device
                    stream = serialPort.BaseStream;
                    port = serialPort;
                    // Stryker restore all
                }
                catch
                {
                    serialPort.Dispose();
                    throw;
                }
            }

            using (port)
            using (var timeoutCts = _options.WriteTimeoutMs > 0
                ? CancellationTokenSource.CreateLinkedTokenSource(cancellationToken)
                : null)
            {
                timeoutCts?.CancelAfter(_options.WriteTimeoutMs);
                var effectiveToken = timeoutCts?.Token ?? cancellationToken;

                try
                {
                    await document.WriteToAsync(stream, effectiveToken).ConfigureAwait(false);
                    await stream.FlushAsync(effectiveToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (timeoutCts is { IsCancellationRequested: true } && !cancellationToken.IsCancellationRequested)
                {
                    timedOutByWriteWatchdog = true;
                    throw;
                }
            }

            if (_logger is not null)
            {
                _logPrintSuccess(_logger, document.DocumentName, _options.PortName, null);
            }

            return Result<bool>.Success(true);
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(SerialPrinterClient));
        }
        catch (UnauthorizedAccessException ex)
        {
            if (_logger is not null)
            {
                _logAccessDenied(_logger, _options.PortName, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.SerialAccessDenied,
                $"Access denied to serial port '{_options.PortName}': {ex.Message}");
        }
        catch (IOException ex)
        {
            if (_logger is not null)
            {
                _logIoError(_logger, _options.PortName, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.TransmissionError,
                $"I/O error communicating with printer on '{_options.PortName}': {ex.Message}");
        }
        catch (TimeoutException ex)
        {
            if (_logger is not null)
            {
                _logTimeoutException(_logger, _options.PortName, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.Timeout,
                $"Timeout communicating with printer on '{_options.PortName}': {ex.Message}");
        }
        catch (OperationCanceledException ex)
        {
            if (!timedOutByWriteWatchdog)
            {
                return Error.Unavailable(
                    PrintingErrorCodes.Canceled,
                    "Print operation was canceled by the caller.");
            }

            if (_logger is not null)
            {
                _logWriteTimeout(_logger, _options.PortName, _options.WriteTimeoutMs, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.Timeout,
                $"Timed out after {_options.WriteTimeoutMs}ms writing to printer on '{_options.PortName}'.");
        }
        catch (ArgumentException ex)
        {
            if (_logger is not null)
            {
                _logInvalidPortName(_logger, _options.PortName, ex.Message, ex);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidPortName,
                $"Invalid serial port parameter '{_options.PortName}': {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            if (_logger is not null)
            {
                _logInvalidState(_logger, _options.PortName, ex.Message, ex);
            }
            return Error.Unavailable(
                PrintingErrorCodes.SerialInvalidState,
                $"Serial port '{_options.PortName}' is in an invalid state or already open: {ex.Message}");
        }
        finally
        {
            if (acquired)
            {
                _gate.Release();
            }
        }
    }

    /// <summary>
    /// Releases the internal synchronization semaphore used to serialize serial port access.
    /// </summary>
    /// <remarks>
    /// Calling this method multiple times is safe and idempotent; subsequent calls after disposal complete immediately.
    /// </remarks>
    public void Dispose()
    {
        if (Interlocked.CompareExchange(ref _disposeState, 1, 0) != 0)
        {
            return;
        }

        _gate.Wait();
        _gate.Dispose();
    }
}
