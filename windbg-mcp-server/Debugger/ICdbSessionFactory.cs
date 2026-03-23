// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
namespace WinDbgMcpServer.Debugger;

public interface ICdbSessionFactory
{
    Task<CdbSession> CreateAsync(
        string dumpPath,
        string? symbolPath,
        string? imagePath,
        IEnumerable<string>? startupCommands,
        CancellationToken cancellationToken);
}
