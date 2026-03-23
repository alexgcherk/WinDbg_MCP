// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using System.Collections.Concurrent;

namespace WinDbgMcpServer.Debugger;

public sealed class SessionRegistry : ISessionRegistry
{
    private readonly ConcurrentDictionary<string, CdbSession> _sessions = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> SessionIds => _sessions.Keys.ToArray();

    public void Add(CdbSession session)
    {
        if (!_sessions.TryAdd(session.SessionId, session))
        {
            throw new InvalidOperationException($"A debugger session with id '{session.SessionId}' already exists.");
        }
    }

    public CdbSession Get(string sessionId)
    {
        if (!_sessions.TryGetValue(sessionId, out var session))
        {
            throw new KeyNotFoundException($"Unknown debugger session '{sessionId}'.");
        }

        return session;
    }

    public async Task<bool> RemoveAndDisposeAsync(string sessionId)
    {
        if (!_sessions.TryRemove(sessionId, out var session))
        {
            return false;
        }

        await session.DisposeAsync();
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var pair in _sessions)
        {
            await pair.Value.DisposeAsync();
        }

        _sessions.Clear();
    }
}
