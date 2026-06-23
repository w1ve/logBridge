using LogBridge.Core.Enums;

namespace LogBridge.Core.Events;

public class ConnectionStateChangedEventArgs : EventArgs
{
    public ConnectionState PreviousState { get; }
    public ConnectionState NewState { get; }
    public string Endpoint { get; }

    public ConnectionStateChangedEventArgs(ConnectionState previousState, ConnectionState newState, string endpoint)
    {
        PreviousState = previousState;
        NewState = newState;
        Endpoint = endpoint;
    }
}
