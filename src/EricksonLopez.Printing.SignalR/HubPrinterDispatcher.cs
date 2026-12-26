// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Dispatches print jobs to connected edge printer agents via strictly tenant-isolated SignalR groups.
/// </summary>
public sealed class HubPrinterDispatcher : IHubPrinterDispatcher
{
    private static readonly Action<ILogger, string, Exception?> _logDispatchRejected =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(0),
            "Dispatch rejected: {Reason}");

    private static readonly Action<ILogger, int, int, Exception?> _logPayloadTooLarge =
        LoggerMessage.Define<int, int>(
            LogLevel.Warning,
            new EventId(0),
            "Dispatch rejected: payload size {ByteCount} exceeds maximum allowed {MaxBytes} bytes.");

    private static readonly Action<ILogger, string, string, int, string, Exception?> _logDispatchStarted =
        LoggerMessage.Define<string, string, int, string>(
            LogLevel.Information,
            SignalRPrintingEventIds.DispatchStarted,
            "Dispatching print job {JobId} ('{DocumentName}', {ByteCount} bytes) to SignalR group '{GroupName}'");

    private static readonly Action<ILogger, string, string, Exception?> _logDispatchSuccess =
        LoggerMessage.Define<string, string>(
            LogLevel.Information,
            SignalRPrintingEventIds.DispatchSuccess,
            "Successfully dispatched print job {JobId} to SignalR group '{GroupName}'");

    private static readonly Action<ILogger, string, string, string, Exception?> _logDispatchFailed =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Error,
            SignalRPrintingEventIds.DispatchFailed,
            "Failed to dispatch print job {JobId} to SignalR group '{GroupName}': {Message}");

    private readonly IHubContext<PrinterHub, IPrinterHubClient> _hubContext;
    private readonly TimeProvider _timeProvider;
    private readonly PrinterHubOptions _options;
    private readonly ILogger<HubPrinterDispatcher>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="HubPrinterDispatcher"/> class with the specified hub context and optional time provider.
    /// </summary>
    /// <param name="hubContext">The SignalR hub context.</param>
    /// <param name="timeProvider">The optional time provider used for timestamping.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hubContext"/> is <see langword="null"/>.</exception>
    public HubPrinterDispatcher(
        IHubContext<PrinterHub, IPrinterHubClient> hubContext,
        TimeProvider? timeProvider = null)
        : this(hubContext, timeProvider, null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HubPrinterDispatcher"/> class with the specified hub context, time provider, and logger.
    /// </summary>
    /// <param name="hubContext">The SignalR hub context.</param>
    /// <param name="timeProvider">The optional time provider used for timestamping.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hubContext"/> is <see langword="null"/>.</exception>
    public HubPrinterDispatcher(
        IHubContext<PrinterHub, IPrinterHubClient> hubContext,
        TimeProvider? timeProvider,
        ILogger<HubPrinterDispatcher>? logger)
        : this(hubContext, timeProvider, null, logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="HubPrinterDispatcher"/> class with the specified hub context, time provider, options, and logger.
    /// </summary>
    /// <param name="hubContext">The SignalR hub context.</param>
    /// <param name="timeProvider">The optional time provider used for timestamping.</param>
    /// <param name="options">The optional hub configuration options.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hubContext"/> is <see langword="null"/>.</exception>
    public HubPrinterDispatcher(
        IHubContext<PrinterHub, IPrinterHubClient> hubContext,
        TimeProvider? timeProvider,
        IOptions<PrinterHubOptions>? options,
        ILogger<HubPrinterDispatcher>? logger)
    {
        _hubContext = hubContext ?? throw new ArgumentNullException(nameof(hubContext));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _options = options?.Value ?? new PrinterHubOptions();
        _logger = logger;
    }

    /// <inheritdoc />
    public Task<Result<bool>> DispatchAsync(
        ScopedPrintJobRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return DispatchAsync(
            request.TenantId,
            request.CompanyId,
            request.BranchId,
            request.PrinterId,
            request.Document,
            request.IdempotencyKey,
            cancellationToken);
    }

    /// <inheritdoc />
    public async Task<Result<bool>> DispatchAsync(
        string tenantId,
        string companyId,
        string branchId,
        string printerName,
        IPrintDocument document,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        cancellationToken.ThrowIfCancellationRequested();

        if (_options.MaxPayloadBytes <= 0)
        {
            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"MaxPayloadBytes must be greater than zero. Value: {_options.MaxPayloadBytes}");
        }

        var scopeResult = PrintAgentScope.Create(tenantId, companyId, branchId, printerName);
        if (scopeResult.IsFailure)
        {
            if (_logger is not null)
            {
                _logDispatchRejected(_logger, scopeResult.Error.Description, null);
            }

            return scopeResult.Error;
        }

        var payloadMemory = document.GetMemory();
        if (payloadMemory.Length > _options.MaxPayloadBytes)
        {
            if (_logger is not null)
            {
                _logPayloadTooLarge(_logger, payloadMemory.Length, _options.MaxPayloadBytes, null);
            }

            return Error.Validation(
                PrintingErrorCodes.PayloadTooLarge,
                $"Print payload size of {payloadMemory.Length} bytes exceeds maximum limit of {_options.MaxPayloadBytes} bytes.");
        }

        var now = _timeProvider.GetUtcNow();
        var resolvedIdempotencyKey = !string.IsNullOrWhiteSpace(idempotencyKey)
            ? idempotencyKey.Trim()
            : (!string.IsNullOrWhiteSpace(document.IdempotencyKey)
                ? document.IdempotencyKey.Trim()
                : CreateSortableJobId(now));

        var payloadBase64 = Convert.ToBase64String(payloadMemory.Span);
        var scope = scopeResult.Value;
        var groupName = scope.ToGroupName();

        var message = new PrintJobMessage(
            resolvedIdempotencyKey,
            scope.TenantId,
            scope.CompanyId,
            scope.BranchId,
            printerName.Trim(),
            document.DocumentName,
            payloadBase64,
            now,
            resolvedIdempotencyKey);

        if (_logger is not null)
        {
            _logDispatchStarted(_logger, message.JobId, document.DocumentName, payloadMemory.Length, groupName, null);
        }

        try
        {
            await _hubContext.Clients.Group(groupName).OnPrintJobReceived(message).ConfigureAwait(false);
            if (_logger is not null)
            {
                _logDispatchSuccess(_logger, message.JobId, groupName, null);
            }

            return Result<bool>.Success(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (_logger is not null)
            {
                _logDispatchFailed(_logger, message.JobId, groupName, ex.Message, ex);
            }
            return Error.Unavailable(
                PrintingErrorCodes.DispatchError,
                $"Failed to dispatch print job to SignalR group '{groupName}': {ex.Message}");
        }
    }

    internal static string CreateSortableJobId(DateTimeOffset timestamp)
    {
        var safeTimestamp = timestamp < DateTimeOffset.UnixEpoch ? DateTimeOffset.UnixEpoch : timestamp;
        return Guid.CreateVersion7(safeTimestamp).ToString("N");
    }
}
