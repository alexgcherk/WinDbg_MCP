// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using WinDbgMcpServer.Tests.Helpers;
using Xunit;

namespace WinDbgMcpServer.Tests.Unit;

public sealed class SessionRegistryTests
{
    // ------------------------------------------------------------------ //
    // Add / Get
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task Add_ThenGet_RoundTrip()
    {
        await using var registry = new SessionRegistry();
        var session = FakeSessionFactory.BuildFakeSession();

        registry.Add(session);
        var retrieved = registry.Get(session.SessionId);

        retrieved.Should().BeSameAs(session);
    }

    [Fact]
    public void Add_DuplicateSessionId_ThrowsInvalidOperationException()
    {
        var registry = new SessionRegistry();
        var session = FakeSessionFactory.BuildFakeSession();

        registry.Add(session);
        var act = () => registry.Add(session);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"*'{session.SessionId}'*");
    }

    [Fact]
    public void Get_UnknownSessionId_ThrowsKeyNotFoundException()
    {
        var registry = new SessionRegistry();

        var act = () => registry.Get("no-such-id");

        act.Should().Throw<KeyNotFoundException>()
            .WithMessage("*'no-such-id'*");
    }

    // ------------------------------------------------------------------ //
    // SessionIds
    // ------------------------------------------------------------------ //

    [Fact]
    public void SessionIds_WhenEmpty_ReturnsEmptyCollection()
    {
        var registry = new SessionRegistry();
        registry.SessionIds.Should().BeEmpty();
    }

    [Fact]
    public void SessionIds_AfterAdd_ContainsNewId()
    {
        var registry = new SessionRegistry();
        var session = FakeSessionFactory.BuildFakeSession();

        registry.Add(session);

        registry.SessionIds.Should().ContainSingle().Which.Should().Be(session.SessionId);
    }

    [Fact]
    public void SessionIds_AfterAddingMultipleSessions_ContainsAll()
    {
        var registry = new SessionRegistry();
        var sessions = Enumerable.Range(0, 3).Select(_ => FakeSessionFactory.BuildFakeSession()).ToList();

        foreach (var s in sessions)
            registry.Add(s);

        registry.SessionIds.Should().HaveCount(3)
            .And.BeEquivalentTo(sessions.Select(s => s.SessionId));
    }

    // ------------------------------------------------------------------ //
    // RemoveAndDisposeAsync
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task RemoveAndDisposeAsync_ExistingSession_ReturnsTrueAndRemovesIt()
    {
        await using var registry = new SessionRegistry();
        var session = FakeSessionFactory.BuildFakeSession();
        registry.Add(session);

        var removed = await registry.RemoveAndDisposeAsync(session.SessionId);

        removed.Should().BeTrue();
        registry.SessionIds.Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveAndDisposeAsync_UnknownSession_ReturnsFalse()
    {
        await using var registry = new SessionRegistry();

        var removed = await registry.RemoveAndDisposeAsync("ghost-id");

        removed.Should().BeFalse();
    }

    [Fact]
    public async Task RemoveAndDisposeAsync_CalledTwice_SecondCallReturnsFalse()
    {
        await using var registry = new SessionRegistry();
        var session = FakeSessionFactory.BuildFakeSession();
        registry.Add(session);

        await registry.RemoveAndDisposeAsync(session.SessionId);
        var secondRemove = await registry.RemoveAndDisposeAsync(session.SessionId);

        secondRemove.Should().BeFalse();
    }

    // ------------------------------------------------------------------ //
    // DisposeAsync
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task DisposeAsync_ClearsAllSessions()
    {
        var registry = new SessionRegistry();
        var sessions = Enumerable.Range(0, 3).Select(_ => FakeSessionFactory.BuildFakeSession()).ToList();
        foreach (var s in sessions)
            registry.Add(s);

        await registry.DisposeAsync();

        registry.SessionIds.Should().BeEmpty();
    }
}
