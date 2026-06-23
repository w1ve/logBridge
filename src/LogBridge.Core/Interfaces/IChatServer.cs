using LogBridge.Core.Events;
using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

public interface IChatServer : IDisposable
{
    int ActiveClientCount { get; }
    event EventHandler<ChatClientEventArgs> ClientConnected;
    event EventHandler<ChatClientEventArgs> ClientDisconnected;

    Task StartAsync(int port, CancellationToken ct);
    Task StopAsync();
    Task BroadcastMessageAsync(ChatMessage message);
    Task SendPrivateMessageAsync(string targetCallsign, ChatMessage message);
    IReadOnlyList<ChatMessage> GetRecentMessages(int count);
}
