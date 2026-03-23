// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using System.Runtime.InteropServices;

namespace WinDbgMcpServer.Tests.Helpers;

/// <summary>
/// Resolves the path to the FakeCdb executable built alongside the test assembly.
/// </summary>
public static class FakeCdbLocator
{
    private static readonly Lazy<string?> _path = new(Locate);

    /// <summary>
    /// Returns the full path to FakeCdb.exe, or <c>null</c> if the binary
    /// cannot be found.
    /// </summary>
    public static string? TryGetPath() => _path.Value;

    /// <summary>
    /// Returns the path or throws a clear <see cref="InvalidOperationException"/>
    /// if the binary is not found.
    /// </summary>
    public static string GetPath() =>
        _path.Value ?? throw new InvalidOperationException(
            "FakeCdb.exe not found. " +
            "Ensure the solution is fully built before running integration tests.");

    private static string? Locate()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            return null;

        const string exeName = "FakeCdb.exe";
        var baseDir = AppContext.BaseDirectory;

        // Standard output layout: test-bin\FakeCdb.exe (copied by the MSBuild target)
        var candidate = Path.Combine(baseDir, exeName);
        if (File.Exists(candidate))
            return candidate;

        // Also try sibling project output directories for in-IDE runs.
        var solutionRoot = FindSolutionRoot(baseDir);
        if (solutionRoot is not null)
        {
            foreach (var configuration in new[] { "Debug", "Release" })
            {
                var siblingCandidate = Path.Combine(
                    solutionRoot, "FakeCdb", "bin", configuration, "net8.0", exeName);
                if (File.Exists(siblingCandidate))
                    return siblingCandidate;
            }
        }

        return null;
    }

    private static string? FindSolutionRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir is not null)
        {
            if (dir.EnumerateFiles("*.sln").Any())
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}

