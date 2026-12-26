// Copyright © Erickson Lopez. MIT License.
using System;
using System.Globalization;
using EricksonLopez.Result;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Represents a validated multi-tenant hardware print routing scope bound to a tenant, company, branch, and printer identifier.
/// </summary>
public sealed record PrintAgentScope
{
    /// <summary>
    /// Gets the trimmed, invariant-lowercased tenant identifier (1–128 characters, excluding <c>':'</c> and control/format characters).
    /// </summary>
    public string TenantId { get; }

    /// <summary>
    /// Gets the trimmed, invariant-lowercased company identifier (1–128 characters, excluding <c>':'</c> and control/format characters).
    /// </summary>
    public string CompanyId { get; }

    /// <summary>
    /// Gets the trimmed, invariant-lowercased branch identifier (1–128 characters, excluding <c>':'</c> and control/format characters).
    /// </summary>
    public string BranchId { get; }

    /// <summary>
    /// Gets the trimmed, invariant-uppercased printer identifier (1–128 characters, excluding <c>':'</c> and control/format characters).
    /// </summary>
    public string PrinterId { get; }

    /// <summary>
    /// Gets a value indicating whether this scope is uninitialized.
    /// </summary>
    public bool IsEmpty => string.IsNullOrEmpty(TenantId);

    private PrintAgentScope(string tenantId, string companyId, string branchId, string printerId)
    {
        TenantId = tenantId;
        CompanyId = companyId;
        BranchId = branchId;
        PrinterId = printerId;
    }

    /// <summary>
    /// Validates and constructs a <see cref="PrintAgentScope"/> ensuring all four routing dimensions are present and free of delimiter injection characters.
    /// </summary>
    /// <param name="tenantId">The owning tenant identifier.</param>
    /// <param name="companyId">The owning company identifier.</param>
    /// <param name="branchId">The owning branch identifier.</param>
    /// <param name="printerId">The target printer identifier.</param>
    /// <returns>A validated <see cref="PrintAgentScope"/> on success; otherwise, a validation error.</returns>
    public static Result<PrintAgentScope> Create(
        string? tenantId,
        string? companyId,
        string? branchId,
        string? printerId)
    {
        if (!TryNormalizeSegment(tenantId, uppercase: false, out var normTenant))
        {
            return Error.Validation("PrinterScope.InvalidTenant", "Tenant identifier cannot be empty or contain group delimiters.");
        }

        if (!TryNormalizeSegment(companyId, uppercase: false, out var normCompany))
        {
            return Error.Validation("PrinterScope.InvalidCompany", "Company identifier cannot be empty or contain group delimiters.");
        }

        if (!TryNormalizeSegment(branchId, uppercase: false, out var normBranch))
        {
            return Error.Validation("PrinterScope.InvalidBranch", "Branch identifier cannot be empty or contain group delimiters.");
        }

        if (!TryNormalizeSegment(printerId, uppercase: true, out var normPrinter))
        {
            return Error.Validation(PrintingErrorCodes.InvalidPrinterName, "Printer name cannot be null, empty, or contain group delimiters.");
        }

        return Result<PrintAgentScope>.Success(new PrintAgentScope(normTenant, normCompany, normBranch, normPrinter));
    }

    /// <summary>
    /// Formats the canonical tenant-isolated SignalR group key:
    /// <c>tenant:{TenantId}:company:{CompanyId}:branch:{BranchId}:printer:{PrinterId}</c>.
    /// </summary>
    /// <returns>The canonical SignalR group name.</returns>
    public string ToGroupName() =>
        $"tenant:{TenantId}:company:{CompanyId}:branch:{BranchId}:printer:{PrinterId}";

    private static bool TryNormalizeSegment(string? raw, bool uppercase, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length > 128)
        {
            return false;
        }

        for (var i = 0; i < trimmed.Length; i++)
        {
            var ch = trimmed[i];
            if (ch == ':'
                || char.IsControl(ch)
                || char.GetUnicodeCategory(ch) is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                return false;
            }
        }

        normalized = uppercase ? trimmed.ToUpperInvariant() : trimmed.ToLowerInvariant();
        return true;
    }
}
