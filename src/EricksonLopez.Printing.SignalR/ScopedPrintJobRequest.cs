// Copyright © Erickson Lopez. MIT License.

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Represents a multi-tenant scoped print job dispatch request targeting a specific tenant, company, branch, and printer.
/// </summary>
/// <param name="TenantId">The owning tenant identifier.</param>
/// <param name="CompanyId">The owning company identifier.</param>
/// <param name="BranchId">The owning branch identifier.</param>
/// <param name="PrinterId">The target physical printer identifier.</param>
/// <param name="Document">The print document payload to transmit.</param>
/// <param name="IdempotencyKey">An optional explicit idempotency key overriding <see cref="IPrintDocument.IdempotencyKey"/>.</param>
public sealed record ScopedPrintJobRequest(
    string TenantId,
    string CompanyId,
    string BranchId,
    string PrinterId,
    IPrintDocument Document,
    string? IdempotencyKey = null);
