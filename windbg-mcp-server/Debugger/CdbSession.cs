// Copyright (c) 2026 Alex Cherkasov. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Threading.Channels;

namespace WinDbgMcpServer.Debugger;

public sealed class CdbSession : IAsyncDisposable
{
    private readonly string _cdbPath;
    private readonly string _dumpPath;
    private readonly string _symbolPath;
    private readonly string? _imagePath;
    private readonly int _maxCapturedLinesPerCommand;
    private readonly SemaphoreSlim _commandLock = new(1, 1);
    private readonly Channel<string> _lineChannel = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });

    private Process? _process;
    private Task? _stdoutPump;
    private Task? _stderrPump;
    private int _isDisposed;

    public string SessionId { get; } = Guid.NewGuid().ToString("N");
    public DateTimeOffset CreatedUtc { get; } = DateTimeOffset.UtcNow;

    public CdbSession(
        string cdbPath,
        string dumpPath,
        string symbolPath,
        string? imagePath,
        int maxCapturedLinesPerCommand)
    {
        _cdbPath = cdbPath;
        _dumpPath = Path.GetFullPath(dumpPath);
        _symbolPath = symbolPath;
        _imagePath = string.IsNullOrWhiteSpace(imagePath) ? null : imagePath;
        _maxCapturedLinesPerCommand = maxCapturedLinesPerCommand;
    }

    public async Task StartAsync(IEnumerable<string> startupCommands, TimeSpan startupTimeout, CancellationToken cancellationToken)
    {
        if (!File.Exists(_dumpPath))
        {
            throw new FileNotFoundException("Dump file not found.", _dumpPath);
        }

        var args = BuildArguments();
        _process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = _cdbPath,
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            },
            EnableRaisingEvents = true
        };

        if (!_process.Start())
        {
            throw new InvalidOperationException("Failed to start cdb.exe.");
        }

        _stdoutPump = PumpAsync(_process.StandardOutput, "stdout");
        _stderrPump = PumpAsync(_process.StandardError, "stderr");

        // Probe readiness with a marker-based command.
        await ExecuteInternalAsync("version", startupTimeout, cancellationToken);

        foreach (var command in startupCommands)
        {
            if (!string.IsNullOrWhiteSpace(command))
            {
                await ExecuteInternalAsync(command, startupTimeout, cancellationToken);
            }
        }
    }

    public Task<DebuggerCommandResult> ExecuteAsync(string command, TimeSpan timeout, CancellationToken cancellationToken)
        => ExecuteInternalAsync(command, timeout, cancellationToken);

    private async Task<DebuggerCommandResult> ExecuteInternalAsync(string command, TimeSpan timeout, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_isDisposed != 0, this);

        if (_process is null)
        {
            throw new InvalidOperationException("Debugger process has not been started.");
        }

        if (_process.HasExited)
        {
            throw new InvalidOperationException($"Debugger process already exited with code {_process.ExitCode}.");
        }

        if (string.IsNullOrWhiteSpace(command))
        {
            throw new ArgumentException("Debugger command is required.", nameof(command));
        }

        await _commandLock.WaitAsync(cancellationToken);
        try
        {
            var startMarker = $"__MCP_BEGIN_{Guid.NewGuid():N}__";
            var endMarker = $"__MCP_END_{Guid.NewGuid():N}__";
            var wireCommand = $".echo {startMarker}; {command}; .echo {endMarker}";

            await _process.StandardInput.WriteLineAsync(wireCommand);
            await _process.StandardInput.FlushAsync();

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);

            var rawLines = new List<string>();
            var capture = false;
            var seenAnyOutput = false;
            var truncated = false;

            while (true)
            {
                string line;
                try
                {
                    line = await _lineChannel.Reader.ReadAsync(cts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    await KillAsync();
                    throw new TimeoutException($"Debugger command timed out after {timeout.TotalSeconds:n0} seconds: {command}");
                }

                if (line.Contains(startMarker, StringComparison.Ordinal))
                {
                    capture = true;
                    continue;
                }

                if (!capture)
                {
                    continue;
                }

                if (line.Contains(endMarker, StringComparison.Ordinal))
                {
                    break;
                }

                seenAnyOutput = true;
                if (rawLines.Count < _maxCapturedLinesPerCommand)
                {
                    rawLines.Add(line);
                }
                else
                {
                    truncated = true;
                }
            }

            return new DebuggerCommandResult(
                command,
                string.Join(Environment.NewLine, rawLines).Trim(),
                seenAnyOutput,
                truncated);
        }
        finally
        {
            _commandLock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken)
    {
        if (_process is null || _process.HasExited)
        {
            return;
        }

        try
        {
            await _process.StandardInput.WriteLineAsync("q");
            await _process.StandardInput.FlushAsync();
        }
        catch
        {
            // Fall back to kill below.
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            await _process.WaitForExitAsync(cts.Token);
        }
        catch
        {
            await KillAsync();
        }
    }

    public async Task KillAsync()
    {
        if (_process is null || _process.HasExited)
        {
            return;
        }

        try
        {
            _process.Kill(entireProcessTree: true);
        }
        catch
        {
            // ignore
        }

        try
        {
            await _process.WaitForExitAsync();
        }
        catch
        {
            // ignore
        }
    }

    private async Task PumpAsync(StreamReader reader, string streamName)
    {
        try
        {
            while (true)
            {
                var line = await reader.ReadLineAsync();
                if (line is null)
                {
                    break;
                }

                await _lineChannel.Writer.WriteAsync($"[{streamName}] {line}");
            }
        }
        catch (Exception ex)
        {
            await _lineChannel.Writer.WriteAsync($"[{streamName}] <pump error> {ex.Message}");
        }
    }

    private string BuildArguments()
    {
        var parts = new List<string>
        {
            "-lines",
            "-y", Quote(_symbolPath),
            "-z", Quote(_dumpPath)
        };

        if (!string.IsNullOrWhiteSpace(_imagePath))
        {
            parts.Add("-i");
            parts.Add(Quote(_imagePath!));
        }

        return string.Join(' ', parts);
    }

    private static string Quote(string value)
        => value.Contains(' ') ? $"\"{value}\"" : value;

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _isDisposed, 1) != 0)
        {
            return;
        }

        try
        {
            await CloseAsync(CancellationToken.None);
        }
        finally
        {
            if (_stdoutPump is not null) await _stdoutPump;
            if (_stderrPump is not null) await _stderrPump;
            _process?.Dispose();
            _commandLock.Dispose();
            _lineChannel.Writer.TryComplete();
        }
    }
}

public sealed record DebuggerCommandResult(
    string Command,
    string Output,
    bool HadOutput,
    bool OutputTruncated);
