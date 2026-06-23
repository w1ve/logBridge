using LogBridge.Core.Events;

namespace LogBridge.Core.Interfaces;

public interface IQsoRouter
{
    int TotalRoutedCount { get; }
    int DuplicatesDetectedCount { get; }
    int ErrorCount { get; }

    event EventHandler<QsoRoutedEventArgs> QsoRouted;
    event EventHandler<QsoDiscardedEventArgs> QsoDiscarded;

    Task StartAsync(CancellationToken ct);
    Task StopAsync();
}
