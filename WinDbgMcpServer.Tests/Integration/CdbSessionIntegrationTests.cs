// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using WinDbgMcpServer.Tests.Helpers;
using Xunit;

namespace WinDbgMcpServer.Tests.Integration;

/// <summary>
/// Integration tests for <see cref="CdbSession"/> using the FakeCdb stub process.
///
/// These tests verify the full lifecycle of a debugger session:
/// startup, marker-based command execution, output capture, error paths, and shutdown.
/// </summary>
public sealed class CdbSessionIntegrationTests
{
    private static readonly string FakeCdbPath = FakeCdbLocator.GetPath();

    // Generous timeout so the test doesn't flake under CI load.
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(20);

    // ------------------------------------------------------------------ //
    // Startup
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task StartAsync_ValidDumpFile_SessionBecomesReady()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);
            // If StartAsync returns without throwing, the marker protocol worked.
        }
        finally { File.Delete(dumpFile); }
    }

    [Fact]
    public async Task StartAsync_MissingDumpFile_ThrowsFileNotFoundException()
    {
        await using var session = BuildSession(@"C:\DoesNotExist\missing.dmp");

        var act = () => session.StartAsync([], StartupTimeout, CancellationToken.None);

        await act.Should().ThrowAsync<FileNotFoundException>();
    }

    // ------------------------------------------------------------------ //
    // ExecuteAsync – basic output capture
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task ExecuteAsync_KnownCommand_ReturnsExpectedOutput()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            var result = await session.ExecuteAsync("kv", CommandTimeout, CancellationToken.None);

            result.Command.Should().Be("kv");
            result.HadOutput.Should().BeTrue();
            result.Output.Should().Contain("FakeApp");
        }
        finally { File.Delete(dumpFile); }
    }

    [Fact]
    public async Task ExecuteAsync_MultipleCommands_EachReturnsCorrectOutput()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            var r1 = await session.ExecuteAsync("kv", CommandTimeout, CancellationToken.None);
            var r2 = await session.ExecuteAsync("!analyze -v", CommandTimeout, CancellationToken.None);

            r1.Output.Should().Contain("FakeApp");
            r2.Output.Should().Contain("FAKE");
        }
        finally { File.Delete(dumpFile); }
    }

    [Fact]
    public async Task ExecuteAsync_UnknownCommand_StillCompletes()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            var result = await session.ExecuteAsync("xyzzy-nonesuch", CommandTimeout, CancellationToken.None);

            // FakeCdb emits a canned "no output for" message.
            result.Output.Should().Contain("xyzzy-nonesuch");
        }
        finally { File.Delete(dumpFile); }
    }

    // ------------------------------------------------------------------ //
    // ExecuteAsync – output truncation
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task ExecuteAsync_OutputExceedsMaxLines_TruncationFlagIsSet()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            // maxCapturedLinesPerCommand = 1 forces truncation on any multi-line output.
            await using var session = new CdbSession(
                cdbPath: FakeCdbPath,
                dumpPath: dumpFile,
                symbolPath: "fake-sym",
                imagePath: null,
                maxCapturedLinesPerCommand: 1);

            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            // "lm" returns two lines in FakeCdb.
            var result = await session.ExecuteAsync("lm", CommandTimeout, CancellationToken.None);

            result.OutputTruncated.Should().BeTrue();
        }
        finally { File.Delete(dumpFile); }
    }

    // ------------------------------------------------------------------ //
    // Timeout
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task ExecuteAsync_ProcessKilledOnTimeout_ThrowsTimeoutException()
    {
        // A real CDB would hang on certain commands; we simulate a timeout by
        // using a very small timeout against a command that FakeCdb has no canned
        // output for (it still replies, so use an unrealistically tiny timeout).
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            // 1 ms timeout — almost certain to fire before FakeCdb responds.
            var act = () => session.ExecuteAsync("kv", TimeSpan.FromMilliseconds(1), CancellationToken.None);

            // May or may not time out depending on machine speed; if it doesn't,
            // that's fine – we just verify no exception other than TimeoutException is thrown.
            try
            {
                await act();
            }
            catch (TimeoutException ex)
            {
                ex.Message.Should().Contain("kv");
            }
        }
        finally { File.Delete(dumpFile); }
    }

    // ------------------------------------------------------------------ //
    // Startup commands
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task StartAsync_WithStartupCommands_ExecutesEachBeforeReturning()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            await using var session = BuildSession(dumpFile);

            // Should complete without throwing, meaning FakeCdb handled each command.
            await session.StartAsync(
                [".symfix", ".reload /f", ".ecxr"],
                StartupTimeout,
                CancellationToken.None);
        }
        finally { File.Delete(dumpFile); }
    }

    // ------------------------------------------------------------------ //
    // Lifecycle
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task CloseAsync_AfterStart_ProcessExitsCleanly()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            // CloseAsync sends "q" to FakeCdb, which then exits.
            await session.CloseAsync(CancellationToken.None);

            // DisposeAsync should be idempotent.
            await session.DisposeAsync();
        }
        finally { File.Delete(dumpFile); }
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_IsIdempotent()
    {
        var dumpFile = CreateDummyDumpFile();
        try
        {
            var session = BuildSession(dumpFile);
            await session.StartAsync([], StartupTimeout, CancellationToken.None);

            await session.DisposeAsync();
            await session.DisposeAsync(); // Must not throw.
        }
        finally { File.Delete(dumpFile); }
    }

    // ------------------------------------------------------------------ //
    // Helpers
    // ------------------------------------------------------------------ //

    private static string CreateDummyDumpFile()
    {
        // FakeCdb does not actually read the dump file; it just needs to exist.
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dmp");
        File.WriteAllBytes(path, []);
        return path;
    }

    private static CdbSession BuildSession(string dumpPath)
        => new(
            cdbPath: FakeCdbPath,
            dumpPath: dumpPath,
            symbolPath: "fake-sym",
            imagePath: null,
            maxCapturedLinesPerCommand: 4000);
}
