namespace LogBridge.Core.Interfaces;

public interface IWebServer : IDisposable
{
    Task StartAsync(int port, CancellationToken ct);
    Task StopAsync();

    /// <summary>
    /// Gets the web server's accessible URL after startup.
    /// Returns the URL using the machine's LAN IP address, or empty string if not started.
    /// </summary>
    string ServerUrl { get; }
}
