// Copyright © Erickson Lopez. MIT License.
using System.Security.Claims;
using EricksonLopez.Result;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Validates that an authenticated SignalR hub caller is authorized to subscribe to a specific tenant, company, branch, and printer scope.
/// </summary>
public interface ITenantPrintScopeValidator
{
    /// <summary>
    /// Validates that <paramref name="user"/> is authenticated and authorized for the explicitly requested tenant, company, branch, and printer identifiers.
    /// </summary>
    /// <param name="user">The SignalR caller principal.</param>
    /// <param name="tenantId">The requested tenant identifier.</param>
    /// <param name="companyId">The requested company identifier.</param>
    /// <param name="branchId">The requested branch identifier.</param>
    /// <param name="printerId">The target printer identifier.</param>
    /// <returns>The verified <see cref="PrintAgentScope"/> on success; otherwise, an unauthorized, forbidden, or validation error.</returns>
    Result<PrintAgentScope> ValidateCaller(
        ClaimsPrincipal? user,
        string tenantId,
        string companyId,
        string branchId,
        string printerId);

    /// <summary>
    /// Resolves and validates the caller's <see cref="PrintAgentScope"/> directly from their authenticated JWT claims.
    /// </summary>
    /// <param name="user">The SignalR caller principal.</param>
    /// <param name="printerId">The target printer identifier.</param>
    /// <param name="branchId">An optional explicit branch identifier when the caller token spans multiple branches within the company.</param>
    /// <returns>The verified <see cref="PrintAgentScope"/> on success; otherwise, an unauthorized, forbidden, or validation error.</returns>
    Result<PrintAgentScope> ResolveCallerScope(
        ClaimsPrincipal? user,
        string printerId,
        string? branchId = null);
}
