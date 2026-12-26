// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing;

/// <summary>
/// Provides resilient retry and exponential backoff capabilities by decorating an underlying <see cref="IPrinterClient"/>.
/// </summary>
public sealed class ResilientPrinterClient : IPrinterClient
{
    private static readonly Action<ILogger, int, string, string, string, Exception?> _logRetryExhausted =
        LoggerMessage.Define<int, string, string, string>(
            LogLevel.Error,
            PrintingEventIds.RetryExhausted,
            "All {MaxRetries} retry attempts exhausted for print job '{DocumentName}'. Last error: [{ErrorCode}] {ErrorMessage}");

    private static readonly Action<ILogger, string, string, Exception?> _logSkipNonIdempotent =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            PrintingEventIds.RetryExhausted,
            "Skipping retry for '{ErrorCode}' on print job '{DocumentName}' to prevent duplicate physical printing.");

    private static readonly Action<ILogger, int, int, string, string, double, Exception?> _logRetryAttempt =
        LoggerMessage.Define<int, int, string, string, double>(
            LogLevel.Warning,
            PrintingEventIds.RetryAttempt,
            "Print attempt {Attempt} of {MaxRetries} failed with error '{ErrorCode}': {ErrorMessage}. Retrying in {DelayMs}ms...");

    private readonly IPrinterClient _innerClient;
    private readonly ResilientPrinterOptions _options;
    private readonly ILogger<ResilientPrinterClient>? _logger;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="ResilientPrinterClient"/> class with the specified client, options, logger, and time provider.
    /// </summary>
    /// <param name="innerClient">The underlying printer client to decorate.</param>
    /// <param name="options">The retry policy configuration options.</param>
    /// <param name="logger">The optional logger for telemetry and diagnostics.</param>
    /// <param name="timeProvider">The optional time provider used for backoff delays.</param>
    /// <exception cref="ArgumentNullException"><paramref name="innerClient"/> is <see langword="null"/>.</exception>
    public ResilientPrinterClient(
        IPrinterClient innerClient,
        ResilientPrinterOptions? options = null,
        ILogger<ResilientPrinterClient>? logger = null,
        TimeProvider? timeProvider = null)
    {
        _innerClient = innerClient ?? throw new ArgumentNullException(nameof(innerClient));
        _options = options ?? new ResilientPrinterOptions();
        _logger = logger;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<Result<bool>> PrintAsync(IPrintDocument document, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);

        var validationError = ValidateOptions();
        if (validationError is not null)
        {
            return validationError;
        }

        var attempts = 0;
        var delay = _options.InitialDelay > _options.MaxDelay ? _options.MaxDelay : _options.InitialDelay;

        while (true)
        {
            attempts++;
            Result<bool> result;
            try
            {
                result = await _innerClient.PrintAsync(document, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Error.Unavailable(
                    PrintingErrorCodes.Canceled,
                    "Print operation was canceled by the caller.");
            }

            if (result.IsSuccess || cancellationToken.IsCancellationRequested)
            {
                return result;
            }

            if (attempts > _options.MaxRetries)
            {
                if (_logger is not null)
                {
                    _logRetryExhausted(_logger, _options.MaxRetries, document.DocumentName, result.Error.Code, result.Error.Description, null);
                }

                return result;
            }

            if (IsNonRetryableErrorType(result.Error.Type))
            {
                return result;
            }

            if (ShouldSkipNonIdempotentRetry(document, result.Error))
            {
                if (_logger is not null)
                {
                    _logSkipNonIdempotent(_logger, result.Error.Code, document.DocumentName, null);
                }

                return result;
            }

            var effectiveDelay = ApplyJitter(delay);

            if (_logger is not null)
            {
                _logRetryAttempt(_logger, attempts, _options.MaxRetries, result.Error.Code, result.Error.Description, effectiveDelay.TotalMilliseconds, null);
            }

            try
            {
                await Task.Delay(effectiveDelay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return Error.Unavailable(PrintingErrorCodes.Canceled, "Print operation was canceled during retry backoff.");
            }

            delay = CalculateNextDelay(delay);
        }
    }

    private Error? ValidateOptions()
    {
        if (_options.MaxRetries < 0)
        {
            return Error.Validation(PrintingErrorCodes.InvalidOptions, $"MaxRetries cannot be negative. Value: {_options.MaxRetries}");
        }

        if (_options.InitialDelay < TimeSpan.Zero || _options.MaxDelay < TimeSpan.Zero)
        {
            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"InitialDelay ({_options.InitialDelay}) and MaxDelay ({_options.MaxDelay}) must be non-negative.");
        }

        if (!double.IsFinite(_options.BackoffMultiplier) || _options.BackoffMultiplier <= 0.0)
        {
            return Error.Validation(
                PrintingErrorCodes.InvalidOptions,
                $"BackoffMultiplier must be a finite positive number. Value: {_options.BackoffMultiplier}");
        }

        return null;
    }

    private static bool IsNonRetryableErrorType(ErrorType type) =>
        type is ErrorType.Validation
            or ErrorType.Unauthorized
            or ErrorType.Forbidden
            or ErrorType.NotFound
            or ErrorType.Conflict;

    private bool ShouldSkipNonIdempotentRetry(IPrintDocument document, Error error)
    {
        if (document.IsIdempotent || _options.RetryOnTransmissionError)
        {
            return false;
        }

        return error.Code == PrintingErrorCodes.TransmissionError || error.Code == PrintingErrorCodes.Timeout;
    }

    private TimeSpan ApplyJitter(TimeSpan baseDelay)
    {
        if (!_options.UseJitter || baseDelay <= TimeSpan.Zero)
        {
            return baseDelay;
        }

        var factor = 0.5 + (Random.Shared.NextDouble() * 0.5);
        return TimeSpan.FromMilliseconds(baseDelay.TotalMilliseconds * factor);
    }

    private TimeSpan CalculateNextDelay(TimeSpan currentDelay)
    {
        var nextDelayMs = currentDelay.TotalMilliseconds * _options.BackoffMultiplier;
        if (!double.IsFinite(nextDelayMs) || nextDelayMs >= _options.MaxDelay.TotalMilliseconds)
        {
            return _options.MaxDelay;
        }

        return TimeSpan.FromMilliseconds(nextDelayMs);
    }
}
