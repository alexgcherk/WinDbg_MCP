// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
namespace WinDbgMcpServer.Debugger;

public sealed class CdbSessionFactory : ICdbSessionFactory
{
    private readonly CdbLocator _locator;
    private readonly DebuggerOptions _options;

    public CdbSessionFactory(CdbLocator locator, DebuggerOptions options)
    {
        _locator = locator;
        _options = options;
    }

    public async Task<CdbSession> CreateAsync(
        string dumpPath,
        string? symbolPath,
        string? imagePath,
        IEnumerable<string>? startupCommands,
        CancellationToken cancellationToken)
    {
        var session = new CdbSession(
            cdbPath: _locator.GetCdbPath(),
            dumpPath: dumpPath,
            symbolPath: string.IsNullOrWhiteSpace(symbolPath) ? _options.DefaultSymbolPath : symbolPath,
            imagePath: imagePath,
            maxCapturedLinesPerCommand: _options.MaxCapturedLinesPerCommand);

        await session.StartAsync(
            startupCommands ?? [
                ".symfix",
                ".reload /f",
                ".ecxr"
            ],
            TimeSpan.FromSeconds(_options.StartupTimeoutSeconds),
            cancellationToken);

        return session;
    }
}
