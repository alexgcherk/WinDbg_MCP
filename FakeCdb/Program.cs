// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// FakeCdb – simulates the CDB/WinDbg marker protocol for integration testing.
//
// The real CDB marker protocol used by CdbSession:
//   stdin:  ".echo __MCP_BEGIN_X__; <command>; .echo __MCP_END_X__\n"
//   stdout: "__MCP_BEGIN_X__\n<command output lines>\n__MCP_END_X__\n"
//
// This fake handles compound commands separated by ';', echoes .echo arguments,
// and emits canned output for a small set of known commands.

using System.Text.RegularExpressions;

// Output is unbuffered so that the reader sees lines as soon as they are written.
Console.OutputEncoding = System.Text.Encoding.UTF8;
var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
Console.SetOut(stdout);

while (true)
{
    var line = Console.ReadLine();
    if (line is null)
        break;

    var segments = line.Split(';');

    foreach (var rawSegment in segments)
    {
        var segment = rawSegment.Trim();

        if (segment.Length == 0)
            continue;

        if (segment.StartsWith(".echo ", StringComparison.OrdinalIgnoreCase))
        {
            // Emit the marker (or any echo text) on its own line.
            Console.WriteLine(segment[6..].Trim());
            continue;
        }

        // Quit command – exit cleanly.
        if (segment.Equals("q", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("qq", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        // Produce canned output for commands the tests rely on.
        Console.WriteLine(FakeOutput(segment));
    }
}

static string FakeOutput(string command) => command.Trim() switch
{
    "version"          => "CDB (FakeCdb) version 1.0.0 - test stub",
    ".symfix"          => "Symbol path set.",
    ".reload /f"       => "Reloaded modules.",
    ".ecxr"            => "Context restored.",
    "vertarget"        => "Windows 10 (fake) - FakeCdb target",
    "lm"               => "start    end        module name\n00400000 00401000   FakeApp",
    "vertarget; lm"    => "Windows 10 (fake) - FakeCdb target\n00400000 00401000   FakeApp",
    "kv"               => "00 FakeApp!main+0x10 [fake.cpp @ 42]",
    "!analyze -v"      => "FAULTING_IP: FakeApp!main+0x10\nBUGCHECK_STR: FAKE",
    "!threads"         => "0 threads.",
    "!clrstack"        => "No managed frames.",
    _                  => $"(FakeCdb: no canned output for '{command}')"
};
