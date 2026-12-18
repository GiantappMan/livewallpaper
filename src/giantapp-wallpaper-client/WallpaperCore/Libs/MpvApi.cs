using NLog;
using Player.Shared;
using System.Diagnostics;
using System.Text;

namespace WallpaperCore.Libs;

/// <summary>
/// mpv播放器管理，管道通信
/// </summary>
public class MpvApi : IVideoApi
{
    #region filed
    private static readonly Logger _logger = LogManager.GetCurrentClassLogger();
    WallpaperSetting _setting = new();
    #endregion

    #region public properties
    public IntPtr MainHandle { get; private set; }
    public string? IPCServerName { get; private set; }
    public Process? Process { get; private set; }
    public bool ProcessLaunched { get; private set; }
    public bool IsRunning
    {
        get
        {
            if (!ProcessLaunched || Process == null)
                return false;
            try
            {
                if (Process.HasExited)
                {
                    ProcessLaunched = false;
                    return false;
                }
                return true;
            }
            catch (InvalidOperationException)
            {
                ProcessLaunched = false;
                return false;
            }
        }
    }
    public string PlayerPath { get; set; } = string.Empty;
    public static string DefaultPlayerPath { get; set; } = string.Empty;
    public uint Volume { get; set; } = 0;
    //单视频用 loop-file 原地回跳，避免 loop-playlist 重开文件重建解码器造成循环卡顿
    public bool LoopFile { get; set; } = true;

    #endregion

    #region constructs

    static MpvApi()
    {
        string currentFolder = Path.GetDirectoryName(Process.GetCurrentProcess().MainModule.FileName);
        DefaultPlayerPath = Path.Combine(currentFolder, "Assets\\Players\\Mpv\\mpv.exe");
    }

    public MpvApi(string? ipcServerName = null, int? pId = null, string? processName = null, string? playerPath = null)
    {
        PlayerPath = playerPath ?? DefaultPlayerPath;
        _logger.Info("PlayerPath: " + PlayerPath);

        if (ipcServerName != null)
        {
            IPCServerName = ipcServerName;
            //检查旧进程是否还存在
            if (pId != null)
            {
                try
                {
                    var runningProcesses = Process.GetProcesses();
                    if (runningProcesses.Any(p => p.Id == pId.Value))
                    {
                        Process = Process.GetProcessById(pId.Value);
                        ProcessLaunched = true;
                    }

                    if (Process == null || Process.HasExited || Process.ProcessName != processName)
                    {
                        ProcessLaunched = false;
                    }
                    else
                    {
                        try
                        {
                            Process.EnableRaisingEvents = true;
                            Process.Exited += (s, e) => ProcessLaunched = false;
                        }
                        catch (Exception ex)
                        {
                            _logger.Warn(ex, "Failed to subscribe mpv exit event.");
                        }
                        MainHandle = DeskTopHelper.FindDesktopChildWindowByProcessId(Process.Id);
                    }
                }
                catch (Exception ex)
                {
                    _logger.Warn(ex, "Failed to get mpv process.");
                    ProcessLaunched = false;
                }
            }
        }

        if (Process == null)
        {
            IPCServerName = $@"mpv{Guid.NewGuid()}";
        }
    }
    #endregion

    #region public
    //public static MpvApi? From(string path)
    //{
    //    if (!File.Exists(path))
    //        return null;

    //    return new MpvApi();
    //}

    public async Task<bool> LaunchAsync(string? playlist = null)
    {
        try
        {
            TerminatePreviousProcess();

            Process = new Process
            {
                EnableRaisingEvents = true,
            };
            Process.Exited += (s, e) =>
            {
                ProcessLaunched = false;
            };
            _logger.Info($"LaunchAsync {PlayerPath}");
            Process.StartInfo.FileName = PlayerPath;
            Process.StartInfo.Arguments = BuildLaunchArguments(playlist);
            //Process.StartInfo.UseShellExecute = false;
            var res = Process.Start();
            if (!res)
                return res;
            //var res = true;

            ProcessLaunched = true;
            //挂进主进程 Job：主程序崩溃/被强杀时连带终止 mpv，避免孤儿进程锁安装目录
            ChildProcessJob.Assign(Process);

            //Process = Process.GetProcessesByName("LiveWallpaper3_VideoPlayer")[0];
            //异步等待窗口句柄
            await Task.Run(async () =>
            {
                while (ProcessLaunched && Process.MainWindowHandle == IntPtr.Zero)
                {
                    //Thread.Sleep(100);
                    await Task.Delay(100);
                }
            });

            if (ProcessLaunched)
                MainHandle = Process.MainWindowHandle;
            return res;
        }
        catch (Exception ex)
        {
            ProcessLaunched = false;
            _logger.Error(ex, "Failed to launch mpv.");
            return false;
        }
    }

    public string BuildLaunchArguments(string? playlist = null)
    {
        StringBuilder args = new();

        if (playlist != null)
            args.Append($"--playlist=\"{playlist}\" ");

        //允许休眠
        args.Append("--stop-screensaver=no ");

        //设置解码模式为自动，如果条件允许，MPV会启动硬件解码
        string hwdec = _setting.HardwareDecoding ? "auto-safe" : "no";
        args.Append($"--hwdec={hwdec} ");

        string panscan = _setting.IsPanScan ? "1.0" : "0.0";
        //处理黑边
        args.Append($"--panscan={panscan} ");

        //保持比例
        args.Append("--keepaspect=yes ");

        //ipc
        args.Append($"--input-ipc-server={IPCServerName} ");

        //单文件原地无缝循环，多文件列表再交由 loop-playlist 循环
        args.Append(LoopFile ? "--loop-file=inf " : "--loop-file=no ");
        args.Append("--loop-playlist=inf ");

        //最小化
        args.Append("--window-minimized=yes ");

        //关闭logo显示
        args.Append("--no-osc ");

        //初始坐标
        args.Append("--geometry=-10000:-10000 ");

        //消除边框
        args.Append("--no-border ");

        //音量
        args.Append($"--volume={Volume} ");

        //禁用快捷键
        args.Append("--no-input-default-bindings ");

        //禁用系统媒体控制（Windows SMTC 卡片）与硬件媒体键，避免壁纸出现在系统媒体控制面板中
        args.Append("--media-controls=no ");
        args.Append("--input-media-keys=no ");

        return args.ToString();
    }

    public IntPtr ResolveMainHandle()
    {
        if (DeskTopHelper.IsValidWindow(MainHandle))
            return MainHandle;

        if (!IsRunning || Process == null)
        {
            MainHandle = IntPtr.Zero;
            return IntPtr.Zero;
        }

        var found = DeskTopHelper.FindDesktopChildWindowByProcessId(Process.Id);
        if (found == IntPtr.Zero)
        {
            try
            {
                Process.Refresh();
                if (DeskTopHelper.IsValidWindow(Process.MainWindowHandle))
                    found = Process.MainWindowHandle;
            }
            catch (Exception ex)
            {
                _logger.Warn(ex, "Failed to refresh mpv MainWindowHandle.");
            }
        }

        MainHandle = found;
        return MainHandle;
    }

    public void Quit()
    {
        SendMessage(IPCServerName, "quit");
    }

    public string? GetPath()
    {
        return SendMessage(IPCServerName, "get_property", "path")?.ToString();
    }

    public object? LoadList(string playlist)
    {
        return SendMessage(IPCServerName, "loadlist", playlist, "replace");
    }

    public void LoadFile(string file)
    {
        if (Process == null)
            return;
        SendMessage(IPCServerName, "loadfile", file, "replace");
    }

    internal int GetPlayIndex()
    {
        var res = SendMessage(IPCServerName, "get_property", "playlist-pos");
        if (res == null)
            return 0;
        return Convert.ToInt32(res.ToString());
    }

    public void Pause()
    {
        SendMessage(IPCServerName, "set_property", "pause", true);
    }

    public void Resume()
    {
        SendMessage(IPCServerName, "set_property", "pause", false);
    }

    public void Stop()
    {
        //mpv 关闭视频 进程会退出
        SendMessage(IPCServerName, "stop");
        ProcessLaunched = false;
        //Pause();

        //加载空文件
        //SendMessage(IPCServerName, "loadfile", "");
    }

    public void SetVolume(uint volume)
    {
        Volume = volume;
        SendMessage(IPCServerName, "set_property", "volume", volume);
    }

    public void SetHwdec(bool enabled)
    {
        SendMessage(IPCServerName, "set_property", "hwdec", enabled ? "auto-safe" : "no");
    }

    //public void SetLoopPlaylist(bool enabled)
    //{
    //    SendMessage(IPCServerName, "set_property", "loop-playlist", enabled ? "inf" : "no");
    //}

    public void SetLoopFile(bool enabled)
    {
        LoopFile = enabled;
        if (ProcessLaunched)
            SendMessage(IPCServerName, "set_property", "loop-file", enabled ? "inf" : "no");
    }

    public void SetPanAndScan(bool enabled)
    {
        SendMessage(IPCServerName, "set_property", "panscan", enabled ? "1.0" : "0.0");
    }

    public void ApplySetting(WallpaperSetting setting)
    {
        _setting = setting;
        if (!ProcessLaunched)
            return;

        SetVolume(Volume);
        SetHwdec(setting.HardwareDecoding);
        SetPanAndScan(setting.IsPanScan);
    }

    //获取播放进度
    public double GetProgress()
    {
        var res = SendMessage(IPCServerName, "get_property", "percent-pos");
        if (res == null)
            return 0;
        return Convert.ToDouble(res.ToString());
    }

    //获取播放了多少秒
    public double GetTimePos()
    {
        var res = SendMessage(IPCServerName, "get_property", "time-pos");
        if (res == null)
            return -1;
        return Convert.ToDouble(res.ToString());
    }

    //获取播放总时长
    public double GetDuration()
    {
        var res = SendMessage(IPCServerName, "get_property", "duration");
        if (res == null)
            return -1;
        return Convert.ToDouble(res.ToString());
    }

    //设置播放进度
    public void SetProgress(double progress)
    {
        SendMessage(IPCServerName, "set_property", "percent-pos", progress);
    }

    #endregion

    #region private
    //启动新 mpv 前确保旧进程彻底退出：挂载到 WorkerW 的无边框窗口不响应 CloseMainWindow，
    //若不等待/强杀，旧进程会残留在新壁纸背后导致切屏或重启时闪现旧画面
    private void TerminatePreviousProcess()
    {
        var oldProcess = Process;
        Process = null;
        MainHandle = IntPtr.Zero;
        if (oldProcess == null)
            return;

        try
        {
            if (!oldProcess.HasExited)
            {
                if (!oldProcess.WaitForExit(300))
                {
                    oldProcess.Kill();
                    oldProcess.WaitForExit(1000);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Warn(ex, "Failed to terminate previous mpv process.");
        }
        finally
        {
            oldProcess.Dispose();
        }
    }

    private object? SendMessage(string? serverName, params object[] command)
    {
        if (serverName == null)
            return null;

        try
        {
            if (Process == null || Process.HasExited)
            {
                ProcessLaunched = false;
                return null;
            }
        }
        catch (InvalidOperationException ex)
        {
            _logger.Warn(ex, "Failed to get mpv process.");
            ProcessLaunched = false;
            return null;
        }

        string id = Guid.NewGuid().ToString();
        using IpcClient client = new(serverName);
        IpcPayload? res = client.Send(new IpcPayload
        {
            Command = command,
            RequestId = id
        });

        if (res?.RequestId == id)
        {
            return res.Data;
        }

        return null;
    }

    #endregion
}
