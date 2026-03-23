// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
namespace WinDbgMcpServer.Debugger;

public sealed class DebuggerOptions
{
    public string? PreferredCdbPath { get; init; }
    public string DefaultSymbolPath { get; init; } = "srv*C:\\Symbols*https://msdl.microsoft.com/download/symbols";
    public int DefaultCommandTimeoutSeconds { get; init; } = 30;
    public int StartupTimeoutSeconds { get; init; } = 45;
    public int MaxCapturedLinesPerCommand { get; init; } = 4000;
}
