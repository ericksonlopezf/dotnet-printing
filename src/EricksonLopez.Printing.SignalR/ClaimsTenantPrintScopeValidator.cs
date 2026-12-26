// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Security.Claims;
using EricksonLopez.Result;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Default claims-based implementation of <see cref="ITenantPrintScopeValidator"/> enforcing strict tenant, company, and branch isolation.
/// </summary>
public sealed class ClaimsTenantPrintScopeValidator : ITenantPrintScopeValidator
{
    /// <summary>
    /// Gets a shared default validator instance using default <see cref="PrinterHubOptions"/>.
    /// </summary>
    public static ClaimsTenantPrintScopeValidator Default { get; } = new();

    private readonly PrinterHubOptions _options;

    /// <summary>
    /// Initializes a new instance of the <see cref="ClaimsTenantPrintScopeValidator"/> class.
    /// </summary>
    /// <param name="options">Optional hub options configuring claim names and required permissions.</param>
    public ClaimsTenantPrintScopeValidator(IOptions<PrinterHubOptions>? options = null)
    {
        _options = options?.Value ?? new PrinterHubOptions();
    }

    /// <inheritdoc />
    public Result<PrintAgentScope> ValidateCaller(
        ClaimsPrincipal? user,
        string tenantId,
        string companyId,
        string branchId,
        string printerId)
    {
        if (user?.Identity is not { IsAuthenticated: true })
        {
            return Error.Unauthorized("PrinterHub.Unauthenticated", "Caller must be authenticated to subscribe to printer groups.");
        }

        if (!HasRequiredPermission(user))
        {
            return Error.Forbidden("PrinterHub.InsufficientPermissions", "Caller lacks required printing permissions.");
        }

        var callerTenant = ExtractFirstClaim(user, _options.TenantClaimTypes);
        if (string.IsNullOrWhiteSpace(callerTenant))
        {
            return Error.Unauthorized("PrinterHub.MissingTenantClaim", "Authenticated principal is missing a valid tenant claim.");
        }

        var callerCompany = ExtractFirstClaim(user, _options.CompanyClaimTypes);
        if (string.IsNullOrWhiteSpace(callerCompany))
        {
            return Error.Unauthorized("PrinterHub.MissingCompanyClaim", "Authenticated principal is missing a valid company claim.");
        }

        if (!string.Equals(callerTenant.Trim(), tenantId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Forbidden("PrinterHub.CrossTenantAccess", "Caller cannot subscribe to a printer group belonging to another tenant.");
        }

        if (!string.Equals(callerCompany.Trim(), companyId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Forbidden("PrinterHub.CrossCompanyAccess", "Caller cannot subscribe to a printer group belonging to another company.");
        }

        var scopeCheck = PrintAgentScope.Create(callerTenant, callerCompany, branchId, printerId);
        if (scopeCheck.IsFailure)
        {
            return scopeCheck.Error;
        }

        var callerBranch = ExtractFirstClaim(user, _options.BranchClaimTypes);
        if (string.IsNullOrWhiteSpace(callerBranch))
        {
            if (!_options.AllowCompanyWideBranchAccess)
            {
                return Error.Unauthorized("PrinterHub.MissingBranchClaim", "Authenticated principal is missing a valid branch claim.");
            }
        }
        else if (!string.Equals(callerBranch.Trim(), branchId?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return Error.Forbidden("PrinterHub.CrossBranchAccess", "Caller cannot subscribe to a printer group outside their assigned branch.");
        }

        return scopeCheck;
    }

    /// <inheritdoc />
    public Result<PrintAgentScope> ResolveCallerScope(
        ClaimsPrincipal? user,
        string printerId,
        string? branchId = null)
    {
        if (user?.Identity is not { IsAuthenticated: true })
        {
            return Error.Unauthorized("PrinterHub.Unauthenticated", "Caller must be authenticated to subscribe to printer groups.");
        }

        var callerTenant = ExtractFirstClaim(user, _options.TenantClaimTypes);
        if (string.IsNullOrWhiteSpace(callerTenant))
        {
            return Error.Unauthorized("PrinterHub.MissingTenantClaim", "Authenticated principal is missing a valid tenant claim.");
        }

        var callerCompany = ExtractFirstClaim(user, _options.CompanyClaimTypes);
        if (string.IsNullOrWhiteSpace(callerCompany))
        {
            return Error.Unauthorized("PrinterHub.MissingCompanyClaim", "Authenticated principal is missing a valid company claim.");
        }

        var effectiveBranch = string.IsNullOrWhiteSpace(branchId)
            ? ExtractFirstClaim(user, _options.BranchClaimTypes)
            : branchId;

        if (string.IsNullOrWhiteSpace(effectiveBranch))
        {
            return Error.Validation("PrinterScope.InvalidBranch", "Branch identifier is required either via claim or explicit parameter.");
        }

        return ValidateCaller(user, callerTenant, callerCompany, effectiveBranch, printerId);
    }

    private bool HasRequiredPermission(ClaimsPrincipal user)
    {
        var required = _options.RequiredPermissions;
        if (required is null || required.Count == 0)
        {
            return true;
        }

        foreach (var claim in user.Claims)
        {
            if (string.Equals(claim.Type, _options.PermissionClaimType, StringComparison.OrdinalIgnoreCase) &&
                required.Contains(claim.Value))
            {
                return true;
            }
        }

        return false;
    }

    private static string? ExtractFirstClaim(ClaimsPrincipal user, IReadOnlyList<string>? claimTypes)
    {
        if (claimTypes is null)
        {
            return null;
        }

        for (var i = 0; i < claimTypes.Count; i++)
        {
            var claimType = claimTypes[i];
            if (string.IsNullOrWhiteSpace(claimType))
            {
                continue;
            }

            var claim = user.FindFirst(claimType);
            if (claim is not null && !string.IsNullOrWhiteSpace(claim.Value))
            {
                return claim.Value;
            }
        }

        return null;
    }
}
