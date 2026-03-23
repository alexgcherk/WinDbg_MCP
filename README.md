# WinDbg_MCP
# WinDbg MCP Server starter

This is a starter MCP server for dump analysis on Windows.

## What it does

- Opens a `.dmp` file in a debugger engine session
- Sends WinDbg/CDB commands into that session
- Captures command output
- Returns structured results through MCP tools
- Closes the session on demand

## Why CDB instead of automating the WinDbg GUI?

CDB, WinDbg, NTSD, and KD share the same underlying debugger engine (`DbgEng.dll`).
For MCP automation, CDB is much easier to run as a child process with redirected stdin/stdout.

## Tools exposed

- `open_dump_session`
- `send_windbg_command`
- `send_windbg_commands`
- `list_dump_sessions`
- `close_dump_session`

## Example MCP usage flow

1. `open_dump_session` with:
   - `dumpPath`: `C:\dumps\myapp.dmp`
   - `imagePath`: `C:\builds\MyApp\bin\Release`
2. `send_windbg_command` with `!analyze -v`
3. `send_windbg_command` with `kv`
4. For .NET dumps:
   - `.loadby sos clr`
   - or `.loadby sos coreclr`
   - then `!threads`, `!clrstack`, `!dumpheap -stat`
5. `close_dump_session`

## Build

```bash
dotnet restore
dotnet build
```

## Run

Run this as a stdio MCP server from a Windows machine that has Debugging Tools for Windows installed.

## Notes

- `imagePath` matters for many user-mode minidumps.
- Keep logs on stderr, not stdout, or MCP stdio framing will break.
- This starter kills the debugger process if a command times out, because reliable mid-command re-sync is hard.
- This code was prepared as a starter template and was not compile-tested in this environment.
