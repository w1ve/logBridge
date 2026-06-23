using LogBridge.Core.Enums;
using LogBridge.Core.Models;

namespace LogBridge.Core.Events;

public class QsoRoutedEventArgs : EventArgs
{
    public QsoRecord Record { get; }
    public RoutingDirection Direction { get; }
    public QsoSource Source { get; }
    public QsoSource Destination { get; }

    public QsoRoutedEventArgs(QsoRecord record, RoutingDirection direction, QsoSource source, QsoSource destination)
    {
        Record = record;
        Direction = direction;
        Source = source;
        Destination = destination;
    }
}

public enum RoutingDirection
{
    N3FjpToN1Mm,
    N1MmToN3Fjp
}
