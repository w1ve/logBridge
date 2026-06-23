# LogBridge — N3FJP ↔ N1MM+ Contest Logger Bridge

LogBridge is a Windows application that bridges QSO (contact) data between **N3FJP's Amateur Contact Log** and **N1MM+ Logger** in real time. When a QSO is logged in either program, it automatically appears in the other — enabling multi-operator contest stations to use both loggers simultaneously without manual data entry.

## Features

- **Bidirectional QSO routing** — N3FJP → N1MM+ and N1MM+ → N3FJP
- **Duplicate detection** — prevents echo loops with normalized callsign/band/mode matching
- **Web-based chat** — mobile-friendly chat interface for station operators (accessible from phones/tablets)
- **Desktop chat client** — Windows Forms chat for operators at logging positions
- **UDP auto-discovery** — broadcasts the web chat URL on the LAN for easy device connection
- **System tray operation** — runs minimized with full functionality
- **Configurable** — all hosts, ports, and settings in a single JSON config file

## Architecture

```
┌─────────────┐         TCP          ┌──────────────┐
│   N3FJP     │◄───────────────────►│   LogBridge   │
│  (port 1100)│    N3FJP API CMD    │               │
└─────────────┘                      │   ┌───────┐  │
                                     │   │Router │  │
┌─────────────┐    UDP (receive)     │   └───────┘  │
│   N1MM+     │────────────────────►│               │
│             │    port 12060/12061  │               │
│             │◄────────────────────│               │
│  (port 52001)│   TCP ADIF (send)   └──────────────┘
└─────────────┘
```

### N3FJP → N1MM+ Flow

1. N3FJP logs a QSO and sends an `ENTEREVENT` notification via its TCP API
2. LogBridge parses the event, extracts callsign, band, mode, exchange
3. The QSO Router checks the duplicate index — if new, formats an ADIF record
4. LogBridge connects via TCP to N1MM+ (port 52001) and sends the ADIF
5. N1MM+ logs the contact

### N1MM+ → N3FJP Flow

1. N1MM+ broadcasts a `contactinfo` UDP datagram when a QSO is logged
2. LogBridge receives the UDP on its configured listen port
3. The QSO Router checks duplicates — if new, serializes to N3FJP CMD format
4. LogBridge sends the CMD sequence via the persistent TCP connection to N3FJP
5. N3FJP logs the contact

### Echo Loop Prevention

When a QSO is routed (e.g., N3FJP → N1MM+), N1MM+ may broadcast it back on UDP. LogBridge prevents infinite loops through:

- **Duplicate Index** — every routed QSO is indexed by callsign + band + mode (normalized)
- **Mode normalization** — PH/SSB/USB/LSB all map to the same key; CW stays CW; DIG/RTTY/FT8/FT4 map together
- **Band normalization** — "20M" and "14" both normalize to "14" (MHz)
- **Pre-send indexing** — the QSO is added to the dup index BEFORE sending to avoid race conditions

## Requirements

- Windows 10/11 (x64)
- .NET 8.0 Runtime (included in self-contained builds)
- N3FJP's Amateur Contact Log (with API enabled on port 1100)
- N1MM+ Logger (with TCP logging enabled on port 52001 and UDP broadcast configured)

## Quick Start

1. **Download** the latest release from the `release/` directory
2. **Configure N1MM+**:
   - Config → Configure Ports → WSJT/JTDX Setup tab
   - Enable "JTDX / Others TCP Settings" Radio #1 (port 52001)
   - Under "Broadcast Data" tab, add LogBridge's listen port to the broadcast list
   - Restart N1MM+
3. **Configure N3FJP**:
   - Ensure the API is enabled (Setup → Application Program Interface → TCP API Enabled)
   - Default port is 1100
4. **Start LogBridge FIRST**, then start N1MM+ (important for UDP port binding)
5. Edit `bridge-config.json` if hosts/ports differ from defaults

## Configuration

All settings are in `bridge-config.json` (created with defaults on first run):

```json
{
  "N3FjpHost": "localhost",
  "N3FjpPort": 1100,
  "N1MmHost": "localhost",
  "N1MmBroadcastPort": 12060,
  "N1MmInboundPort": 52001,
  "N1MmBroadcastDestinations": ["127.0.0.1"],
  "ChatServerPort": 7300,
  "WebServerPort": 8080,
  "ReconnectIntervalSeconds": 5,
  "ContestConfigFile": "contest.json",
  "DisplayLogLevel": "Informational",
  "WebChatDiscoveryPort": 7310,
  "MyCall": "W1VE",
  "StationName": "W1VE-REMOTE",
  "SentExchange": "4A ME"
}
```

### Setting Reference

| Setting | Description | Default |
|---------|-------------|---------|
| `N3FjpHost` | IP/hostname of the N3FJP server | `localhost` |
| `N3FjpPort` | N3FJP API TCP port | `1100` |
| `N1MmHost` | IP/hostname of the N1MM+ machine (for TCP logging) | `localhost` |
| `N1MmBroadcastPort` | UDP port LogBridge listens on for N1MM+ broadcasts | `12060` |
| `N1MmInboundPort` | N1MM+ TCP port for external QSO logging (JTDX/Others) | `52001` |
| `N1MmBroadcastDestinations` | IP addresses to send UDP broadcasts to | `["127.0.0.1"]` |
| `ChatServerPort` | WebSocket port for desktop/web chat clients | `7300` |
| `WebServerPort` | HTTP port for the web chat interface | `8080` |
| `ReconnectIntervalSeconds` | Seconds between N3FJP reconnect attempts | `5` |
| `DisplayLogLevel` | Log viewer filter: `Informational` or `Debug` | `Informational` |
| `WebChatDiscoveryPort` | UDP port for broadcasting web chat URL | `7310` |
| `MyCall` | Your station callsign (used in N1MM+ contactinfo) | — |
| `StationName` | Station identifier for N1MM+ networking | — |
| `SentExchange` | Your contest exchange (e.g., "4A ME" for Field Day) | — |

### Multi-Machine Setup

When LogBridge runs on a different machine than N3FJP or N1MM+:

```json
{
  "N3FjpHost": "192.168.1.10",
  "N1MmHost": "192.168.1.20",
  "N1MmBroadcastDestinations": ["192.168.1.20"],
  "N1MmBroadcastPort": 12060
}
```

Ensure firewalls allow:
- TCP 1100 (N3FJP API)
- TCP 52001 (N1MM+ logging)
- UDP 12060 (N1MM+ broadcasts)
- TCP 7300 (Chat, if used remotely)
- TCP 8080 (Web chat, if used remotely)

## Port Binding Note

LogBridge must bind UDP port 12060 (or your configured `N1MmBroadcastPort`) to receive N1MM+ broadcasts. On the same machine, **start LogBridge before N1MM+** so it gets the port first. Alternatively, configure N1MM+ to broadcast to a different port (e.g., 12061) and set `N1MmBroadcastPort` to match.

## Building from Source

```bash
# Restore and build
dotnet build LogBridge.sln

# Run tests
dotnet test LogBridge.sln

# Publish self-contained single-file exe
dotnet publish src/LogBridge.Bridge/LogBridge.Bridge.csproj \
  --configuration Release --output publish/release
```

### Project Structure

```
LogBridge/
├── src/
│   ├── LogBridge.Core/          # Shared library: models, interfaces, services
│   ├── LogBridge.Bridge/        # Main Bridge application (Windows Forms)
│   └── LogBridge.ChatClient/    # Desktop chat client (Windows Forms)
├── tests/
│   ├── LogBridge.Tests/         # Unit + property-based tests (FsCheck)
│   └── LogBridge.IntegrationTests/  # End-to-end integration tests
├── publish/                     # Published binaries
├── bridge-config.json           # Runtime configuration
├── contest.json                 # Contest definition (Field Day default)
└── LogBridge.sln
```

### Technology Stack

- **.NET 8** / C# 12
- **Windows Forms** — UI (Designer-compatible)
- **TCP/UDP networking** — raw sockets for N3FJP and N1MM+ protocols
- **FsCheck** — property-based testing (15 properties)
- **xUnit** — test framework
- **NSubstitute** — mocking

## Contest Support

Currently optimized for **ARRL Field Day**. The `contest.json` file defines:
- Exchange fields (class + section)
- Duplicate key fields
- Valid bands and modes

Other contests can be supported by modifying `contest.json`.

## Chat System

LogBridge includes a real-time chat system for multi-op stations:

- **Web Chat** — accessible from any device at `http://<bridge-ip>:8080`
- **Desktop Client** — `LogBridge.ChatClient.exe` with auto-detection of operator callsign
- **Private messages** — use `/CALLSIGN message` format
- **Band display** — shows each operator's current band

The web chat URL is automatically broadcast on the LAN via UDP for easy discovery.

## License

MIT License. See LICENSE file.

## Credits

- N3FJP Amateur Contact Log — https://www.n3fjp.com
- N1MM+ Logger — https://n1mmwp.hamdocs.com
- WsjtxUtils — https://github.com/KC3PIB/WsjtxUtils (WSJT-X protocol reference)

## Known Limitations

- LogBridge must start before N1MM+ on the same machine (UDP port binding)
- N1MM+ TCP logging port (52001) must be enabled manually in N1MM+ config
- QSO timestamps sent to N1MM+ use current UTC time (N1MM+ rejects past-date QSOs in active contests)
- Single contest type at a time (defined in contest.json)
