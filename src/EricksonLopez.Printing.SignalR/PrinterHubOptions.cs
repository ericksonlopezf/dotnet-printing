// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Configures security, claim extraction, and payload size limits for <see cref="PrinterHub"/> and <see cref="HubPrinterDispatcher"/>.
/// </summary>
public sealed class PrinterHubOptions
{
    /// <summary>
    /// Gets or sets the maximum allowable raw print payload size in bytes.
    /// </summary>
    /// <value>A positive integer ceiling in bytes. The default value is <c>1,048,576</c> bytes (1 MiB).</value>
    public int MaxPayloadBytes { get; set; } = 1_048_576;

    /// <summary>
    /// Gets or sets the ordered claim types inspected to resolve the caller's tenant identifier.
    /// </summary>
    /// <value>An ordered list of claim type names. The default value is <c>["tenant_id", "tid"]</c>.</value>
    public IReadOnlyList<string> TenantClaimTypes { get; set; } = ["tenant_id", "tid"];

    /// <summary>
    /// Gets or sets the ordered claim types inspected to resolve the caller's company identifier.
    /// </summary>
    /// <value>An ordered list of claim type names. The default value is <c>["company_id", "cid"]</c>.</value>
    public IReadOnlyList<string> CompanyClaimTypes { get; set; } = ["company_id", "cid"];

    /// <summary>
    /// Gets or sets the ordered claim types inspected to resolve the caller's branch identifier.
    /// </summary>
    /// <value>An ordered list of claim type names. The default value is <c>["branch_id", "bid"]</c>.</value>
    public IReadOnlyList<string> BranchClaimTypes { get; set; } = ["branch_id", "bid"];

    /// <summary>
    /// Gets or sets the claim type inspected when <see cref="RequiredPermissions"/> is non-empty.
    /// </summary>
    /// <value>The permission claim type name. The default value is <c>"permission"</c>.</value>
    public string PermissionClaimType { get; set; } = "permission";

    /// <summary>
    /// Gets or sets the optional set of permissions where at least one must be held by the caller to register a printer.
    /// </summary>
    /// <value>
    /// A set of required permission values, compared case-insensitively. When empty (the default),
    /// claim-based tenant, company, and branch isolation is enforced without requiring a specific permission claim.
    /// </value>
    public IReadOnlySet<string> RequiredPermissions { get; set; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Gets or sets a value indicating whether principals lacking a branch claim are permitted to subscribe to any branch within their company.
    /// </summary>
    /// <value>
    /// <see langword="true"/> to permit company-wide branch subscription when no branch claim is present;
    /// otherwise, <see langword="false"/> (fail-closed). The default value is <see langword="false"/>.
    /// </value>
    public bool AllowCompanyWideBranchAccess { get; set; }
}
