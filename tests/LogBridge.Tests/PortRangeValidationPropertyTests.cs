using FsCheck;
using FsCheck.Xunit;
using LogBridge.Core.Services;

namespace LogBridge.Tests;

/// <summary>
/// Feature: n3fjp-n1mm-bridge, Property 15: Port Range Validation
/// Validates: Requirements 13.5
/// 
/// For any integer value provided as a port configuration, the validator SHALL accept
/// the value if and only if it is in the range 1024–65535 inclusive.
/// </summary>
public class PortRangeValidationPropertyTests
{
    /// <summary>
    /// Property 15: Port Range Validation
    /// Generate random integers across full int range.
    /// Test: only values in 1024–65535 are accepted by validator.
    /// </summary>
    [Property(MaxTest = 100)]
    public bool PortsInValidRange_AreAccepted_PortsOutsideRange_AreRejected(int port)
    {
        var result = ConfigurationManager.IsValidPort(port);
        var expectedValid = port >= 1024 && port <= 65535;

        return result == expectedValid;
    }
}
