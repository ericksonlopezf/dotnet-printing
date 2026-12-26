// Copyright © Erickson Lopez. MIT License.
using System;
using System.Threading;
using System.Threading.Tasks;
using EricksonLopez.Result;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Defines a contract for dispatching tenant-isolated print documents to edge printer agents connected via SignalR.
/// </summary>
public interface IHubPrinterDispatcher
{
    /// <summary>
    /// Dispatches a scoped print job request to all edge agents registered for the specified tenant, company, branch, and printer.
    /// </summary>
    /// <param name="request">The multi-tenant scoped print job request.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation containing <see langword="true"/> when dispatched; otherwise, a structured error.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request"/> or <see cref="ScopedPrintJobRequest.Document"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled via <paramref name="cancellationToken"/>.</exception>
    Task<Result<bool>> DispatchAsync(
        ScopedPrintJobRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Dispatches a print document to all edge agents registered for the specified tenant, company, branch, and printer.
    /// </summary>
    /// <param name="tenantId">The owning tenant identifier.</param>
    /// <param name="companyId">The owning company identifier.</param>
    /// <param name="branchId">The owning branch identifier.</param>
    /// <param name="printerName">The target printer name or identifier.</param>
    /// <param name="document">The print document payload to transmit.</param>
    /// <param name="idempotencyKey">An optional explicit idempotency key overriding <see cref="IPrintDocument.IdempotencyKey"/>.</param>
    /// <param name="cancellationToken">A token that can be used to cancel the asynchronous operation.</param>
    /// <returns>A task representing the asynchronous operation containing <see langword="true"/> when dispatched; otherwise, a structured error.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="document"/> is <see langword="null"/>.</exception>
    /// <exception cref="OperationCanceledException">The operation was canceled via <paramref name="cancellationToken"/>.</exception>
    Task<Result<bool>> DispatchAsync(
        string tenantId,
        string companyId,
        string branchId,
        string printerName,
        IPrintDocument document,
        string? idempotencyKey = null,
        CancellationToken cancellationToken = default);
}
