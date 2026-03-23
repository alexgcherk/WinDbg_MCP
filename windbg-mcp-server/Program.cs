// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WinDbgMcpServer.Debugger;
using WinDbgMcpServer.Tools;

var builder = Host.CreateApplicationBuilder(args);

builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    // Important for stdio MCP servers: keep stdout clean for protocol traffic.
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

// Bind DebuggerOptions from appsettings.json / environment variables.
// Environment variable prefix: WINDBG_MCP__  (e.g. WINDBG_MCP__PreferredCdbPath)
builder.Configuration.AddEnvironmentVariables(prefix: "WINDBG_MCP__");

var debuggerOptions = builder.Configuration
    .GetSection("DebuggerOptions")
    .Get<DebuggerOptions>() ?? new DebuggerOptions();

builder.Services.AddSingleton(debuggerOptions);
builder.Services.AddSingleton<ISessionRegistry, SessionRegistry>();
builder.Services.AddSingleton<CdbLocator>();
builder.Services.AddSingleton<ICdbSessionFactory, CdbSessionFactory>();

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<DumpDebuggerTools>();

await builder.Build().RunAsync();
