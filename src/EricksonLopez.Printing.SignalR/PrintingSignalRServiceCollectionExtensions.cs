// Copyright © Erickson Lopez. MIT License.
using System;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Provides extension methods for registering tenant-isolated SignalR printing services in Microsoft Dependency Injection.
/// </summary>
public static class PrintingSignalRServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="ITenantPrintScopeValidator"/>, <see cref="IHubPrinterDispatcher"/>, and SignalR dependencies in the service collection.
    /// </summary>
    /// <remarks>
    /// Uses <c>TryAddSingleton</c> for <see cref="ITenantPrintScopeValidator"/> and <see cref="IHubPrinterDispatcher"/>,
    /// so repeated calls preserve prior custom registrations while configuring <see cref="PrinterHubOptions"/>.
    /// </remarks>
    /// <param name="services">The service collection to configure.</param>
    /// <param name="configure">An optional delegate to configure <see cref="PrinterHubOptions"/>.</param>
    /// <returns>The configured service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is <see langword="null"/>.</exception>
    public static IServiceCollection AddPrintingSignalR(
        this IServiceCollection services,
        Action<PrinterHubOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        if (configure is not null)
        {
            services.Configure(configure);
        }
        else
        {
            services.AddOptions<PrinterHubOptions>();
        }

        services.AddSignalR();
        services.TryAddSingleton<ITenantPrintScopeValidator, ClaimsTenantPrintScopeValidator>();
        services.TryAddSingleton<IHubPrinterDispatcher>(sp =>
            new HubPrinterDispatcher(
                sp.GetRequiredService<IHubContext<PrinterHub, IPrinterHubClient>>(),
                sp.GetService<TimeProvider>(),
                sp.GetService<IOptions<PrinterHubOptions>>(),
                sp.GetService<ILogger<HubPrinterDispatcher>>()));
        return services;
    }
}
