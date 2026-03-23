# WinDbg MCP Server

A **Model Context Protocol (MCP) server** that lets an AI assistant drive Windows crash dump analysis via [CDB / Debugging Tools for Windows](https://learn.microsoft.com/en-us/windows-hardware/drivers/debugger/debugger-download-tools). The AI opens a `.dmp` file, issues WinDbg-style commands, reads the output, and reasons about it — all without leaving the chat.

[![Build](https://img.shields.io/badge/build-.NET%208-blue)](windbg-mcp-server/WinDbgMcpServer.csproj)
[![License: MIT](https://img.shields.io/badge/license-MIT-green)](LICENSE)

---

## Table of Contents

1. [How It Works](#how-it-works)
2. [Prerequisites](#prerequisites)
3. [Project Structure](#project-structure)
4. [Configuration](#configuration)
5. [Connecting to an AI Client](#connecting-to-an-ai-client)
6. [MCP Tool Reference](#mcp-tool-reference)
7. [Typical AI Debugging Workflow](#typical-ai-debugging-workflow)
8. [Build and Run](#build-and-run)
9. [Testing](#testing)
10. [Memory Analysis Runbook](#memory-analysis-runbook)
11. [License](#license)

---

## How It Works

```
AI Client (Claude / Copilot / etc.)
        │  MCP JSON-RPC over stdio
        ▼
WinDbgMcpServer.exe
        │  stdin/stdout pipes
        ▼
cdb.exe  ──opens──►  your.dmp
        │
        └─ .echo marker; <command>; .echo marker
              captures output between markers
              returns structured JSON to AI
```

The server is a **stdio MCP server** built on the [ModelContextProtocol .NET SDK](https://github.com/modelcontextprotocol/csharp-sdk). It spawns `cdb.exe` as a child process with stdin/stdout redirected. Each debugger command is wrapped in unique `.echo` markers so output can be captured reliably even when CDB produces banner text and prompts.

**Why CDB instead of automating the WinDbg GUI?**  
CDB, WinDbg, NTSD, and KD all share the same underlying `DbgEng.dll` engine. CDB is a pure command-line tool — easy to spawn, pipe, and script. The GUI adds no analytical value for automated analysis.

---

## Prerequisites

| Requirement | Where to get it |
|---|---|
| **Windows 10/11 x64** | — |
| **.NET 8 SDK or Runtime** | [dot.net](https://dotnet.microsoft.com/download) |
| **Debugging Tools for Windows** (contains `cdb.exe`) | [WinDbg from the Microsoft Store](https://apps.microsoft.com/detail/9pgjgd53tn86) *(recommended)* or [Windows SDK / WDK](https://learn.microsoft.com/en-us/windows-hardware/drivers/download-the-wdk) |

### Verifying CDB is installed

```powershell
# Store install (version number varies):
& "C:\Program Files\WindowsApps\Microsoft.WinDbg_*\amd64\cdb.exe" -version

# WDK install:
& "C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe" -version
```

The server **auto-discovers** `cdb.exe` from both install locations. You only need to set `PreferredCdbPath` if your install is non-standard (see [Configuration](#configuration)).

---

## Project Structure

```
WinDbg_MCP/
├── windbg-mcp-server/          # The MCP server executable
│   ├── Program.cs              # Host setup, DI wiring
│   ├── appsettings.json        # Default configuration
│   ├── Debugger/
│   │   ├── CdbLocator.cs       # Auto-discovers cdb.exe with glob expansion
│   │   ├── CdbSession.cs       # Wraps a live cdb.exe process; marker-based I/O
│   │   ├── CdbSessionFactory.cs
│   │   ├── SessionRegistry.cs  # Thread-safe session store (ISessionRegistry)
│   │   ├── DebuggerOptions.cs  # Typed config model
│   │   ├── ICdbSessionFactory.cs
│   │   └── ISessionRegistry.cs
│   └── Tools/
│       └── DumpDebuggerTools.cs  # Five MCP tools exposed to the AI
│
├── FakeCdb/                    # Scriptable cdb.exe stub for tests
│   └── Program.cs              # Reads responses from FAKECDB_SCRIPT env var
│
├── WinDbgMcpServer.Tests/
│   ├── Unit/                   # Pure unit tests (no process spawning)
│   ├── Integration/            # CdbSession + MCP tools tests against FakeCdb
│   │   ├── RealCdbFixture.cs   # Shared fixture for real-CDB tests
│   │   ├── RealCdbSessionTests.cs
│   │   └── RealMcpToolsTests.cs
│   └── Helpers/
│       ├── FakeCdbLocator.cs   # Points CdbLocator at FakeCdb.exe
│       └── FakeSessionFactory.cs
│
└── docs/
    └── cdb-dotnet-huge-memory-allocation-runbook.md
```

---

## Configuration

Settings live in `windbg-mcp-server/appsettings.json` and can be overridden via environment variables with the prefix `WINDBG_MCP__` (double underscore).

| Setting | Default | Description |
|---|---|---|
| `PreferredCdbPath` | *(empty — auto-discover)* | Full path to `cdb.exe`. Set only if auto-discovery fails. |
| `DefaultSymbolPath` | `srv*C:\Symbols*https://msdl.microsoft.com/download/symbols` | Symbol path passed to CDB via `-y`. Add your own server with semicolons. |
| `DefaultCommandTimeoutSeconds` | `30` | Seconds to wait for a single command before killing the session. |
| `StartupTimeoutSeconds` | `45` | Seconds allowed for CDB to start and load the dump. Increase for large dumps or slow symbol servers. |
| `MaxCapturedLinesPerCommand` | `4000` | Maximum output lines captured per command. Responses beyond this limit set `OutputTruncated = true`. |

**Example: override via environment variable**

```powershell
$env:WINDBG_MCP__PreferredCdbPath = "C:\Tools\cdb.exe"
$env:WINDBG_MCP__DefaultCommandTimeoutSeconds = "120"
```

**Example: custom symbol path in appsettings.json**

```json
"DefaultSymbolPath": "srv*C:\\Symbols*https://msdl.microsoft.com/download/symbols;C:\\MyApp\\Symbols"
```

---

## Connecting to an AI Client

The server communicates over **stdio** using the MCP protocol. Build it first:

```powershell
cd windbg-mcp-server
dotnet publish -c Release -o publish\
```

### Claude Desktop (`claude_desktop_config.json`)

```json
{
  "mcpServers": {
    "windbg": {
      "command": "C:\\Repos\\WinDbg_MCP\\windbg-mcp-server\\publish\\WinDbgMcpServer.exe",
      "args": []
    }
  }
}
```

### VS Code (`.vscode/mcp.json`)

```json
{
  "servers": {
    "windbg": {
      "type": "stdio",
      "command": "C:\\Repos\\WinDbg_MCP\\windbg-mcp-server\\publish\\WinDbgMcpServer.exe"
    }
  }
}
```

### GitHub Copilot CLI / any MCP-capable host

Pass `--server` (or equivalent) with the path to `WinDbgMcpServer.exe`. All logs go to **stderr** so stdout stays clean for MCP protocol framing.

---

## MCP Tool Reference

### `open_dump_session`

Opens a `.dmp` file in a new CDB session. Returns a `sessionId` for all subsequent commands.

| Parameter | Required | Description |
|---|---|---|
| `dumpPath` | ✅ | Absolute path to the `.dmp` file. |
| `symbolPath` | ☐ | Symbol path. Falls back to `DefaultSymbolPath` from config. |
| `imagePath` | ☐ | Executable image search path. Critical for user-mode minidumps when you have the binaries. |
| `startupCommands` | ☐ | Commands to run immediately after loading, e.g. `[".loadby sos coreclr"]` for .NET dumps. |

**Returns** `OpenDumpSessionResponse`:
- `sessionId` — use this in all subsequent tool calls
- `dumpPath` — echoed back for confirmation
- `initialOutput` — output of `vertarget; lm` run at startup
- `createdUtc` — session creation timestamp

---

### `send_windbg_command`

Runs a single WinDbg/CDB command in an existing session.

| Parameter | Required | Description |
|---|---|---|
| `sessionId` | ✅ | ID from `open_dump_session`. |
| `command` | ✅ | Debugger command, e.g. `!analyze -v`, `kv`, `!dumpheap -stat`. |
| `timeoutSeconds` | ☐ | Override the default command timeout for slow commands. |

**Returns** `CommandResponse`:
- `output` — captured console text
- `hadOutput` — whether any output was produced
- `outputTruncated` — true if output exceeded `MaxCapturedLinesPerCommand`

---

### `send_windbg_commands`

Runs a list of commands in sequence. Useful for multi-step analysis without repeated round-trips.

| Parameter | Required | Description |
|---|---|---|
| `sessionId` | ✅ | ID from `open_dump_session`. |
| `commands` | ✅ | Ordered array of commands to run. |
| `timeoutSecondsPerCommand` | ☐ | Timeout applied to each individual command. |

**Returns** `CommandBatchResponse` — a list of `CommandResponse` objects, one per command, in order.

---

### `list_dump_sessions`

Returns the IDs of all currently open debugger sessions. Useful for multi-dump workflows or recovering after a disconnect.

**Returns** `SessionListResponse` — sorted list of `sessionId` strings.

---

### `close_dump_session`

Cleanly closes a session. Sends the `q` command to CDB and waits up to 5 seconds before force-killing.

| Parameter | Required | Description |
|---|---|---|
| `sessionId` | ✅ | ID from `open_dump_session`. |

**Returns** `CloseSessionResponse`:
- `closed` — `true` if the session existed and was removed

---

## Typical AI Debugging Workflow

### Crash analysis (any application)

```
open_dump_session  dumpPath="C:\Temp\myapp.dmp"
send_windbg_command  command=".exr -1"          ← last exception record
send_windbg_command  command="!analyze -v"       ← automated crash analysis
send_windbg_command  command="kv"                ← stack with frame pointers
close_dump_session
```

### .NET memory investigation

```
open_dump_session
    dumpPath="C:\Temp\myapp.dmp"
    startupCommands=[".loadby sos coreclr"]      ← load SOS for .NET Core
send_windbg_command  command="!eeheap -gc"        ← managed heap summary
send_windbg_command  command="!dumpheap -stat"    ← objects ranked by total size
send_windbg_command  command="!dumpheap -mt <MethodTable of dominant type>"
send_windbg_command  command="!do <address>"      ← inspect a specific object
send_windbg_command  command="!gcroot <address>"  ← find what keeps it alive
close_dump_session
```

### Multi-command batch (efficient for triage)

```
send_windbg_commands  commands=[
    "vertarget",
    ".exr -1",
    ".ecxr",
    "!analyze -v",
    "~* kv"
]
```

---

## Build and Run

```powershell
# Restore & build everything (server + tests)
dotnet build

# Run the server directly (useful for testing with an MCP client)
cd windbg-mcp-server
dotnet run

# Publish a self-contained executable
dotnet publish -c Release -o publish\
```

> **Note:** All diagnostic logging goes to **stderr**. Keep stdout clean — the MCP stdio transport uses it exclusively for JSON-RPC frames.

---

## Testing

The project has **57 tests** organized in three layers:

| Layer | Count | Description |
|---|---|---|
| **Unit** | 17 | Tests for `CdbLocator`, `DebuggerOptions`, `SessionRegistry`, `DumpDebuggerTools` — no process spawning |
| **Integration (FakeCdb)** | 20 | Tests against `FakeCdb.exe`, a scriptable stub. Run anywhere, no WinDbg required. |
| **Integration (Real CDB)** | 20 | Tests against a real `.dmp` file. Skip gracefully when CDB or the dump is unavailable. |

### Running all tests

```powershell
dotnet test
# 37 pass, 20 skip (real-CDB tests skip when no dump is configured)
```

### Running real-CDB integration tests

Point the tests at any `.NET` full-memory dump:

```powershell
$env:WINDBG_MCP_TEST_DUMP = "C:\Temp\myapp.dmp"
dotnet test --filter "FullyQualifiedName~RealCdb|FullyQualifiedName~RealMcp"
# All 20 real-CDB tests run and pass
```

The `WINDBG_MCP_TEST_DUMP` environment variable is the only configuration needed. Tests detect `cdb.exe` automatically using the same `CdbLocator` logic as the server.

### FakeCdb stub

`FakeCdb/` is a lightweight `cdb.exe` replacement used by integration tests. It reads a script file (set via `FAKECDB_SCRIPT` environment variable) and replays canned responses. This lets integration tests verify the full session lifecycle — startup, marker-based command dispatch, timeout handling, and session disposal — without needing a real dump or Debugging Tools.

---

## Memory Analysis Runbook

`docs/cdb-dotnet-huge-memory-allocation-runbook.md` is a comprehensive step-by-step guide for diagnosing large memory allocations in .NET process dumps. It covers:

- **Triage**: `!analyze -v`, exception records, thread stacks
- **Managed heap overview**: `!eeheap -gc`, LOH vs SOH interpretation
- **Heap composition**: `!dumpheap -stat`, identifying dominant types
- **Object inspection**: `!do`, `!dumpheap -mt`, reading collection `_size` fields
- **GC root tracing**: `!gcroot`, task-closure root patterns
- **Struct field reading**: using `dd` to read embedded value types when `!do` fails
- **Root cause patterns**: multiplicative object explosion, per-instance infrastructure proliferation, LOH fragmentation, and more
- **CDB scripting**: running multi-command scripts with `-cf` without reopening the dump
- **Decision checklist** and notes template for structured investigation

---

## License

MIT — Copyright (c) 2026 Alex Cherkasov. See [LICENSE](LICENSE) for details.
