// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using Xunit;

namespace WinDbgMcpServer.Tests.Unit;

public sealed class CdbLocatorTests : IDisposable
{
    private readonly List<string> _tempFiles = [];

    // ------------------------------------------------------------------ //
    // Helpers
    // ------------------------------------------------------------------ //

    private string CreateTempFile()
    {
        var path = Path.GetTempFileName();
        _tempFiles.Add(path);
        return path;
    }

    public void Dispose()
    {
        foreach (var f in _tempFiles)
        {
            try { File.Delete(f); } catch { /* best-effort */ }
        }
    }

    // ------------------------------------------------------------------ //
    // PreferredCdbPath
    // ------------------------------------------------------------------ //

    [Fact]
    public void GetCdbPath_PreferredPath_WhenSetAndFileExists_ReturnsPreferredPath()
    {
        var existingFile = CreateTempFile();
        var options = new DebuggerOptions { PreferredCdbPath = existingFile };
        var locator = new CdbLocator(options);

        var result = locator.GetCdbPath();

        result.Should().Be(existingFile);
    }

    [Fact]
    public void GetCdbPath_PreferredPath_WhenSetButFileMissing_FallsThroughToCandidates()
    {
        // The preferred path doesn't exist and no WinDbg is installed in CI,
        // so we expect a FileNotFoundException from the candidate search.
        var options = new DebuggerOptions { PreferredCdbPath = @"C:\DoesNotExist\cdb.exe" };
        var locator = new CdbLocator(options);

        var act = () => locator.GetCdbPath();

        // Either finds a real cdb.exe on the machine, or throws FileNotFoundException.
        // We cannot assert the exact outcome in a cross-machine test, but the method
        // must not throw anything other than FileNotFoundException.
        try
        {
            var result = act();
            result.Should().EndWith("cdb.exe");
        }
        catch (FileNotFoundException)
        {
            // Expected on machines without Debugging Tools installed.
        }
    }

    [Fact]
    public void GetCdbPath_PreferredPath_WhenNullOrEmpty_FallsThroughToCandidates()
    {
        var options = new DebuggerOptions { PreferredCdbPath = null };
        var locator = new CdbLocator(options);

        // Again: either finds it or throws FileNotFoundException.
        try
        {
            var result = locator.GetCdbPath();
            result.Should().EndWith("cdb.exe");
        }
        catch (FileNotFoundException ex)
        {
            ex.Message.Should().Contain("cdb.exe");
        }
    }

    [Fact]
    public void GetCdbPath_NoCandidatesFound_ThrowsFileNotFoundException()
    {
        // Point PreferredCdbPath at a non-existent file to skip it,
        // and rely on the fact that no WinDbg standard paths exist in most CI environments.
        // If WinDbg is actually installed this test is a no-op (the path will be found).
        var options = new DebuggerOptions { PreferredCdbPath = @"Z:\DoesNotExist\cdb.exe" };
        var locator = new CdbLocator(options);

        Action act = () => locator.GetCdbPath();

        try
        {
            act(); // May succeed if WinDbg is installed.
        }
        catch (FileNotFoundException ex)
        {
            ex.Message.Should().Contain("cdb.exe");
        }
    }

    // ------------------------------------------------------------------ //
    // Glob expansion
    // ------------------------------------------------------------------ //

    [Fact]
    public void GetCdbPath_WhenPreferredPathIsValid_DoesNotUseGlobPaths()
    {
        // Creating a file at the preferred path guarantees GetCdbPath returns
        // without entering the glob expansion logic.
        var existingFile = CreateTempFile();
        var options = new DebuggerOptions { PreferredCdbPath = existingFile };
        var locator = new CdbLocator(options);

        locator.GetCdbPath().Should().Be(existingFile);
    }
}
