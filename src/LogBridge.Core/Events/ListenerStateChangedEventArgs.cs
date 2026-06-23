using LogBridge.Core.Enums;

namespace LogBridge.Core.Events;

public class ListenerStateChangedEventArgs : EventArgs
{
    public ListenerState PreviousState { get; }
    public ListenerState NewState { get; }

    public ListenerStateChangedEventArgs(ListenerState previousState, ListenerState newState)
    {
        PreviousState = previousState;
        NewState = newState;
    }
}
