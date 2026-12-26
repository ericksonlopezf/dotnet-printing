// Copyright © Erickson Lopez. MIT License.
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Provides an authenticated, multi-tenant isolated SignalR hub managing connections and group memberships for local hardware printer agents.
/// </summary>
[Authorize]
public sealed class PrinterHub : Hub<IPrinterHubClient>
{
    private static readonly Action<ILogger, string, Exception?> _logUnauthenticatedConnection =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(0),
            "Aborted unauthenticated SignalR PrinterHub connection '{ConnectionId}'.");

    private static readonly Action<ILogger, string, string, string, Exception?> _logRejectedRegistration =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(0),
            "Rejected printer registration on connection '{ConnectionId}' with code '{ErrorCode}': {Reason}");

    private static readonly Action<ILogger, string, string, string, Exception?> _logRejectedScopedRegistration =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(0),
            "Rejected scoped printer registration on connection '{ConnectionId}' with code '{ErrorCode}': {Reason}");

    private static readonly Action<ILogger, string, string, string, Exception?> _logRejectedUnregistration =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(0),
            "Rejected printer unregistration on connection '{ConnectionId}' with code '{ErrorCode}': {Reason}");

    private static readonly Action<ILogger, string, string, string, Exception?> _logRejectedScopedUnregistration =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(0),
            "Rejected scoped printer unregistration on connection '{ConnectionId}' with code '{ErrorCode}': {Reason}");

    private const string _joinedGroupsItemKey = "EricksonLopez.Printing.JoinedGroups";
    private readonly ITenantPrintScopeValidator _scopeValidator;
    private readonly ILogger<PrinterHub>? _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="PrinterHub"/> class using the default <see cref="ClaimsTenantPrintScopeValidator"/>.
    /// </summary>
    public PrinterHub()
        : this(null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PrinterHub"/> class with the specified scope validator.
    /// </summary>
    /// <param name="scopeValidator">The validator used to verify tenant, company, and branch isolation for callers.</param>
    public PrinterHub(ITenantPrintScopeValidator? scopeValidator)
        : this(scopeValidator, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PrinterHub"/> class with the specified scope validator and audit logger.
    /// </summary>
    /// <param name="scopeValidator">The validator used to verify tenant, company, and branch isolation for callers.</param>
    /// <param name="logger">The optional logger used for security and subscription audit events.</param>
    [ActivatorUtilitiesConstructor]
    public PrinterHub(ITenantPrintScopeValidator? scopeValidator, ILogger<PrinterHub>? logger)
    {
        _scopeValidator = scopeValidator ?? ClaimsTenantPrintScopeValidator.Default;
        _logger = logger;
    }

    /// <summary>
    /// Verifies that the SignalR caller is authenticated upon connection and aborts unauthenticated connections.
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous connection lifecycle operation.</returns>
    public override async Task OnConnectedAsync()
    {
        if (Context.User?.Identity is not { IsAuthenticated: true })
        {
            if (_logger is not null)
            {
                _logUnauthenticatedConnection(_logger, Context.ConnectionId, null);
            }

            Context.Abort();
            return;
        }

        await base.OnConnectedAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the disconnecting client from all tracked tenant-isolated SignalR printer groups before completing disconnection.
    /// </summary>
    /// <param name="exception">The exception that triggered disconnection, if any; otherwise, <see langword="null"/>.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous disconnection cleanup operation.</returns>
    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        string[]? groupsToRemove = null;
        var items = Context.Items;
        if (items is not null)
        {
            lock (items)
            {
                if (items.TryGetValue(_joinedGroupsItemKey, out var groupsObj) &&
                    groupsObj is HashSet<string> joinedGroups &&
                    joinedGroups.Count > 0)
                {
                    groupsToRemove = new string[joinedGroups.Count];
                    joinedGroups.CopyTo(groupsToRemove);
                    joinedGroups.Clear();
                }
            }
        }

        if (groupsToRemove is not null)
        {
            for (var i = 0; i < groupsToRemove.Length; i++)
            {
                await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupsToRemove[i]).ConfigureAwait(false);
            }
        }

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    /// <summary>
    /// Enrolls the authenticated calling client connection into the tenant-isolated printer group resolved from the caller's claims.
    /// </summary>
    /// <param name="printerName">The name or identifier of the printer to register.</param>
    /// <param name="branchId">An optional explicit branch identifier validated against the caller's claims.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException"><paramref name="printerName"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="HubException">The caller is unauthenticated or lacks valid tenant, company, or branch authorization.</exception>
    public async Task RegisterPrinter(string printerName, string? branchId = null)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new ArgumentException("Printer name cannot be null or whitespace.", nameof(printerName));
        }

        var scopeResult = _scopeValidator.ResolveCallerScope(Context.User, printerName, branchId);
        if (scopeResult.IsFailure)
        {
            if (_logger is not null)
            {
                _logRejectedRegistration(_logger, Context.ConnectionId, scopeResult.Error.Code, scopeResult.Error.Description, null);
            }

            throw new HubException($"Forbidden: {scopeResult.Error.Description}");
        }

        var groupName = scopeResult.Value.ToGroupName();
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted).ConfigureAwait(false);
        TrackGroupAddition(groupName);
    }

    /// <summary>
    /// Enrolls the authenticated calling client connection into the explicitly specified tenant, company, branch, and printer group after verifying caller ownership.
    /// </summary>
    /// <param name="tenantId">The owning tenant identifier.</param>
    /// <param name="companyId">The owning company identifier.</param>
    /// <param name="branchId">The owning branch identifier.</param>
    /// <param name="printerName">The target printer identifier.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException"><paramref name="printerName"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="HubException">The caller is unauthenticated or attempts cross-tenant, cross-company, or cross-branch enrollment.</exception>
    public async Task RegisterPrinterScoped(string tenantId, string companyId, string branchId, string printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            throw new ArgumentException("Printer name cannot be null or whitespace.", nameof(printerName));
        }

        var scopeResult = _scopeValidator.ValidateCaller(Context.User, tenantId, companyId, branchId, printerName);
        if (scopeResult.IsFailure)
        {
            if (_logger is not null)
            {
                _logRejectedScopedRegistration(_logger, Context.ConnectionId, scopeResult.Error.Code, scopeResult.Error.Description, null);
            }

            throw new HubException($"Forbidden: {scopeResult.Error.Description}");
        }

        var groupName = scopeResult.Value.ToGroupName();
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted).ConfigureAwait(false);
        TrackGroupAddition(groupName);
    }

    /// <summary>
    /// Removes the calling client connection from the tenant-isolated printer group resolved from the caller's claims.
    /// </summary>
    /// <param name="printerName">The name or identifier of the printer to unregister.</param>
    /// <param name="branchId">An optional explicit branch identifier validated against the caller's claims.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="HubException">The caller is unauthenticated or lacks valid tenant, company, or branch authorization.</exception>
    public async Task UnregisterPrinter(string printerName, string? branchId = null)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return;
        }

        var scopeResult = _scopeValidator.ResolveCallerScope(Context.User, printerName, branchId);
        if (scopeResult.IsFailure)
        {
            if (_logger is not null)
            {
                _logRejectedUnregistration(_logger, Context.ConnectionId, scopeResult.Error.Code, scopeResult.Error.Description, null);
            }

            throw new HubException($"Forbidden: {scopeResult.Error.Description}");
        }

        var groupName = scopeResult.Value.ToGroupName();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted).ConfigureAwait(false);
        TrackGroupRemoval(groupName);
    }

    /// <summary>
    /// Removes the calling client connection from the explicitly specified tenant, company, branch, and printer group after verifying caller ownership.
    /// </summary>
    /// <param name="tenantId">The owning tenant identifier.</param>
    /// <param name="companyId">The owning company identifier.</param>
    /// <param name="branchId">The owning branch identifier.</param>
    /// <param name="printerName">The target printer identifier.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    /// <exception cref="HubException">The caller is unauthenticated or attempts cross-tenant, cross-company, or cross-branch group modification.</exception>
    public async Task UnregisterPrinterScoped(string tenantId, string companyId, string branchId, string printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return;
        }

        var scopeResult = _scopeValidator.ValidateCaller(Context.User, tenantId, companyId, branchId, printerName);
        if (scopeResult.IsFailure)
        {
            if (_logger is not null)
            {
                _logRejectedScopedUnregistration(_logger, Context.ConnectionId, scopeResult.Error.Code, scopeResult.Error.Description, null);
            }

            throw new HubException($"Forbidden: {scopeResult.Error.Description}");
        }

        var groupName = scopeResult.Value.ToGroupName();
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, groupName, Context.ConnectionAborted).ConfigureAwait(false);
        TrackGroupRemoval(groupName);
    }

    /// <summary>
    /// Enrolls the authenticated calling client connection into the tenant-isolated printer group asynchronously.
    /// </summary>
    /// <param name="printerName">The name or identifier of the printer to register.</param>
    /// <param name="branchId">An optional explicit branch identifier validated against the caller's claims.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="ArgumentException"><paramref name="printerName"/> is <see langword="null"/> or whitespace.</exception>
    /// <exception cref="HubException">The caller is unauthenticated or lacks valid tenant, company, or branch authorization.</exception>
    public Task RegisterPrinterAsync(string printerName, string? branchId = null) =>
        RegisterPrinter(printerName, branchId);

    /// <summary>
    /// Removes the calling client connection from the tenant-isolated printer group asynchronously.
    /// </summary>
    /// <param name="printerName">The name or identifier of the printer to unregister.</param>
    /// <param name="branchId">An optional explicit branch identifier validated against the caller's claims.</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation.</returns>
    /// <exception cref="HubException">The caller is unauthenticated or lacks valid tenant, company, or branch authorization.</exception>
    public Task UnregisterPrinterAsync(string printerName, string? branchId = null) =>
        UnregisterPrinter(printerName, branchId);

    /// <summary>
    /// Formats the canonical multi-tenant SignalR printer group key:
    /// <c>tenant:{TenantId}:company:{CompanyId}:branch:{BranchId}:printer:{PrinterId}</c>.
    /// </summary>
    /// <param name="tenantId">The owning tenant identifier.</param>
    /// <param name="companyId">The owning company identifier.</param>
    /// <param name="branchId">The owning branch identifier.</param>
    /// <param name="printerName">The target printer identifier.</param>
    /// <returns>The normalized SignalR group name.</returns>
    /// <exception cref="ArgumentException">Any scope identifier is empty or contains illegal delimiter characters.</exception>
    public static string GetPrinterGroupName(string tenantId, string companyId, string branchId, string printerName)
    {
        var scopeResult = PrintAgentScope.Create(tenantId, companyId, branchId, printerName);
        if (scopeResult.IsFailure)
        {
            throw new ArgumentException(scopeResult.Error.Description);
        }

        return scopeResult.Value.ToGroupName();
    }

    private void TrackGroupAddition(string groupName)
    {
        var items = Context.Items;
        if (items is null)
        {
            return;
        }

        lock (items)
        {
            if (!items.TryGetValue(_joinedGroupsItemKey, out var existing) ||
                existing is not HashSet<string> joinedGroups)
            {
                joinedGroups = new HashSet<string>(StringComparer.Ordinal);
                items[_joinedGroupsItemKey] = joinedGroups;
            }

            joinedGroups.Add(groupName);
        }
    }

    private void TrackGroupRemoval(string groupName)
    {
        var items = Context.Items;
        if (items is null)
        {
            return;
        }

        lock (items)
        {
            if (items.TryGetValue(_joinedGroupsItemKey, out var existing) &&
                existing is HashSet<string> joinedGroups)
            {
                joinedGroups.Remove(groupName);
            }
        }
    }
}
