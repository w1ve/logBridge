using LogBridge.Core.Enums;
using LogBridge.Core.Events;

namespace LogBridge.Core.Interfaces;

public interface IN1MmUdpAdapter : IDisposable
{
    ListenerState State { get; }
    event EventHandler<ListenerStateChangedEventArgs> StateChanged;

    Task StartListeningAsync(int port, CancellationToken ct);
    Task StopAsync();
    Task BroadcastAsync(string xmlDatagram, CancellationToken ct);
}
