using System.Collections.Concurrent;
using LogBridge.Core.Interfaces;
using LogBridge.Core.Models;

namespace LogBridge.Core.Services;

/// <summary>
/// Thread-safe in-memory index of logged QSOs for O(1) duplicate detection.
/// Uses ConcurrentDictionary keyed by (Callsign uppercase, Band, Mode).
/// </summary>
public class DuplicateIndex : IDuplicateIndex
{
    private readonly ConcurrentDictionary<DuplicateKey, QsoRecord> _index = new();

    /// <inheritdoc />
    public int Count => _index.Count;

    /// <inheritdoc />
    public bool IsDuplicate(string callsign, string band, string mode)
    {
        var key = new DuplicateKey(callsign, band, mode);
        return _index.ContainsKey(key);
    }

    /// <inheritdoc />
    public void Add(DuplicateKey key, QsoRecord record)
    {
        _index.TryAdd(key, record);
    }

    /// <inheritdoc />
    public bool TryUpdate(DuplicateKey oldKey, DuplicateKey newKey, QsoRecord record)
    {
        if (oldKey == newKey)
        {
            // Same key — just update the value in place
            _index[oldKey] = record;
            return true;
        }

        // Different key — remove old entry and add new one
        if (_index.TryRemove(oldKey, out _))
        {
            _index[newKey] = record;
            return true;
        }

        return false;
    }

    /// <inheritdoc />
    public bool Remove(DuplicateKey key)
    {
        return _index.TryRemove(key, out _);
    }

    /// <inheritdoc />
    public void Clear()
    {
        _index.Clear();
    }

    /// <inheritdoc />
    public void BulkLoad(IEnumerable<QsoRecord> records)
    {
        Clear();
        foreach (var record in records)
        {
            var key = new DuplicateKey(record.Callsign, record.Band, record.Mode);
            _index.TryAdd(key, record);
        }
    }
}
