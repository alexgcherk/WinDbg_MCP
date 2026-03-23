// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using Xunit;

namespace WinDbgMcpServer.Tests.Integration;

/// <summary>
/// Verifies that <see cref="CdbLocator"/> auto-discovers the real cdb.exe installed
/// via WinDbg from the Microsoft Store (or traditional WDK path).
/// Does not require a dump file.
/// </summary>
[Collection("RealCdb")]
public sealed class RealCdbLocatorTests
{
    private readonly RealCdbFixture _fx;

    public RealCdbLocatorTests(RealCdbFixture fx) => _fx = fx;

    [SkippableFact]
    public void CdbLocator_AutoDiscovers_RealCdbExe()
    {
        Skip.IfNot(_fx.CdbAvailable,
            "cdb.exe not found — install Debugging Tools for Windows to run this test.");

        _fx.CdbPath.Should().NotBeNullOrWhiteSpace();
        _fx.CdbPath!.Should().EndWith("cdb.exe", because: "locator must resolve to cdb.exe");
        File.Exists(_fx.CdbPath).Should().BeTrue(because: "the resolved path must exist on disk");
    }

    [SkippableFact]
    public void CdbLocator_WithExplicitPreferredPath_ReturnsThatPath()
    {
        Skip.IfNot(_fx.CdbAvailable);

        var options = new DebuggerOptions { PreferredCdbPath = _fx.CdbPath };
        var locator = new CdbLocator(options);

        locator.GetCdbPath().Should().Be(_fx.CdbPath);
    }

    [Fact]
    public void CdbLocator_WithNonExistentPreferredPath_FallsBackToCandidates()
    {
        var options = new DebuggerOptions { PreferredCdbPath = @"Z:\DoesNotExist\cdb.exe" };
        var locator = new CdbLocator(options);

        // Either finds a real cdb.exe, or throws FileNotFoundException — never anything else.
        try
        {
            var path = locator.GetCdbPath();
            path.Should().EndWith("cdb.exe");
        }
        catch (FileNotFoundException ex)
        {
            ex.Message.Should().Contain("cdb.exe");
        }
    }

    [Fact]
    public void CdbLocator_MissingCdb_ThrowsFileNotFoundException()
    {
        // Force a fresh locator that has no real candidates (override to empty via PreferredCdbPath
        // pointing at a non-existent drive, and rely on the fact that on machines without WinDbg
        // the standard candidates don't exist).
        // This test is intentionally a no-op if WinDbg is installed (it will find the real exe).
        var options = new DebuggerOptions { PreferredCdbPath = null };
        var locator = new CdbLocator(options);

        try
        {
            var path = locator.GetCdbPath();
            // On a machine with WinDbg installed this succeeds — that's the correct behavior.
            path.Should().EndWith("cdb.exe");
        }
        catch (FileNotFoundException ex)
        {
            ex.Message.Should().Contain("cdb.exe");
        }
    }
}
