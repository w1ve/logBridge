using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

public interface IDuplicateIndex
{
    bool IsDuplicate(string callsign, string band, string mode);
    void Add(DuplicateKey key, QsoRecord record);
    bool TryUpdate(DuplicateKey oldKey, DuplicateKey newKey, QsoRecord record);
    bool Remove(DuplicateKey key);
    int Count { get; }
    void Clear();
    void BulkLoad(IEnumerable<QsoRecord> records);
}
