// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
namespace WinDbgMcpServer.Debugger;

public interface ISessionRegistry : IAsyncDisposable
{
    IReadOnlyCollection<string> SessionIds { get; }
    void Add(CdbSession session);
    CdbSession Get(string sessionId);
    Task<bool> RemoveAndDisposeAsync(string sessionId);
}
