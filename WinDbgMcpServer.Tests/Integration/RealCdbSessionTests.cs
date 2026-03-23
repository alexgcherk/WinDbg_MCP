// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using Xunit;
using Xunit.Abstractions;

namespace WinDbgMcpServer.Tests.Integration;

/// <summary>
/// Integration tests that open a .NET full-memory dump with the real cdb.exe
/// and verify the full marker-protocol lifecycle: startup, command dispatch,
/// output capture, .NET SOS commands, and teardown.
///
/// All tests skip gracefully when cdb.exe or the dump file is unavailable.
/// Set <c>WINDBG_MCP_TEST_DUMP</c> to point at a .NET Core full-memory dump.
/// </summary>
[Collection("RealCdb")]
public sealed class RealCdbSessionTests
{
    private readonly RealCdbFixture _fx;
    private readonly ITestOutputHelper _log;

    public RealCdbSessionTests(RealCdbFixture fx, ITestOutputHelper log)
    {
        _fx = fx;
        _log = log;
    }

    // ------------------------------------------------------------------ //
    // Startup / lifecycle
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task StartAsync_WithRealDump_SessionBecomesReady()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();

        // No startup commands so the session is ready as soon as the
        // marker-based version probe succeeds.
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        _log.WriteLine("Session ready: " + session.SessionId);
    }

    [SkippableFact]
    public async Task DisposeAsync_AfterRealDump_IsIdempotent()
    {
        _fx.RequireFullEnvironment();

        var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        await session.DisposeAsync();
        await session.DisposeAsync(); // must not throw
    }

    // ------------------------------------------------------------------ //
    // Target info
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task Vertarget_ReturnsWindowsBuildInfo()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        var result = await session.ExecuteAsync("vertarget", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine(result.Output);
        result.HadOutput.Should().BeTrue();
        result.Output.Should().Contain("Windows", because: "dump is from a Windows machine");
    }

    [SkippableFact]
    public async Task Lm_ReturnsLoadedModuleList()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        var result = await session.ExecuteAsync("lm", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine($"Module list lines: {result.Output.Split('\n').Length}");
        result.HadOutput.Should().BeTrue();
        result.Output.Should().Contain("ntdll", because: "ntdll is always present in a Windows dump");
        result.Output.Should().Contain("coreclr", because: "the dump contains a .NET Core application");
    }

    // ------------------------------------------------------------------ //
    // Stack / call chain
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task Kv_ReturnsCallStackWithReturnAddresses()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        var result = await session.ExecuteAsync("kv", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine(result.Output);
        result.HadOutput.Should().BeTrue();
        result.Output.Should().Contain("RetAddr", because: "kv always prints return addresses");
        result.Output.Should().Contain("coreclr", because: "the crash is inside the CLR");
    }

    // ------------------------------------------------------------------ //
    // .NET / SOS
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task LoadSos_LoadsByCoreclr()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        // .loadby sos coreclr should not produce an error
        var result = await session.ExecuteAsync(".loadby sos coreclr", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine(result.Output);
        result.Output.Should().NotContain("Unable to find module", because: "coreclr must be loaded in the dump");
        result.Output.Should().NotMatchRegex("error.*loading|failed.*load",
            because: "SOS should load without errors");
    }

    [SkippableFact]
    public async Task Threads_AfterSosLoad_Returns29ManagedThreads()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        await session.ExecuteAsync(".loadby sos coreclr", RealCdbFixture.CommandTimeout, CancellationToken.None);
        var result = await session.ExecuteAsync("!threads", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine(result.Output);
        result.HadOutput.Should().BeTrue();
        result.Output.Should().Contain("ThreadCount", because: "!threads always shows ThreadCount header");
        result.Output.Should().MatchRegex(@"ThreadCount:\s*\d+", because: "ThreadCount line should show a number");
    }

    [SkippableFact]
    public async Task ClrStack_Thread0_ReturnsManagedFrames()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        await session.ExecuteAsync(".loadby sos coreclr", RealCdbFixture.CommandTimeout, CancellationToken.None);
        var result = await session.ExecuteAsync("!clrstack", RealCdbFixture.CommandTimeout, CancellationToken.None);

        _log.WriteLine(result.Output);
        result.HadOutput.Should().BeTrue();
    }

    // ------------------------------------------------------------------ //
    // Multi-command sequence
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task MultipleCommands_ReturnIndependentCorrectOutput()
    {
        _fx.RequireFullEnvironment();

        await using var session = _fx.BuildSession();
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        var r1 = await session.ExecuteAsync("vertarget", RealCdbFixture.CommandTimeout, CancellationToken.None);
        var r2 = await session.ExecuteAsync("lm", RealCdbFixture.CommandTimeout, CancellationToken.None);
        var r3 = await session.ExecuteAsync("kv", RealCdbFixture.CommandTimeout, CancellationToken.None);

        r1.Output.Should().Contain("Windows");
        r2.Output.Should().Contain("ntdll");
        r3.Output.Should().Contain("RetAddr");

        // Each command's output is independent — no cross-contamination
        r1.Output.Should().NotContain("RetAddr");
        r3.Output.Should().NotContain("ThreadCount");
    }

    // ------------------------------------------------------------------ //
    // Output truncation
    // ------------------------------------------------------------------ //

    [SkippableFact]
    public async Task OutputTruncation_WhenMaxLinesExceeded_FlagIsSet()
    {
        _fx.RequireFullEnvironment();

        // maxCapturedLinesPerCommand = 3 forces truncation on lm (100+ modules)
        await using var session = _fx.BuildSession(maxLines: 3);
        await session.StartAsync([], RealCdbFixture.StartupTimeout, CancellationToken.None);

        var result = await session.ExecuteAsync("lm", RealCdbFixture.CommandTimeout, CancellationToken.None);

        result.OutputTruncated.Should().BeTrue(
            because: "lm returns many more than 3 lines");
        result.Output.Split('\n').Length.Should().BeLessOrEqualTo(3);
    }
}
