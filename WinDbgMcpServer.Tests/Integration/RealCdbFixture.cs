// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using WinDbgMcpServer.Debugger;
using Xunit;

namespace WinDbgMcpServer.Tests.Integration;

/// <summary>
/// Shared state for real-CDB integration tests.
/// Locates cdb.exe and verifies the dump file exists once per test collection.
///
/// Set the environment variable <c>WINDBG_MCP_TEST_DUMP</c> to point at any
/// .NET full-memory dump on the local machine. Tests skip gracefully when either
/// cdb.exe or the dump file is unavailable.
/// </summary>
public sealed class RealCdbFixture
{
    // ------------------------------------------------------------------ //
    // Paths — configurable via environment variable
    // ------------------------------------------------------------------ //

    /// <summary>
    /// Path to the dump file used by real integration tests.
    /// Override with the <c>WINDBG_MCP_TEST_DUMP</c> environment variable.
    /// </summary>
    public static readonly string DumpPath =
        Environment.GetEnvironmentVariable("WINDBG_MCP_TEST_DUMP")
        ?? @"C:\Temp\sample.dmp";

    public const string SymbolPath = @"srv*C:\Symbols*https://msdl.microsoft.com/download/symbols";

    // Timeouts generous enough for a 1.6 GB .NET dump
    public static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(90);
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan HeavyCommandTimeout = TimeSpan.FromSeconds(300);

    // ------------------------------------------------------------------ //
    // Availability checks — used by [SkippableFact] guards
    // ------------------------------------------------------------------ //

    public bool CdbAvailable { get; }
    public bool DumpAvailable { get; }
    public string? CdbPath { get; }

    public bool IsFullyAvailable => CdbAvailable && DumpAvailable;

    public RealCdbFixture()
    {
        DumpAvailable = File.Exists(DumpPath);

        try
        {
            var locator = new CdbLocator(new DebuggerOptions());
            CdbPath = locator.GetCdbPath();
            CdbAvailable = true;
        }
        catch (FileNotFoundException)
        {
            CdbAvailable = false;
        }
    }

    /// <summary>
    /// Call at the top of every real-CDB test. Skips if cdb.exe or the dump file
    /// are not available on this machine.
    /// </summary>
    public void RequireFullEnvironment()
    {
        Skip.IfNot(CdbAvailable,
            "cdb.exe was not found. Install Debugging Tools for Windows to run real integration tests.");
        Skip.IfNot(DumpAvailable,
            $"Dump file not found: {DumpPath}. Place a .dmp file there to run real integration tests.");
    }

    /// <summary>Creates a <see cref="CdbSession"/> pointing at the real dump with no startup commands.</summary>
    public CdbSession BuildSession(int maxLines = 4000) =>
        new(cdbPath: CdbPath!,
            dumpPath: DumpPath,
            symbolPath: SymbolPath,
            imagePath: null,
            maxCapturedLinesPerCommand: maxLines);
}

[CollectionDefinition("RealCdb")]
public sealed class RealCdbCollectionDefinition : ICollectionFixture<RealCdbFixture> { }
