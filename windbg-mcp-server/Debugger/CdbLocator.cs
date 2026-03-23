// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using System.ComponentModel;

namespace WinDbgMcpServer.Debugger;

public sealed class CdbLocator
{
    private readonly DebuggerOptions _options;

    public CdbLocator(DebuggerOptions options)
    {
        _options = options;
    }

    public string GetCdbPath()
    {
        if (!string.IsNullOrWhiteSpace(_options.PreferredCdbPath) && File.Exists(_options.PreferredCdbPath))
        {
            return _options.PreferredCdbPath;
        }

        var candidates = new[]
        {
            @"C:\Program Files\WindowsApps\Microsoft.WinDbg_*\amd64\cdb.exe",
            @"C:\Program Files (x86)\Windows Kits\10\Debuggers\x64\cdb.exe",
            @"C:\Program Files\Windows Kits\10\Debuggers\x64\cdb.exe",
            @"C:\Program Files (x86)\Windows Kits\10\Debuggers\x86\cdb.exe",
            @"C:\Program Files\Windows Kits\10\Debuggers\x86\cdb.exe"
        };

        foreach (var candidate in ExpandGlobs(candidates))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(
            "Unable to locate cdb.exe. Install Debugging Tools for Windows or set DebuggerOptions.PreferredCdbPath.");
    }

    private static IEnumerable<string> ExpandGlobs(IEnumerable<string> candidates)
    {
        foreach (var candidate in candidates)
        {
            if (!candidate.Contains('*'))
            {
                yield return candidate;
                continue;
            }

            var root = Path.GetPathRoot(candidate)!;
            var relative = candidate[root.Length..];
            var parts = relative.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            IEnumerable<string> current = [root];

            foreach (var part in parts)
            {
                var next = new List<string>();
                foreach (var baseDir in current)
                {
                    if (part.Contains('*'))
                    {
                        if (!Directory.Exists(baseDir))
                        {
                            continue;
                        }

                        try
                        {
                            next.AddRange(Directory.EnumerateDirectories(baseDir, part));
                        }
                        catch (UnauthorizedAccessException) { /* skip inaccessible directories */ }
                        catch (IOException) { /* skip directories that can't be enumerated */ }
                    }
                    else
                    {
                        var joined = Path.Combine(baseDir, part);
                        if (Directory.Exists(joined) || File.Exists(joined))
                        {
                            next.Add(joined);
                        }
                    }
                }

                current = next;
            }

            foreach (var result in current)
            {
                yield return result;
            }
        }
    }
}
