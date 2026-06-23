using LogBridge.Core.Enums;
using LogBridge.Core.Models;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Unit tests for duplicate detection logic.
/// Validates: Requirements 16.2
/// </summary>
public class DuplicateIndexTests
{
    private readonly DuplicateIndex _index = new();

    private static QsoRecord CreateRecord(string callsign, string band, string mode) => new()
    {
        Callsign = callsign,
        Band = band,
        Mode = mode,
        TimestampUtc = new DateTime(2024, 6, 22, 18, 30, 0, DateTimeKind.Utc),
        Exchange = "3A CT",
        Operator = "K1XYZ",
        Source = QsoSource.N3Fjp
    };

    #region Matching Scenarios (same callsign/band/mode detected as duplicate)

    [Fact]
    public void IsDuplicate_SameCallsignBandMode_ReturnsTrue()
    {
        // Arrange
        var record = CreateRecord("W1ABC", "20M", "SSB");
        var key = new DuplicateKey("W1ABC", "20M", "SSB");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("W1ABC", "20M", "SSB");

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsDuplicate_SameCallsignDifferentCase_ReturnsTrue()
    {
        // Arrange — callsign stored uppercase, lookup with mixed case
        var record = CreateRecord("W1ABC", "20M", "CW");
        var key = new DuplicateKey("W1ABC", "20M", "CW");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("w1abc", "20M", "CW");

        // Assert
        Assert.True(result);
    }

    [Fact]
    public void IsDuplicate_MixedCaseCallsignAddedAndLookedUpUppercase_ReturnsTrue()
    {
        // Arrange — add with lowercase, lookup with uppercase
        var record = CreateRecord("n3fjp", "40M", "DIG");
        var key = new DuplicateKey("n3fjp", "40M", "DIG");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("N3FJP", "40M", "DIG");

        // Assert
        Assert.True(result);
    }

    #endregion

    #region Non-Matching Scenarios (differing callsign, band, or mode not duplicate)

    [Fact]
    public void IsDuplicate_DifferentCallsign_ReturnsFalse()
    {
        // Arrange
        var record = CreateRecord("W1ABC", "20M", "SSB");
        var key = new DuplicateKey("W1ABC", "20M", "SSB");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("W2XYZ", "20M", "SSB");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsDuplicate_DifferentBand_ReturnsFalse()
    {
        // Arrange — same callsign and mode but different band
        var record = CreateRecord("W1ABC", "20M", "SSB");
        var key = new DuplicateKey("W1ABC", "20M", "SSB");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("W1ABC", "40M", "SSB");

        // Assert
        Assert.False(result);
    }

    [Fact]
    public void IsDuplicate_DifferentMode_ReturnsFalse()
    {
        // Arrange — same callsign and band but different mode
        var record = CreateRecord("W1ABC", "20M", "SSB");
        var key = new DuplicateKey("W1ABC", "20M", "SSB");
        _index.Add(key, record);

        // Act
        var result = _index.IsDuplicate("W1ABC", "20M", "CW");

        // Assert
        Assert.False(result);
    }

    #endregion

    #region BulkLoad Tests

    [Fact]
    public void BulkLoad_PopulatesIndexCorrectly()
    {
        // Arrange
        var records = new List<QsoRecord>
        {
            CreateRecord("W1ABC", "20M", "SSB"),
            CreateRecord("K2DEF", "40M", "CW"),
            CreateRecord("N3GHI", "15M", "DIG")
        };

        // Act
        _index.BulkLoad(records);

        // Assert
        Assert.Equal(3, _index.Count);
        Assert.True(_index.IsDuplicate("W1ABC", "20M", "SSB"));
        Assert.True(_index.IsDuplicate("K2DEF", "40M", "CW"));
        Assert.True(_index.IsDuplicate("N3GHI", "15M", "DIG"));
        Assert.False(_index.IsDuplicate("W1ABC", "40M", "SSB")); // not in the loaded set
    }

    #endregion
}
