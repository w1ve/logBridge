using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

public interface IContestConfig
{
    string ContestName { get; }
    IReadOnlyList<string> ExchangeFields { get; }
    IReadOnlyList<string> DuplicateKeyFields { get; }
    IReadOnlyDictionary<string, BandDefinition> Bands { get; }
    IReadOnlyList<string> Modes { get; }
    bool Validate(out IReadOnlyList<string> errors);
}
