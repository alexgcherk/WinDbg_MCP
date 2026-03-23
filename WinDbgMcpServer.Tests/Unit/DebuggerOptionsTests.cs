// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using FluentAssertions;
using WinDbgMcpServer.Debugger;
using Xunit;

namespace WinDbgMcpServer.Tests.Unit;

public sealed class DebuggerOptionsTests
{
    [Fact]
    public void DefaultValues_AreCorrect()
    {
        var opts = new DebuggerOptions();

        opts.PreferredCdbPath.Should().BeNullOrEmpty();
        opts.DefaultSymbolPath.Should().Contain("msdl.microsoft.com");
        opts.DefaultSymbolPath.Should().StartWith("srv*");
        opts.DefaultCommandTimeoutSeconds.Should().Be(30);
        opts.StartupTimeoutSeconds.Should().Be(45);
        opts.MaxCapturedLinesPerCommand.Should().Be(4000);
    }

    [Fact]
    public void CustomValues_ArePreserved()
    {
        var opts = new DebuggerOptions
        {
            PreferredCdbPath = @"C:\Tools\cdb.exe",
            DefaultSymbolPath = "srv*C:\\Sym",
            DefaultCommandTimeoutSeconds = 60,
            StartupTimeoutSeconds = 120,
            MaxCapturedLinesPerCommand = 100
        };

        opts.PreferredCdbPath.Should().Be(@"C:\Tools\cdb.exe");
        opts.DefaultSymbolPath.Should().Be("srv*C:\\Sym");
        opts.DefaultCommandTimeoutSeconds.Should().Be(60);
        opts.StartupTimeoutSeconds.Should().Be(120);
        opts.MaxCapturedLinesPerCommand.Should().Be(100);
    }
}
