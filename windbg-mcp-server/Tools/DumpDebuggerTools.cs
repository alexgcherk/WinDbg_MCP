// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using ModelContextProtocol.Server;
using System.ComponentModel;
using WinDbgMcpServer.Debugger;

namespace WinDbgMcpServer.Tools;

[McpServerToolType]
public sealed class DumpDebuggerTools
{
    private readonly ISessionRegistry _registry;
    private readonly ICdbSessionFactory _factory;
    private readonly DebuggerOptions _options;

    public DumpDebuggerTools(ISessionRegistry registry, ICdbSessionFactory factory, DebuggerOptions options)
    {
        _registry = registry;
        _factory = factory;
        _options = options;
    }

    [McpServerTool(Name = "open_dump_session", Title = "Open dump in WinDbg engine", UseStructuredContent = true, ReadOnly = false, OpenWorld = false)]
    [Description("Opens a dump file in a CDB/WinDbg engine session and returns a session id for later commands. Prefer passing imagePath for user-mode minidumps when binaries are available.")]
    public async Task<OpenDumpSessionResponse> OpenDumpSessionAsync(
        [Description("Absolute path to the .dmp file on the local machine.")] string dumpPath,
        [Description("Optional symbol path. Example: srv*C:\\Symbols*https://msdl.microsoft.com/download/symbols")] string? symbolPath = null,
        [Description("Optional executable image path for user-mode minidumps. Can be a semicolon-separated search path.")] string? imagePath = null,
        [Description("Optional startup debugger commands to run after the dump opens. Example: .loadby sos clr")] string[]? startupCommands = null,
        CancellationToken cancellationToken = default)
    {
        var session = await _factory.CreateAsync(dumpPath, symbolPath, imagePath, startupCommands, cancellationToken);
        _registry.Add(session);

        DebuggerCommandResult banner;
        try
        {
            banner = await session.ExecuteAsync("vertarget; lm", TimeSpan.FromSeconds(_options.DefaultCommandTimeoutSeconds), cancellationToken);
        }
        catch
        {
            await _registry.RemoveAndDisposeAsync(session.SessionId);
            throw;
        }

        return new OpenDumpSessionResponse(
            session.SessionId,
            dumpPath,
            banner.Output,
            session.CreatedUtc);
    }

    [McpServerTool(Name = "send_windbg_command", Title = "Run debugger command", UseStructuredContent = true, ReadOnly = true, OpenWorld = false)]
    [Description("Runs a single WinDbg/CDB command inside an existing session and returns captured console output.")]
    public async Task<CommandResponse> SendWinDbgCommandAsync(
        [Description("Session id returned by open_dump_session.")] string sessionId,
        [Description("Debugger command to execute, such as !analyze -v, kv, lm, !threads, or !clrstack.")] string command,
        [Description("Optional timeout in seconds for this command.")] int? timeoutSeconds = null,
        CancellationToken cancellationToken = default)
    {
        var session = _registry.Get(sessionId);
        var timeout = TimeSpan.FromSeconds(timeoutSeconds.GetValueOrDefault(_options.DefaultCommandTimeoutSeconds));
        var result = await session.ExecuteAsync(command, timeout, cancellationToken);

        return new CommandResponse(sessionId, result.Command, result.Output, result.HadOutput, result.OutputTruncated);
    }

    [McpServerTool(Name = "send_windbg_commands", Title = "Run debugger command batch", UseStructuredContent = true, ReadOnly = true, OpenWorld = false)]
    [Description("Runs multiple WinDbg/CDB commands in sequence inside an existing session and returns the output of each command.")]
    public async Task<CommandBatchResponse> SendWinDbgCommandsAsync(
        [Description("Session id returned by open_dump_session.")] string sessionId,
        [Description("Commands to run in order.")] string[] commands,
        [Description("Optional timeout in seconds per command.")] int? timeoutSecondsPerCommand = null,
        CancellationToken cancellationToken = default)
    {
        var session = _registry.Get(sessionId);
        var timeout = TimeSpan.FromSeconds(timeoutSecondsPerCommand.GetValueOrDefault(_options.DefaultCommandTimeoutSeconds));
        var results = new List<CommandResponse>();

        foreach (var command in commands)
        {
            var result = await session.ExecuteAsync(command, timeout, cancellationToken);
            results.Add(new CommandResponse(sessionId, result.Command, result.Output, result.HadOutput, result.OutputTruncated));
        }

        return new CommandBatchResponse(sessionId, results);
    }

    [McpServerTool(Name = "list_dump_sessions", Title = "List open debugger sessions", UseStructuredContent = true, ReadOnly = true, OpenWorld = false)]
    [Description("Lists open debugger session ids currently held by the MCP server.")]
    public SessionListResponse ListDumpSessions()
        => new(_registry.SessionIds.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray());

    [McpServerTool(Name = "close_dump_session", Title = "Close debugger session", UseStructuredContent = true, ReadOnly = false, OpenWorld = false)]
    [Description("Closes a previously opened dump debugging session.")]
    public async Task<CloseSessionResponse> CloseDumpSessionAsync(
        [Description("Session id returned by open_dump_session.")] string sessionId)
    {
        var removed = await _registry.RemoveAndDisposeAsync(sessionId);
        return new CloseSessionResponse(sessionId, removed);
    }
}

public sealed record OpenDumpSessionResponse(
    string SessionId,
    string DumpPath,
    string InitialOutput,
    DateTimeOffset CreatedUtc);

public sealed record CommandResponse(
    string SessionId,
    string Command,
    string Output,
    bool HadOutput,
    bool OutputTruncated);

public sealed record CommandBatchResponse(
    string SessionId,
    IReadOnlyList<CommandResponse> Results);

public sealed record SessionListResponse(
    IReadOnlyList<string> SessionIds);

public sealed record CloseSessionResponse(
    string SessionId,
    bool Closed);
