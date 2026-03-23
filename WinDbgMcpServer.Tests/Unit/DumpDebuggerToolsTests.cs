// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using Moq;
using WinDbgMcpServer.Debugger;
using WinDbgMcpServer.Tests.Helpers;
using WinDbgMcpServer.Tools;
using Xunit;

namespace WinDbgMcpServer.Tests.Unit;

public sealed class DumpDebuggerToolsTests : IAsyncDisposable
{
    private readonly SessionRegistry _registry = new();
    private readonly Mock<ICdbSessionFactory> _factoryMock = new();
    private readonly DebuggerOptions _options = new();
    private readonly DumpDebuggerTools _tools;

    public DumpDebuggerToolsTests()
    {
        _tools = new DumpDebuggerTools(_registry, _factoryMock.Object, _options);
    }

    public async ValueTask DisposeAsync() => await _registry.DisposeAsync();

    // ------------------------------------------------------------------ //
    // ListDumpSessions
    // ------------------------------------------------------------------ //

    [Fact]
    public void ListDumpSessions_WhenNoSessions_ReturnsEmptyList()
    {
        var response = _tools.ListDumpSessions();
        response.SessionIds.Should().BeEmpty();
    }

    [Fact]
    public void ListDumpSessions_WithSessions_ReturnsOrderedSessionIds()
    {
        var s1 = FakeSessionFactory.BuildFakeSession();
        var s2 = FakeSessionFactory.BuildFakeSession();
        var s3 = FakeSessionFactory.BuildFakeSession();

        foreach (var s in new[] { s1, s2, s3 })
            _registry.Add(s);

        var response = _tools.ListDumpSessions();

        response.SessionIds.Should().HaveCount(3);
        response.SessionIds.Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------ //
    // CloseDumpSession
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task CloseDumpSession_ExistingSession_ReturnsClosed()
    {
        var session = FakeSessionFactory.BuildFakeSession();
        _registry.Add(session);

        var response = await _tools.CloseDumpSessionAsync(session.SessionId);

        response.SessionId.Should().Be(session.SessionId);
        response.Closed.Should().BeTrue();
        _registry.SessionIds.Should().BeEmpty();
    }

    [Fact]
    public async Task CloseDumpSession_UnknownSession_ReturnsNotClosed()
    {
        var response = await _tools.CloseDumpSessionAsync("nonexistent-id");

        response.SessionId.Should().Be("nonexistent-id");
        response.Closed.Should().BeFalse();
    }

    // ------------------------------------------------------------------ //
    // SendWinDbgCommand – error cases that don't need a live process
    // ------------------------------------------------------------------ //

    [Fact]
    public async Task SendWinDbgCommand_UnknownSession_ThrowsKeyNotFoundException()
    {
        var act = () => _tools.SendWinDbgCommandAsync("ghost-session", "kv");

        await act.Should().ThrowAsync<KeyNotFoundException>()
            .WithMessage("*'ghost-session'*");
    }

    [Fact]
    public async Task SendWinDbgCommands_UnknownSession_ThrowsKeyNotFoundException()
    {
        var act = () => _tools.SendWinDbgCommandsAsync("ghost-session", ["kv"]);

        await act.Should().ThrowAsync<KeyNotFoundException>()
            .WithMessage("*'ghost-session'*");
    }
}
