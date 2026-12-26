// Copyright © Erickson Lopez. MIT License.

namespace EricksonLopez.Printing;

/// <summary>
/// Specifies configuration options for connecting to a network printer over raw TCP sockets.
/// </summary>
public sealed class TcpPrinterClientOptions
{
    /// <summary>
    /// Gets or sets the target printer IP address or hostname.
    /// </summary>
    /// <value>A non-empty hostname or IP address string. The default value is <c>"127.0.0.1"</c>.</value>
    public string Host { get; set; } = "127.0.0.1";

    /// <summary>
    /// Gets or sets the raw TCP socket port number.
    /// </summary>
    /// <value>A TCP port number in the range <c>1</c> to <c>65535</c>. The default value is <c>9100</c>.</value>
    public int Port { get; set; } = 9100;

    /// <summary>
    /// Gets or sets the socket connect and write timeout in milliseconds.
    /// </summary>
    /// <value>A positive duration in milliseconds. The default value is <c>5000</c> milliseconds.</value>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>
    /// Gets or sets a value indicating whether to disable Nagle's algorithm (<c>TCP_NODELAY</c>) to minimize transmission latency.
    /// </summary>
    /// <value><see langword="true"/> to disable Nagle's algorithm; otherwise, <see langword="false"/>. The default value is <see langword="true"/>.</value>
    public bool NoDelay { get; set; } = true;

    /// <summary>
    /// Gets or sets the socket linger time in seconds to control socket closure behavior.
    /// </summary>
    /// <value>
    /// A linger duration in seconds up to <c>65535</c> (<c>0</c> enables immediate reset/close behavior; negative values leave <c>LingerState</c> unconfigured).
    /// The default value is <c>0</c> seconds.
    /// </value>
    public int LingerSeconds { get; set; }
}
