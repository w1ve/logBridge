using LogBridge.Core.Enums;
using LogBridge.Core.Models;

namespace LogBridge.Core.Interfaces;

public interface IQsoSerializer
{
    ParseResult<QsoRecord> ParseN1MmXml(string xml, N1MmMessageType expectedType);
    ParseResult<QsoRecord> ParseN3FjpCommand(string command);
    string SerializeToN1MmXml(QsoRecord record, N1MmMessageType type);
    string SerializeToN1MmXml(QsoRecord record, N1MmMessageType type, BridgeConfiguration? config);
    string SerializeToN3FjpCommand(QsoRecord record, N3FjpCommandType type);
    string SerializeToN3FjpFieldFormat(QsoRecord record, N3FjpCommandType type);
    string SerializeToN1MmAdif(QsoRecord record);
}
