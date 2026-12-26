// Copyright © Erickson Lopez. MIT License.
using System;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Represents a tenant-isolated print job message transmitted over SignalR containing the document payload, scope metadata, and idempotency key.
/// </summary>
/// <param name="JobId">The unique identifier of the print job.</param>
/// <param name="TenantId">The owning tenant identifier.</param>
/// <param name="CompanyId">The owning company identifier.</param>
/// <param name="BranchId">The owning branch identifier.</param>
/// <param name="PrinterName">The target physical printer name or workstation identifier.</param>
/// <param name="DocumentName">The name of the document being printed.</param>
/// <param name="PayloadBase64">The raw printer commands encoded in Base64.</param>
/// <param name="CreatedAt">The timestamp when the job was dispatched.</param>
/// <param name="IdempotencyKey">The deterministic idempotency key used by edge agents to deduplicate redeliveries.</param>
public sealed record PrintJobMessage(
    string JobId,
    string TenantId,
    string CompanyId,
    string BranchId,
    string PrinterName,
    string DocumentName,
    string PayloadBase64,
    DateTimeOffset CreatedAt,
    string IdempotencyKey);
