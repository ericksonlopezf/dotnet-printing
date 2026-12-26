// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing;

/// <summary>Transmits raw byte streams to a network socket printer over a TCP connection.</summary>
public sealed class TcpPrinterClient : IPrinterClient
{
    private static readonly Action<ILogger, string, string, int, Exception?> _logEmptyDocument =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Debug,
            new EventId(0),
            "Empty print document '{DocumentName}' passed to TCP printer {Host}:{Port}; returning success immediately.");

    private static readonly Action<ILogger, string, string, int, Exception?> _logPrintStarted =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Information,
            PrintingEventIds.TcpPrintStarted,
            "Initiating print job '{DocumentName}' to TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, int, Exception?> _logInvalidHost =
        LoggerMessage.Define<int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid empty or whitespace host configured for TCP printer on port {Port}");

    private static readonly Action<ILogger, int, string, Exception?> _logInvalidPort =
        LoggerMessage.Define<int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid TCP port {Port} configured for printer host {Host}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logInvalidTimeout =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid non-positive timeout {TimeoutMs}ms configured for TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logInvalidLinger =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid LingerSeconds {LingerSeconds} configured for TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, string, string, int, Exception?> _logPrintSuccess =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Information,
            PrintingEventIds.TcpPrintSuccess,
            "Successfully completed print job '{DocumentName}' to TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, string, int, string, Exception?> _logSocketError =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Socket error connecting to TCP printer at {Host}:{Port}: {Message}");

    private static readonly Action<ILogger, string, int, string, Exception?> _logIoError =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Network I/O transmission error printing to {Host}:{Port}: {Message}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logTimeout =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Warning,
            PrintingEventIds.TcpPrintFailed,
            "Timed out after {TimeoutMs}ms waiting for TCP printer at {Host}:{Port}");

    private readonly TcpPrinterClientOptions _options;
    private readonly ILogger<TcpPrinterClient>? _logger;

    internal TcpPrinterClientOptions Options => _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="TcpPrinterClient"/> class with the specified options.
    /// </summary>
    /// <param name="options">The connection and socket configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public TcpPrinterClient(TcpPrinterClientOptions options)
        : this(options, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="TcpPrinterClient"/> class with the specified options and logger.
    /// </summary>
    /// <param name="options">The connection and socket configuration options.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public TcpPrinterClient(TcpPrinterClientOptions options, ILogger<TcpPrinterClient>? logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    public async Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.IsEmpty)
        {
            if (_logger is not null)
            {
                _logEmptyDocument(_logger, document.DocumentName, _options.Host, _options.Port, null);
            }

            return Result<bool>.Success(true);
        }

        if (_logger is not null)
        {
            _logPrintStarted(_logger, document.DocumentName, _options.Host, _options.Port, null);
        }

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            if (_logger is not null)
            {
                _logInvalidHost(_logger, _options.Port, null);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                "Host cannot be null, empty, or whitespace.");
        }

        if (_options.Port is < 1 or > 65535)
        {
            if (_logger is not null)
            {
                _logInvalidPort(_logger, _options.Port, _options.Host, null);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"Port must be between 1 and 65535. Value: {_options.Port}");
        }

        if (_options.TimeoutMs <= 0)
        {
            if (_logger is not null)
            {
                _logInvalidTimeout(_logger, _options.TimeoutMs, _options.Host, _options.Port, null);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"TimeoutMs must be greater than zero. Value: {_options.TimeoutMs}");
        }

        if (_options.LingerSeconds > 65535)
        {
            if (_logger is not null)
            {
                _logInvalidLinger(_logger, _options.LingerSeconds, _options.Host, _options.Port, null);
            }

            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"LingerSeconds must not exceed 65535. Value: {_options.LingerSeconds}");
        }

        var writeStarted = false;
        try
        {
            using var client = CreateTcpClient();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.TimeoutMs);

            await client.ConnectAsync(_options.Host, _options.Port, cts.Token).ConfigureAwait(false);

            await using var stream = StreamFactory(client);
            writeStarted = true;
            await document.WriteToAsync(stream, cts.Token).ConfigureAwait(false);
            await stream.FlushAsync(cts.Token).ConfigureAwait(false);

            if (_logger is not null)
            {
                _logPrintSuccess(_logger, document.DocumentName, _options.Host, _options.Port, null);
            }

            return Result<bool>.Success(true);
        }
        catch (SocketException ex)
        {
            if (_logger is not null)
            {
                _logSocketError(_logger, _options.Host, _options.Port, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.SocketError,
                $"Failed to connect to printer at '{_options.Host}:{_options.Port}': {ex.Message}");
        }
        catch (IOException ex)
        {
            if (_logger is not null)
            {
                _logIoError(_logger, _options.Host, _options.Port, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.TransmissionError,
                $"Network IO error while sending print job to '{_options.Host}:{_options.Port}': {ex.Message}");
        }
        catch (OperationCanceledException ex)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Error.Unavailable(
                    PrintingErrorCodes.Canceled,
                    "Print operation was canceled by the caller.");
            }

            if (_logger is not null)
            {
                _logTimeout(_logger, _options.TimeoutMs, _options.Host, _options.Port, ex);
            }

            if (!writeStarted)
            {
                return Error.Unavailable(
                    PrintingErrorCodes.SocketError,
                    $"Timed out after {_options.TimeoutMs}ms connecting to TCP printer at '{_options.Host}:{_options.Port}'.");
            }

            return Error.Unavailable(
                PrintingErrorCodes.Timeout,
                $"Timed out after {_options.TimeoutMs}ms trying to print to '{_options.Host}:{_options.Port}'.");
        }
    }

    internal Func<TcpClient, Stream> StreamFactory { get; set; } = static c => c.GetStream();

    internal TcpClient CreateTcpClient()
    {
        var client = new TcpClient();
        client.NoDelay = _options.NoDelay;
        if (_options.LingerSeconds >= 0)
        {
            client.LingerState = new LingerOption(true, _options.LingerSeconds);
        }

        return client;
    }
}
