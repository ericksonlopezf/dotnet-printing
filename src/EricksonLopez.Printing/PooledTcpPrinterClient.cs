// Copyright © Erickson Lopez. MIT License.
using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing;

/// <summary>
/// Provides high-throughput network socket printing using a persistent TCP connection.
/// </summary>
/// <remarks>
/// Access to the underlying socket is serialized using a <see cref="SemaphoreSlim"/> to prevent concurrent interleaved byte streams.
/// </remarks>
public sealed class PooledTcpPrinterClient : IPrinterClient, IAsyncDisposable, IDisposable
{
    private static readonly Action<ILogger, string, int, Exception?> _logWarmup =
        LoggerMessage.Define<string, int>(
            LogLevel.Information,
            PrintingEventIds.TcpPrintStarted,
            "Warmup: pre-established persistent connection to TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, string, Exception?> _logEmptyDocument =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            PrintingEventIds.TcpPrintSuccess,
            "Empty print document '{DocumentName}' skipped.");

    private static readonly Action<ILogger, string, string, int, Exception?> _logPrintStarted =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Information,
            PrintingEventIds.TcpPrintStarted,
            "Initiating print job '{DocumentName}' to pooled TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, int, Exception?> _logInvalidHost =
        LoggerMessage.Define<int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid empty or whitespace host configured for pooled TCP printer on port {Port}");

    private static readonly Action<ILogger, int, string, Exception?> _logInvalidPort =
        LoggerMessage.Define<int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid TCP port {Port} configured for pooled printer host {Host}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logInvalidTimeout =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid non-positive timeout {TimeoutMs}ms configured for pooled TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logInvalidLinger =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Invalid LingerSeconds {LingerSeconds} configured for pooled TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, string, string, int, Exception?> _logPrintSuccess =
        LoggerMessage.Define<string, string, int>(
            LogLevel.Information,
            PrintingEventIds.TcpPrintSuccess,
            "Successfully completed pooled print job '{DocumentName}' to TCP printer at {Host}:{Port}");

    private static readonly Action<ILogger, string, int, string, Exception?> _logSocketError =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Socket error sending pooled print job to TCP printer at {Host}:{Port}: {Message}");

    private static readonly Action<ILogger, string, int, string, Exception?> _logIoError =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Error,
            PrintingEventIds.TcpPrintFailed,
            "Network I/O transmission error printing to pooled TCP printer at {Host}:{Port}: {Message}");

    private static readonly Action<ILogger, int, string, int, Exception?> _logTimeout =
        LoggerMessage.Define<int, string, int>(
            LogLevel.Warning,
            PrintingEventIds.TcpPrintFailed,
            "Timed out after {TimeoutMs}ms waiting for TCP printer at {Host}:{Port}");

    private readonly TcpPrinterClientOptions _options;
    private readonly ILogger<PooledTcpPrinterClient>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TcpClient? _client;
    private Stream? _stream;
    private int _disposeState;

    internal TcpClient? Client => _client;
    internal Stream? Stream => _stream;
    internal TcpPrinterClientOptions Options => _options;
    internal Func<TcpClient, Stream> StreamFactory { get; set; } = static c => c.GetStream();
    internal void InvalidateStreamForTesting() => _stream = null;
    internal SemaphoreSlim Gate => _gate;

    private bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    /// <summary>
    /// Initializes a new instance of the <see cref="PooledTcpPrinterClient"/> class with the specified options.
    /// </summary>
    /// <param name="options">The connection and socket configuration options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public PooledTcpPrinterClient(TcpPrinterClientOptions options)
        : this(options, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PooledTcpPrinterClient"/> class with the specified options and logger.
    /// </summary>
    /// <param name="options">The connection and socket configuration options.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public PooledTcpPrinterClient(TcpPrinterClientOptions options, ILogger<PooledTcpPrinterClient>? logger)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger;
    }

    /// <summary>
    /// Pre-establishes the persistent TCP connection to the printer endpoint during application
    /// startup or container readiness probes, eliminating first-print TCP handshake latency.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task"/> that completes when the connection has been established.</returns>
    /// <exception cref="ObjectDisposedException">This client has already been disposed.</exception>
    /// <exception cref="InvalidOperationException">The configured host, port, timeout, or linger options are invalid.</exception>
    /// <exception cref="SocketException">The connection to the printer endpoint could not be established.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled via <paramref name="cancellationToken"/> or timed out.</exception>
    public async Task WarmupAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (string.IsNullOrWhiteSpace(_options.Host) || _options.Port is < 1 or > 65535 || _options.TimeoutMs <= 0 || _options.LingerSeconds > 65535)
        {
            throw new InvalidOperationException(
                $"Invalid pooled TCP printer options (Host='{_options.Host}', Port={_options.Port}, TimeoutMs={_options.TimeoutMs}, LingerSeconds={_options.LingerSeconds}).");
        }

        var acquired = false;
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.TimeoutMs);
            await EnsureConnectedAsync(cts.Token).ConfigureAwait(false);
            if (_logger is not null)
            {
                _logWarmup(_logger, _options.Host, _options.Port, null);
            }
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(PooledTcpPrinterClient));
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
    /// Attempts to pre-establish the persistent TCP connection using non-throwing <see cref="Result{T}"/> railway semantics.
    /// </summary>
    /// <param name="cancellationToken">A token to monitor for cancellation requests during the asynchronous operation.</param>
    /// <returns>A <see cref="Task{TResult}"/> representing the asynchronous operation. The task result contains a <see cref="Result{TValue}"/> indicating whether the persistent connection was established.</returns>
    /// <exception cref="ObjectDisposedException">This client has already been disposed.</exception>
    public async Task<Result<bool>> TryWarmupAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (string.IsNullOrWhiteSpace(_options.Host))
        {
            return Error.Validation(PrintingErrorCodes.InvalidOptions, "Host cannot be null, empty, or whitespace.");
        }

        if (_options.Port is < 1 or > 65535)
        {
            return Error.Validation(PrintingErrorCodes.InvalidOptions, $"Port must be between 1 and 65535. Value: {_options.Port}");
        }

        if (_options.TimeoutMs <= 0)
        {
            return Error.Validation(PrintingErrorCodes.InvalidOptions, $"TimeoutMs must be greater than zero. Value: {_options.TimeoutMs}");
        }

        if (_options.LingerSeconds > 65535)
        {
            return Error.Validation(PrintingErrorCodes.InvalidOptions, $"LingerSeconds must not exceed 65535. Value: {_options.LingerSeconds}");
        }

        try
        {
            await WarmupAsync(cancellationToken).ConfigureAwait(false);
            return Result<bool>.Success(true);
        }
        catch (SocketException ex)
        {
            return Error.Unavailable(
                PrintingErrorCodes.SocketError,
                $"Failed to pre-establish connection to printer at '{_options.Host}:{_options.Port}': {ex.Message}");
        }
        catch (OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Error.Unavailable(PrintingErrorCodes.Canceled, "Warmup operation was canceled by the caller.");
            }

            return Error.Unavailable(
                PrintingErrorCodes.SocketError,
                $"Timed out after {_options.TimeoutMs}ms warming up connection to '{_options.Host}:{_options.Port}'.");
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">This client instance has already been disposed.</exception>
    public async Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ObjectDisposedException.ThrowIf(IsDisposed, this);

        if (document.IsEmpty)
        {
            if (_logger is not null)
            {
                _logEmptyDocument(_logger, document.DocumentName, null);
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

        var acquired = false;
        var writeStarted = false;
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            acquired = true;
            ObjectDisposedException.ThrowIf(IsDisposed, this);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_options.TimeoutMs);

            await EnsureConnectedAsync(cts.Token).ConfigureAwait(false);

            writeStarted = true;
            await document.WriteToAsync(_stream!, cts.Token).ConfigureAwait(false);
            await _stream!.FlushAsync(cts.Token).ConfigureAwait(false);

            if (_logger is not null)
            {
                _logPrintSuccess(_logger, document.DocumentName, _options.Host, _options.Port, null);
            }

            return Result<bool>.Success(true);
        }
        catch (ObjectDisposedException) when (IsDisposed)
        {
            throw new ObjectDisposedException(nameof(PooledTcpPrinterClient));
        }
        catch (SocketException ex)
        {
            ResetConnection();
            if (_logger is not null)
            {
                _logSocketError(_logger, _options.Host, _options.Port, ex.Message, ex);
            }

            return Error.Unavailable(
                PrintingErrorCodes.SocketError,
                $"Failed to connect or send to printer at '{_options.Host}:{_options.Port}': {ex.Message}");
        }
        catch (IOException ex)
        {
            ResetConnection();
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
            if (acquired)
            {
                ResetConnection();
            }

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
        finally
        {
            if (acquired)
            {
                _gate.Release();
            }
        }
    }

    private async Task EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (_client is { Connected: true } && _stream is not null && !IsSocketDisconnected(_client.Client))
        {
            return;
        }

        ResetConnection();

        var client = CreateTcpClient();

        await client.ConnectAsync(_options.Host, _options.Port, cancellationToken).ConfigureAwait(false);

        _client = client;
        _stream = StreamFactory(client);
    }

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

    internal static bool IsSocketDisconnected(Socket socket) =>
        socket.Poll(0, SelectMode.SelectRead) && socket.Available == 0;

    private void ResetConnection()
    {
        try
        {
            _stream?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _stream = null;
        }

        try
        {
            _client?.Dispose();
        }
        catch
        {
        }
        finally
        {
            _client = null;
        }
    }

    /// <summary>
    /// Releases the underlying persistent TCP client, network stream, and synchronization semaphore.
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
        try
        {
            ResetConnection();
        }
        finally
        {
            _gate.Dispose();
        }
    }

    /// <summary>
    /// Asynchronously releases the underlying network stream, persistent TCP client, and synchronization semaphore.
    /// </summary>
    /// <remarks>
    /// Calling this method multiple times is safe and idempotent; subsequent calls after disposal complete immediately.
    /// </remarks>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous disposal operation.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.CompareExchange(ref _disposeState, 1, 0) != 0)
        {
            return;
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_stream != null)
            {
                await _stream.DisposeAsync().ConfigureAwait(false);
                _stream = null;
            }

            _client?.Dispose();
            _client = null;
        }
        finally
        {
            _gate.Dispose();
        }
    }
}
