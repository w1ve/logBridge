using LogBridge.Core.Models;

namespace LogBridge.Core.Events;

public class QsoDiscardedEventArgs : EventArgs
{
    public QsoRecord Record { get; }
    public string Reason { get; }

    public QsoDiscardedEventArgs(QsoRecord record, string reason)
    {
        Record = record;
        Reason = reason;
    }
}
