using LogBridge.Core.Models;

namespace LogBridge.Core.Events;

public class ChatClientEventArgs : EventArgs
{
    public ChatClientRegistration Registration { get; }

    public ChatClientEventArgs(ChatClientRegistration registration)
    {
        Registration = registration;
    }
}
