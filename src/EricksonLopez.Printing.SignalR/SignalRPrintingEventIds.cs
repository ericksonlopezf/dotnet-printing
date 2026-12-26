// Copyright © Erickson Lopez. MIT License.
using Microsoft.Extensions.Logging;

namespace EricksonLopez.Printing.SignalR;

/// <summary>
/// Provides pre-allocated logging event identifiers for SignalR print dispatching.
/// </summary>
/// <remarks>
/// Event ID range 2001–2003: Cloud-to-edge SignalR print job routing events.
/// </remarks>
public static class SignalRPrintingEventIds
{
    /// <summary>Represents the event identifier emitted when a print job dispatch to a SignalR group begins.</summary>
    public static readonly EventId DispatchStarted = new(2001, nameof(DispatchStarted));

    /// <summary>Represents the event identifier emitted when a print job is published to the SignalR hub group backplane (does not imply edge hardware receipt).</summary>
    public static readonly EventId DispatchSuccess = new(2002, nameof(DispatchSuccess));

    /// <summary>Represents the event identifier emitted when dispatching a print job to the SignalR hub backplane fails.</summary>
    public static readonly EventId DispatchFailed = new(2003, nameof(DispatchFailed));
}
