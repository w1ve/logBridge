using LogBridge.Core.Enums;
using LogBridge.Core.Events;
using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

public interface IN3FjpTcpAdapter : IDisposable
{
    ConnectionState State { get; }
    event EventHandler<ConnectionStateChangedEventArgs> StateChanged;

    Task ConnectAsync(string host, int port, CancellationToken ct);
    Task DisconnectAsync();
    Task SendCommandAsync(string command, CancellationToken ct);
    Task<IReadOnlyList<QsoRecord>> SynchronizeLogAsync(CancellationToken ct);
}
