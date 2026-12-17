using NLog;
using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Client.Libs;

/// <summary>
/// 同用户单实例命名管道转发：浏览器拉起 livewallpaper3:// 或重复启动客户端时，
/// 将目标壳路由发给已在运行的客户端实例并置顶，避免杀旧启新打断壁纸与下载。
/// </summary>
public static class SingleInstanceIpc
{
    private static readonly Logger _logger = LogManager.GetCurrentClassLogger();
    private static readonly object _gate = new();
    private static CancellationTokenSource? _serverCts;

    public static string DefaultPipeName => BuildPipeName(Environment.UserName);

    public static string BuildPipeName(string? userName)
    {
        var sb = new StringBuilder("LiveWallpaper3_IPC_");
        string raw = string.IsNullOrEmpty(userName) ? "default" : userName!;
        foreach (char c in raw)
        {
            sb.Append(char.IsLetterOrDigit(c) ? c : '_');
        }
        return sb.ToString();
    }

    public static void StartServer(Action<string?> onShellRequest, string? pipeName = null)
    {
        string targetPipe = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName!;
        lock (_gate)
        {
            StopServerLocked();
            _serverCts = new CancellationTokenSource();
            var token = _serverCts.Token;
            _ = Task.Run(() => RunServerLoopAsync(targetPipe, onShellRequest, token), token);
        }
    }

    public static void StopServer()
    {
        lock (_gate)
        {
            StopServerLocked();
        }
    }

    private static void StopServerLocked()
    {
        if (_serverCts == null)
            return;
        try
        {
            _serverCts.Cancel();
        }
        catch { }
        _serverCts.Dispose();
        _serverCts = null;
    }

    public static bool TryForward(string? shellPath, string? pipeName = null, int connectTimeoutMs = 400)
    {
        string targetPipe = string.IsNullOrWhiteSpace(pipeName) ? DefaultPipeName : pipeName!;
        try
        {
            using var client = new NamedPipeClientStream(".", targetPipe, PipeDirection.InOut, PipeOptions.None);
            client.Connect(connectTimeoutMs);
            client.ReadMode = PipeTransmissionMode.Byte;

            using var writer = new StreamWriter(client, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };
            using var reader = new StreamReader(client, Encoding.UTF8, false, 1024, leaveOpen: true);

            string payload = string.IsNullOrEmpty(shellPath) ? "SHOW" : $"OPEN\t{shellPath}";
            writer.WriteLine(payload);

            var readTask = reader.ReadLineAsync();
            if (readTask.Wait(1000) && string.Equals(readTask.Result, "OK", StringComparison.Ordinal))
                return true;

            return false;
        }
        catch (TimeoutException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (Exception ex)
        {
            _logger.Warn(ex, "SingleInstanceIpc.TryForward failed");
            return false;
        }
    }

    private static async Task RunServerLoopAsync(string pipeName, Action<string?> onShellRequest, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            NamedPipeServerStream? server = null;
            try
            {
                server = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);

                await server.WaitForConnectionAsync(token).ConfigureAwait(false);
                // 读取单条指令并回复 ACK 后继续监听下一次连接
                await HandleConnectionAsync(server, onShellRequest).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "SingleInstanceIpc server loop error");
                try { await Task.Delay(200, token).ConfigureAwait(false); } catch { break; }
            }
            finally
            {
                try { server?.Dispose(); } catch { }
            }
        }
    }

    private static async Task HandleConnectionAsync(NamedPipeServerStream server, Action<string?> onShellRequest)
    {
        using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
        using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

        string? line = await reader.ReadLineAsync().ConfigureAwait(false);
        if (line == null)
            return;

        string? shellPath = null;
        if (line.StartsWith("OPEN\t", StringComparison.Ordinal))
        {
            shellPath = line.Substring("OPEN\t".Length);
        }
        else if (!string.Equals(line, "SHOW", StringComparison.Ordinal))
        {
            return;
        }

        await writer.WriteLineAsync("OK").ConfigureAwait(false);
        try
        {
            onShellRequest(shellPath);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "SingleInstanceIpc callback failed");
        }
    }
}
