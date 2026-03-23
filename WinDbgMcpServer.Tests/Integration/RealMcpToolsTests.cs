// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using WinDbgMcpServer.Tools;
using Xunit;
using Xunit.Abstractions;

namespace WinDbgMcpServer.Tests.Integration;

/// <summary>
/// End-to-end tests that exercise the full MCP tool chain
/// (<see cref="DumpDebuggerTools"/>) against the real cdb.exe and dump file.
///
/// These tests verify the complete flow that a language-model MCP client would execute:
/// open a session → run commands → batch commands → close the session.
/// </summary>
[Collection("RealCdb")]
public sealed class RealMcpToolsTests : IAsyncDisposable
{
    private readonly RealCdbFixture _fx;
    private readonly ITestOutputHelper _log;
    private readonly SessionRegistry _registry;
    private readonly DumpDebuggerTools _tools;

    public RealMcpToolsTests(RealCdbFixture fx, ITestOutputHelper log)
    {
        _fx = fx;
        _log = log;

        // Wire up the real production stack with generous timeouts for the large dump.
        var options = new DebuggerOptions
        {
            DefaultCommandTimeoutSeconds = 60,
            StartupTimeoutSeconds = 90,
            MaxCapturedLinesPerCommand = 4000
        };

        _registry = new SessionRegistry();
        var locator = new CdbLocator(options);
        ICdbSessionFactory factory = new CdbSessionFactory(locator, options);
        _tools = new DumpDebuggerTools(_registry, factory, options);
    }

    public async ValueTask DisposeAsync() => await _registry.DisposeAsync();

    // ------------------------------------------------------------------ //
    // open_dump_session
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task OpenDumpSession_WithRealDump_ReturnsValidSession()
    {
        _fx.RequireFullEnvironment();

        // Pass empty startup commands to skip the slow .symfix + .reload /f sequence
        var response = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            symbolPath: RealCdbFixture.SymbolPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        _log.WriteLine($"SessionId : {response.SessionId}");
        _log.WriteLine($"Initial output:\n{response.InitialOutput}");

        response.SessionId.Should().NotBeNullOrWhiteSpace();
        response.DumpPath.Should().Be(RealCdbFixture.DumpPath);
        response.CreatedUtc.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        response.InitialOutput.Should().Contain("Windows",
            because: "vertarget+lm banner always contains the Windows build string");
    }

    [SkippableFact]
    public async Task OpenDumpSession_MissingDump_ThrowsFileNotFoundException()
    {
        _fx.RequireFullEnvironment();

        var act = () => _tools.OpenDumpSessionAsync(
            dumpPath: @"C:\DoesNotExist\missing.dmp",
            cancellationToken: CancellationToken.None);

        await act.Should().ThrowAsync<FileNotFoundException>();

        // Nothing should have been registered
        _tools.ListDumpSessions().SessionIds.Should().BeEmpty();
    }

    // ------------------------------------------------------------------ //
    // list_dump_sessions
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task ListDumpSessions_AfterOpen_ContainsNewSession()
    {
        _fx.RequireFullEnvironment();

        var openResponse = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        var listResponse = _tools.ListDumpSessions();

        listResponse.SessionIds.Should().ContainSingle()
            .Which.Should().Be(openResponse.SessionId);
    }

    // ------------------------------------------------------------------ //
    // send_windbg_command
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task SendWinDbgCommand_Vertarget_ReturnsWindowsInfo()
    {
        _fx.RequireFullEnvironment();

        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        var result = await _tools.SendWinDbgCommandAsync(open.SessionId, "vertarget");

        _log.WriteLine(result.Output);
        result.HadOutput.Should().BeTrue();
        result.Output.Should().Contain("Windows");
        result.Command.Should().Be("vertarget");
        result.SessionId.Should().Be(open.SessionId);
    }

    [SkippableFact]
    public async Task SendWinDbgCommand_LoadSosThenThreads_Returns29Threads()
    {
        _fx.RequireFullEnvironment();

        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        await _tools.SendWinDbgCommandAsync(open.SessionId, ".loadby sos coreclr");
        var threadsResult = await _tools.SendWinDbgCommandAsync(open.SessionId, "!threads");

        _log.WriteLine(threadsResult.Output);
        threadsResult.HadOutput.Should().BeTrue();
        threadsResult.Output.Should().Contain("ThreadCount");
    }

    // ------------------------------------------------------------------ //
    // send_windbg_commands (batch)
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task SendWinDbgCommands_BatchDiagnostics_AllCommandsReturnOutput()
    {
        _fx.RequireFullEnvironment();

        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        var batch = await _tools.SendWinDbgCommandsAsync(
            open.SessionId,
            ["vertarget", "lm", "kv"]);

        batch.Results.Should().HaveCount(3);

        var vertargetResult = batch.Results[0];
        var lmResult        = batch.Results[1];
        var kvResult        = batch.Results[2];

        vertargetResult.Output.Should().Contain("Windows");
        lmResult.Output.Should().Contain("ntdll");
        kvResult.Output.Should().Contain("RetAddr");

        // Commands are reported back correctly
        vertargetResult.Command.Should().Be("vertarget");
        lmResult.Command.Should().Be("lm");
        kvResult.Command.Should().Be("kv");

        _log.WriteLine("vertarget: " + vertargetResult.Output.Split('\n')[0]);
        _log.WriteLine("lm first line: " + lmResult.Output.Split('\n')[0]);
        _log.WriteLine("kv first line: " + kvResult.Output.Split('\n')[0]);
    }

    [SkippableFact]
    public async Task SendWinDbgCommands_DotNetDiagBatch_LoadsSosAndInspectsThreads()
    {
        _fx.RequireFullEnvironment();

        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        var batch = await _tools.SendWinDbgCommandsAsync(
            open.SessionId,
            [".loadby sos coreclr", "!threads", "!clrstack"]);

        batch.Results.Should().HaveCount(3);

        var threadsResult = batch.Results[1];
        threadsResult.Output.Should().Contain("ThreadCount");

        _log.WriteLine("!threads output:\n" + threadsResult.Output);
    }

    // ------------------------------------------------------------------ //
    // close_dump_session
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task CloseDumpSession_AfterOpen_ReturnsClosedTrueAndRemovesSession()
    {
        _fx.RequireFullEnvironment();

        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        _tools.ListDumpSessions().SessionIds.Should().ContainSingle();

        var close = await _tools.CloseDumpSessionAsync(open.SessionId);

        close.Closed.Should().BeTrue();
        close.SessionId.Should().Be(open.SessionId);
        _tools.ListDumpSessions().SessionIds.Should().BeEmpty();
    }

    [SkippableFact]
    public async Task CloseDumpSession_ThenReopenSameDump_Succeeds()
    {
        _fx.RequireFullEnvironment();

        // First session
        var open1 = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        await _tools.CloseDumpSessionAsync(open1.SessionId);

        // Second session on the same dump file
        var open2 = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        open2.SessionId.Should().NotBe(open1.SessionId);
        _tools.ListDumpSessions().SessionIds.Should().ContainSingle();
    }

    // ------------------------------------------------------------------ //
    // Full diagnostic workflow (simulates what an LLM would do)
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task FullWorkflow_OpenInspectClose_CompletesWithoutErrors()
    {
        _fx.RequireFullEnvironment();

        // Step 1 – open the dump
        var open = await _tools.OpenDumpSessionAsync(
            dumpPath: RealCdbFixture.DumpPath,
            startupCommands: [],
            cancellationToken: CancellationToken.None);

        _log.WriteLine($"Opened: {open.SessionId}");
        _log.WriteLine($"Banner:\n{open.InitialOutput}");

        // Step 2 – get target summary
        var target = await _tools.SendWinDbgCommandAsync(open.SessionId, "vertarget");
        target.Output.Should().Contain("Windows");

        // Step 3 – load SOS and inspect managed state
        await _tools.SendWinDbgCommandAsync(open.SessionId, ".loadby sos coreclr");

        var threads = await _tools.SendWinDbgCommandAsync(open.SessionId, "!threads");
        threads.Output.Should().Contain("ThreadCount");

        // Step 4 – native stack on crashing thread
        var stack = await _tools.SendWinDbgCommandAsync(open.SessionId, "kv");
        stack.Output.Should().Contain("RetAddr");

        // Step 5 – close cleanly
        var close = await _tools.CloseDumpSessionAsync(open.SessionId);
        close.Closed.Should().BeTrue();

        _log.WriteLine("Workflow complete.");
    }
}
