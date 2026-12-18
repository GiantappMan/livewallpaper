using NLog;
using System.Collections.Concurrent;
using System.Text.Json;
using Windows.Win32;
using WallpaperCore.Libs;
using System.Resources;
using System.Windows.Forms;
using System.Diagnostics;

namespace WallpaperCore;

/// <summary>
/// 暴露壁纸API
/// </summary>
public static class WallpaperApi
{
    static readonly System.Timers.Timer _timer = new(1000);
    static readonly WindowStateChecker _windowStateChecker = new(_timer);
    static readonly SemaphoreSlim _displayRefreshLock = new(1, 1);

    #region properties

    public static Logger Logger { get; } = LogManager.GetCurrentClassLogger();
    //运行中的屏幕和对应的播放列表，线程安全
    public static ConcurrentDictionary<uint, WallpaperManager> RunningWallpapers { get; private set; } = new();

    public static ApiSettings Settings { get; set; } = new();
    //上次获取的壁纸
    public static Wallpaper[] LastWallpapers { get; set; } = new Wallpaper[0];

    public static JsonSerializerOptions JsonOptitons { get; private set; } = new JsonSerializerOptions
    {
        IncludeFields = true,
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static System.Timers.Timer Timer { get => _timer; }
    public static VideoPlayer DefaultVideoPlayer { get; set; } = VideoPlayer.MPV_Player;

    #endregion
    static WallpaperApi()
    {
        _windowStateChecker.WindowStateChanged += Instance_WindowStateChanged;

        //禁用DPI
        SetPerMonitorV2DpiAwareness();
    }

    private static void Instance_WindowStateChanged(WindowStateChecker.WindowState state, Screen targetScreen)
    {
        System.Diagnostics.Debug.WriteLine($"{state},{targetScreen.DeviceName}");
        Logger.Info($"{state},{targetScreen.DeviceName}");
        var screenIndex = GetScreens().ToList().FindIndex(x => x.DeviceName == targetScreen.DeviceName);
        if (screenIndex < 0)
            return;
        var manger = GetRunningManager((uint)screenIndex);
        manger.SetScreenMaximized(state == WindowStateChecker.WindowState.Maximized);
    }

    //最近一次检测到的遮挡壁纸的窗口
    public static List<CoveringWindowInfo> GetCoveringWindows()
    {
        return WindowStateChecker.GetCoveringWindows();
    }

    #region events

    #endregion

    #region public method

    //一次性获取目录内的壁纸
    public static Wallpaper[] GetWallpapers(params string[] directories)
    {
        var wallpapers = new List<Wallpaper>();
        foreach (var directory in directories)
        {
            wallpapers.AddRange(EnumerateWallpapersAsync(directory));
        }

        //按meta.createTime创建日期倒序
        wallpapers.Sort((a, b) =>
        {
            if (b.Meta.CreateTime == null || a.Meta.CreateTime == null)
            {
                return -1;
            }
            return b.Meta.CreateTime.Value.CompareTo(a.Meta.CreateTime.Value);
        });

        LastWallpapers = wallpapers.ToArray();
        return LastWallpapers;
    }

    //枚举目录内的壁纸
    public static IEnumerable<Wallpaper> EnumerateWallpapersAsync(string directory)
    {
        //目录不存在
        if (!Directory.Exists(directory))
            yield break;

        // 遍历目录文件，筛选壁纸
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            var fileInfo = new FileInfo(file);

            if (fileInfo.FullName.Contains(Wallpaper.MetaFolder))
            {
                continue;
            }

            //下载中的半成品跳过：无封面会触发截图，残缺文件会让 mpv 长时间不退出
            if (DownloadingFiles.Contains(fileInfo.FullName))
            {
                continue;
            }

            // 符合支持格式的
            if (Wallpaper.IsSupportedFile(fileInfo.Extension) || fileInfo.Extension == ".group")
            {
                Wallpaper? wallpaper = Wallpaper.From(file);
                if (wallpaper == null)
                    continue;

                yield return wallpaper;
            }
        }
    }

    //获取屏幕信息
    public static Screen[] GetScreens()
    {
        var res = Screen.AllScreens;
        //根据bounds x坐标排序,按逗号分隔，x坐标是第一个
        Array.Sort(res, (a, b) =>
        {
            var aBounds = a.Bounds;
            var bBounds = b.Bounds;
            return aBounds.X.CompareTo(bBounds.X);
        });
        return res;
    }

    public static Screen? GetScreen(uint screenIndex, Screen[]? screens = null)
    {
        screens ??= GetScreens();

        if (screenIndex < screens.Length)
            return screens[screenIndex];
        return null;
    }

    //显示壁纸
    public static async Task<bool> ShowWallpaper(Wallpaper wallpaper, WallpaperManager? customManager = null)
    {
        if (wallpaper.RunningInfo.ScreenIndexes.Length == 0)
            return false;

        foreach (var screenIndex in wallpaper.RunningInfo.ScreenIndexes)
        {
            var manager = GetRunningManager(screenIndex, customManager);
            var tmp = (Wallpaper)wallpaper.Clone();
            tmp.RunningInfo.ScreenIndexes = new uint[] { screenIndex };
            var screen = GetScreen(screenIndex);
            //屏幕可能拔了
            if (screen == null)
                continue;
            manager.Wallpaper = tmp;
            await manager.Play();

            //设置音量，因为音量是全局控制
            var volume = screenIndex == Settings.AudioSourceIndex ? Settings.Volume : 0;
            manager.SetVolume(volume);
        }

        if (!Timer.Enabled)
            Timer.Start();

        return true;
    }

    //播放列表中的下一个壁纸
    public static async Task<bool> PlayNextInPlaylist(Wallpaper wallpaper)
    {
        var screenIndex = wallpaper.RunningInfo.ScreenIndexes[0];
        var manager = GetRunningManager(screenIndex);
        wallpaper = manager.Wallpaper ?? wallpaper;
        wallpaper.IncrementPlayIndex();
        var res = await ShowWallpaper(wallpaper);
        return res;
    }

    //播放列表中的上一个壁纸
    public static async Task<bool> PlayPrevInPlaylist(Wallpaper wallpaper)
    {
        var screenIndex = wallpaper.RunningInfo.ScreenIndexes[0];
        var manager = GetRunningManager(screenIndex);
        wallpaper = manager.Wallpaper ?? wallpaper;
        wallpaper.DecrementPlayIndex();
        var res = await ShowWallpaper(wallpaper);
        return res;
    }

    //删除壁纸
    public static bool DeleteWallpaper(params Wallpaper[] wallpapers)
    {
        bool res = true;
        foreach (var wallpaper in wallpapers)
        {
            foreach (var item in RunningWallpapers)
            {
                bool isPlaying = item.Value.CheckIsPlaying(wallpaper);
                if (isPlaying)
                {
                    //CloseWallpaper(item.Key);//正在播放关闭壁纸
                    StopWallpaper((int)item.Key);
                    Thread.Sleep(100);
                }
            }

            try
            {
                string projectJsonFile = Path.Combine(wallpaper.Dir, "project.json");
                if (File.Exists(projectJsonFile))
                {
                    //旧壁纸
                    //读取json
                    var oldData = JsonSerializer.Deserialize<V2ProjectInfo>(File.ReadAllText(projectJsonFile), JsonOptitons);

                    //删除封面
                    if (oldData?.Preview != null)
                    {
                        string oldCoverFile = Path.Combine(wallpaper.Dir, oldData.Preview);
                        if (File.Exists(oldCoverFile))
                            File.Delete(oldCoverFile);
                    }

                    //删除project.json
                    File.Delete(projectJsonFile);

                    //删除壁纸
                    File.Delete(wallpaper.FilePath);

                    //删除option.json
                    string optionJsonFile = Path.Combine(wallpaper.Dir, "option.json");
                    if (File.Exists(optionJsonFile))
                        File.Delete(optionJsonFile);

                    //如果当前目录空了，删除当前文件夹
                    if (Directory.GetFiles(wallpaper.Dir).Length == 0 && Directory.GetDirectories(wallpaper.Dir).Length == 0)
                        Directory.Delete(wallpaper.Dir);
                    continue;
                }

                File.Delete(wallpaper.FilePath);

                //存在meta删除meta
                string fileName = Path.GetFileNameWithoutExtension(wallpaper.FileName);

                //-----------------↓v3.0
                string metaJsonFile_3_0 = Path.Combine(wallpaper.Dir, $"{fileName}.meta.json");
                if (File.Exists(metaJsonFile_3_0))
                    File.Delete(metaJsonFile_3_0);

                //存在cover删除cover
                string coverFile_3_0 = Path.Combine(wallpaper.Dir, $"{fileName}.cover{Path.GetExtension(wallpaper.Meta.Cover)}");
                if (File.Exists(coverFile_3_0))
                    File.Delete(coverFile_3_0);

                //存在setting删除setting
                string settingJsonFile_3_0 = Path.Combine(wallpaper.Dir, $"{fileName}.setting.json");
                if (File.Exists(settingJsonFile_3_0))
                    File.Delete(settingJsonFile_3_0);

                //-----------------↓v3.1
                string metaJsonFile_3_1 = Path.Combine(wallpaper.Dir, Wallpaper.MetaFolder, $"{fileName}.meta.json");
                if (File.Exists(metaJsonFile_3_1))
                    File.Delete(metaJsonFile_3_1);

                //存在cover删除cover
                string coverFile_3_1 = Path.Combine(wallpaper.Dir, Wallpaper.MetaFolder, $"{fileName}.cover{Path.GetExtension(wallpaper.Meta.Cover)}");
                if (File.Exists(coverFile_3_1))
                    File.Delete(coverFile_3_1);

                //存在setting删除setting
                string settingJsonFile_3_1 = Path.Combine(wallpaper.Dir, Wallpaper.MetaFolder, $"{fileName}.setting.json");
                if (File.Exists(settingJsonFile_3_1))
                    File.Delete(settingJsonFile_3_1);

                //如果文件夹空了，删除文件夹
                if (Directory.GetFiles(wallpaper.Dir).Length == 0 && Directory.GetDirectories(wallpaper.Dir).Length == 0)
                    Directory.Delete(wallpaper.Dir);
            }
            catch (Exception ex)
            {
                res = false;
                Logger?.Warn($"删除壁纸失败：{wallpaper.FilePath} ${ex}");
            }

            res = res && true;
        }
        return res;
    }

    ////下载壁纸
    //public static void DownloadWallpaper(string saveDirectory, Wallpaper wallpapers, Playlist? toPlaylist)
    //{
    //}

    //暂停壁纸
    public static void PauseWallpaper(params int[] screenIndexs)
    {
        if (screenIndexs.Length == 0)
            screenIndexs = Enumerable.Range(0, GetScreens().Length).ToArray();

        foreach (var screenIndex in screenIndexs)
        {
            if (screenIndex < 0)
                continue;
            var manger = GetRunningManager((uint)screenIndex);
            manger.Pause();
        }
    }

    //恢复壁纸
    public static void ResumeWallpaper(params int[] screenIndexs)
    {
        if (screenIndexs.Length == 0)
            screenIndexs = Enumerable.Range(0, GetScreens().Length).ToArray();

        foreach (var screenIndex in screenIndexs)
        {
            if (screenIndex < 0)
                continue;
            var manger = GetRunningManager((uint)screenIndex);
            manger.Resume();
        }
    }
    ////关闭壁纸
    //public static void CloseWallpaper(uint screenIndex = 0)
    //{
    //    var manager = GetRunningManager(screenIndex);
    //    manager.Stop();
    //    //RunningWallpapers.TryRemove(screenIndex, out _);
    //}

    //显示器插拔或分辨率变化：优先原地校准现有壁纸窗口位置与尺寸，避免无故重启播放器导致切屏闪烁
    public static async Task RefreshDisplayAsync()
    {
        await _displayRefreshLock.WaitAsync();
        try
        {
            //先刷新一次全屏/遮挡状态，避免刚进入或刚退出独占全屏时读到滞后状态
            _windowStateChecker.CheckNow();

            var screens = GetScreens();
            var entries = RunningWallpapers.ToArray();

            foreach (var entry in entries)
            {
                uint screenIndex = entry.Key;
                var manager = entry.Value;
                var screen = GetScreen(screenIndex, screens);

                if (screen == null)
                {
                    //该序号对应的显示器已拔出，彻底停掉并清理
                    await manager.StopAndWaitAsync();
                    RunningWallpapers.TryRemove(screenIndex, out _);
                    continue;
                }

                if (manager.Wallpaper == null)
                    continue;

                await manager.OnDisplayChangedAsync(screen.Bounds);
            }
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "RefreshDisplayAsync");
        }
        finally
        {
            _displayRefreshLock.Release();
        }
    }

    //重新关闭播放当前壁纸
    public static async Task RePlayWallpaper()
    {
        //获取快照
        var snap = GetSnapshot();
        //等待所有壁纸彻底停止后再恢复，避免旧播放器未退出就启动新实例
        await StopWallpaperAsync();
        //恢复快照
        await RestoreFromSnapshot(snap);
    }

    private static async Task StopWallpaperAsync(params int[] screenIndexs)
    {
        if (screenIndexs.Length == 0)
        {
            foreach (var entry in RunningWallpapers.ToArray())
            {
                await entry.Value.StopAndWaitAsync();
            }
            return;
        }

        foreach (var screenIndex in screenIndexs)
        {
            if (screenIndex < 0)
                continue;
            var manger = GetRunningManager((uint)screenIndex);
            await manger.StopAndWaitAsync();
        }
    }

    //public static void StopNoScreenWallpaper()
    //{
    //    foreach (var item in RunningWallpapers)
    //    {
    //        var screenIndexes = item.Value.Wallpaper?.RunningInfo.ScreenIndexes;
    //        //如果当前屏幕已不存在就关闭
    //        if (screenIndexes != null && screenIndexes.Length > 0)
    //        {
    //            foreach (var screenIndex in screenIndexes)
    //            {
    //                if (GetScreen(screenIndex) == null)
    //                {
    //                    StopWallpaper((int)screenIndex);
    //                    break;
    //                }
    //            }
    //        }
    //    }
    //}

    //停止壁纸
    public static void StopWallpaper(params int[] screenIndexs)
    {
        if (screenIndexs.Length == 0)
            screenIndexs = Enumerable.Range(0, GetScreens().Length).ToArray();

        foreach (var screenIndex in screenIndexs)
        {
            if (screenIndex < 0)
                continue;
            var manger = GetRunningManager((uint)screenIndex);
            manger.Stop();
        }
    }

    //设置音量
    public static void ApplySetting()
    {
        var screenIndexs = Enumerable.Range(0, GetScreens().Length).ToArray();
        foreach (var item in screenIndexs)
        {
            var manger = GetRunningManager((uint)item);
            var volume = item == Settings.AudioSourceIndex ? Settings.Volume : 0;
            manger.SetVolume(volume);
            //var currentWallpaper = manger.GetRunningWallpaper();
            ////播放列表的当前壁纸
            //if (currentWallpaper != null)
            //{
            //    //一次只设置一个音量，其他的设为0
            //    var setting = (WallpaperSetting)currentWallpaper.Setting.Clone();
            //    setting.Volume = item == screenIndex ? volume : 0;
            //    SetWallpaperSetting(setting, currentWallpaper);
            //}
        }
    }

    public static async Task Dispose()
    {
        foreach (var item in RunningWallpapers)
        {
            await item.Value.Dispose();
        }

        RunningWallpapers.Clear();
        _windowStateChecker.WindowStateChanged -= Instance_WindowStateChanged;
        _windowStateChecker.Stop();
        Timer.Stop();
    }

    //获取快照
    public static WallpaperApiSnapshot GetSnapshot()
    {
        var res = new WallpaperApiSnapshot
        {
            Data = new List<(Wallpaper Wallpaper, WallpaperManagerSnapshot SnapshotData)>(),
            ApiSettings = (ApiSettings)Settings.Clone()
        };

        foreach (var item in RunningWallpapers)
        {
            var snapshotData = item.Value.GetSnapshot();
            if (item.Value.Wallpaper != null)
            {
                item.Value.Wallpaper.RunningInfo.ScreenIndexes = new uint[] { item.Key };
                res.Data.Add((item.Value.Wallpaper, snapshotData));
            }
        }

        return res;
    }

    //[Obsolete]
    ////创建壁纸
    //public static bool CreateWallpaper(string title, string cover, string path, string saveFolder)
    //{
    //    var wallpaper = Wallpaper.From(path);
    //    if (wallpaper == null)
    //        return false;

    //    wallpaper.CoverPath = cover;
    //    wallpaper.Meta.Title = title;
    //    return CreateWallpaper(wallpaper, saveFolder);
    //}

    public static bool CreateWallpaper(Wallpaper wallpaper, string saveFolder)
    {
        if (wallpaper == null || wallpaper.CoverPath == null)
            return false;

        bool isPlaylist = wallpaper.Meta.IsPlaylist();
        if (isPlaylist)
        {
            if (wallpaper.Meta.Wallpapers.Count == 0)
                return false;
        }
        else
        {
            if (wallpaper.FilePath == null)
                return false;
        }

        EnsureDir(saveFolder);

        string? path = wallpaper.FilePath;
        string cover = wallpaper.CoverPath;

        string saveFileName = Guid.NewGuid().ToString();
        string extension = Path.GetExtension(path);
        string savePath = Path.Combine(saveFolder, saveFileName + extension);
        if (isPlaylist)
        {
            extension = ".playlist";
            savePath = Path.Combine(saveFolder, saveFileName + extension);
            File.WriteAllText(savePath, "占位符，表示当前是一个播放列表");
        }
        else
        {
            //保存到目录
            File.Copy(path, savePath);
        }

        if (!string.IsNullOrEmpty(cover))
        {
            //移动cover位置
            string coverExtension = Path.GetExtension(cover);
            string coverSavePath = Path.Combine(saveFolder, $"{saveFileName}.cover{coverExtension}");
            File.Copy(cover, coverSavePath);
            wallpaper.Meta.Cover = $"{saveFileName}.cover{coverExtension}";
        }

        //保存meta
        wallpaper.Meta.CreateTime = DateTime.Now;
        string metaJsonFile = Path.Combine(saveFolder, $"{saveFileName}.meta.json");
        File.WriteAllText(metaJsonFile, JsonSerializer.Serialize(wallpaper.Meta, JsonOptitons));

        ////保存setting
        //string settingJsonFile = Path.Combine(saveFolder, $"{saveName}.setting.json");
        //File.WriteAllText(settingJsonFile, JsonConvert.SerializeObject(new PlaylistSetting(), JsonSettings));

        return true;
    }
    //编辑壁纸
    public static bool UpdateWallpaper(string title, string? cover, string? path, Wallpaper oldWallpaper)
    {
        if (oldWallpaper.Dir == null || oldWallpaper.FileName == null)
            return false;

        string saveFolder = oldWallpaper.Dir;
        string saveFileName = Path.GetFileNameWithoutExtension(oldWallpaper.FileName);

        //保存到目录,文件变了
        if (path != oldWallpaper.FilePath)
        {
            //删除旧壁纸
            if (File.Exists(oldWallpaper.FilePath))
                File.Delete(oldWallpaper.FilePath);

            string extension = Path.GetExtension(path);
            string savePath = Path.Combine(saveFolder, saveFileName + extension);
            File.Copy(path, savePath, true);
        }

        //移动cover位置
        string coverExtension = Path.GetExtension(cover);
        string coverSavePath = Path.Combine(saveFolder, $"{saveFileName}.cover{coverExtension}");
        File.Copy(cover, coverSavePath, true);

        //保存meta
        oldWallpaper.Meta.Title = title;
        oldWallpaper.Meta.UpdateTime = DateTime.Now;
        oldWallpaper.Meta.Cover = $"{saveFileName}.cover{coverExtension}";
        string metaJsonFile = Path.Combine(saveFolder, $"{saveFileName}.meta.json");
        File.WriteAllText(metaJsonFile, JsonSerializer.Serialize(oldWallpaper.Meta, JsonOptitons));
        return true;
    }
    public static bool UpdateWallpaper(Wallpaper newWallpaper, Wallpaper oldWallpaper)
    {
        if (oldWallpaper.Dir == null || oldWallpaper.FileName == null)
            return false;

        string saveFolder = oldWallpaper.Dir;
        string saveFileName = Path.GetFileNameWithoutExtension(oldWallpaper.FileName);

        //保存到目录,文件变了
        if (newWallpaper.FilePath != oldWallpaper.FilePath)
        {
            //删除旧壁纸
            if (File.Exists(oldWallpaper.FilePath))
                File.Delete(oldWallpaper.FilePath);

            string extension = Path.GetExtension(newWallpaper.FilePath);
            string savePath = Path.Combine(saveFolder, saveFileName + extension);
            File.Copy(newWallpaper.FilePath, savePath, true);
        }

        //移动cover位置
        if (!string.IsNullOrEmpty(newWallpaper.CoverPath) && newWallpaper.CoverPath != oldWallpaper.CoverPath)
        {
            string coverExtension = Path.GetExtension(newWallpaper.CoverPath);
            string coverSavePath = Path.Combine(saveFolder, Wallpaper.MetaFolder, $"{saveFileName}.cover{coverExtension}");
            EnsureDir(coverSavePath, true);
            File.Copy(newWallpaper.CoverPath, coverSavePath, true);
            newWallpaper.Meta.Cover = $"{saveFileName}.cover{coverExtension}";
        }

        //保存meta
        newWallpaper.Meta.UpdateTime = DateTime.Now;
        string metaJsonFile = Path.Combine(saveFolder, Wallpaper.MetaFolder, $"{saveFileName}.meta.json");
        File.WriteAllText(metaJsonFile, JsonSerializer.Serialize(newWallpaper.Meta, JsonOptitons));

        //移除旧格式project.json
        string projectJsonFile = Path.Combine(saveFolder, "project.json");
        if (File.Exists(projectJsonFile))
            File.Delete(projectJsonFile);

        return true;
    }

    //设置壁纸配置
    public static bool SetWallpaperSetting(WallpaperSetting setting, Wallpaper wallpaper)
    {
        if (wallpaper.Dir == null || wallpaper.FileName == null)
            return false;

        string saveFolder = wallpaper.Dir;
        string saveFileName = Path.GetFileNameWithoutExtension(wallpaper.FileName);

        //保存setting
        string settingJsonFile = Path.Combine(saveFolder, Wallpaper.MetaFolder, $"{saveFileName}.setting.json");
        File.WriteAllText(settingJsonFile, JsonSerializer.Serialize(setting, JsonOptitons));

        //如果壁纸正在播放，重新调用ShowWallpaper以生效
        foreach (var item in RunningWallpapers)
        {
            var currentWallpaper = item.Value.Wallpaper;
            if (currentWallpaper == null)
                continue;

            //检查壁纸是否正在播放，包括playlist里面
            bool isPlaying = item.Value.CheckIsPlaying(wallpaper);
            if (isPlaying)
            {
                Wallpaper? playingWallpaper;
                if (wallpaper.Meta.IsPlaylist())
                {
                    playingWallpaper = currentWallpaper;
                }
                else
                {
                    playingWallpaper = item.Value.GetRunningWallpaper();
                }

                if (playingWallpaper != null)
                    playingWallpaper.Setting = setting;
                item.Value.ReApplySetting();
            }
        }
        return true;
    }

    //恢复快照
    public static async Task RestoreFromSnapshot(WallpaperApiSnapshot? snapshot)
    {
        if (snapshot == null || snapshot.Data == null)
            return;

        try
        {
            Settings = snapshot.ApiSettings;
            foreach (var item in snapshot.Data)
            {
                if (item.Wallpaper == null || item.Wallpaper.RunningInfo.ScreenIndexes.Length == 0)
                    continue;
                var screenIndex = item.Wallpaper.RunningInfo.ScreenIndexes[0];
                WallpaperManager? customManager = RunningWallpapers.ContainsKey(screenIndex)
                    ? null
                    : new WallpaperManager(item.SnapshotData);
                var manager = GetRunningManager(screenIndex, customManager);

                var volume = screenIndex == Settings.AudioSourceIndex ? Settings.Volume : 0;
                manager.SetVolume(volume);

                item.Wallpaper.Meta.EnsureId();
                await ShowWallpaper(item.Wallpaper, manager);
            }
            ApplySetting();
        }
        catch (Exception ex)
        {
            Logger.Error(ex);
        }
    }

    //获取指定屏幕当前壁纸播放时长
    public static double GetTimePos(uint screenIndex)
    {
        var manager = GetRunningManager(screenIndex);
        return manager.GetTimePos();
    }

    //获取播放总时长
    public static double GetDuration(uint screenIndex)
    {
        var manager = GetRunningManager(screenIndex);
        return manager.GetDuration();
    }

    //设置播放进度
    public static void SetProgress(int progress, uint screenIndex)
    {
        var manager = GetRunningManager(screenIndex);
        manager.SetProgress(progress);
    }

    ////添加到播放列表
    //public static void AddToPlaylist(Playlist playlist, Wallpaper wallpaper)
    //{
    //    playlist.Wallpapers.Add(wallpaper);
    //    //如果是当前播放的playlist，更新数据
    //    foreach (var item in RunningWallpapers)
    //    {
    //        if (item.Value.Playlist != null && item.Value.Playlist.Id == playlist.Id)
    //        {
    //            item.Value.Playlist = playlist;
    //            item.Value.ReApplySetting();
    //        }
    //    }
    //}

    //mpv生成截图
    public static bool TakeScreenshot(string videoPath, string output)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(videoPath) || !File.Exists(videoPath))
                return false;

            //  .\mpv.exe xx3.mp4 -o out.png --frames=1 --no-audio --no-config -vf=scale:500:-1
            string mpvPath = MpvApi.DefaultPlayerPath;
            if (string.IsNullOrWhiteSpace(mpvPath) || !File.Exists(mpvPath))
                return false;

            using Process process = new();
            process.StartInfo.FileName = mpvPath;
            //仅截取首帧并禁用音频/用户配置/终端/交互：缺失 --frames=1 会试图把整段视频写入同一 png 导致报错或卡死；
            //不重定向标准输出/错误在无控制台宿主下会让 mpv 挂起至超时；禁用 SMTC 避免闪现媒体卡片
            process.StartInfo.Arguments = $"\"{videoPath}\" -o \"{output}\" --frames=1 --no-audio --no-config --no-terminal -vf=scale:500:-1 --no-input-default-bindings --media-controls=no --input-media-keys=no";
            process.StartInfo.UseShellExecute = false;
            process.StartInfo.CreateNoWindow = true;
            process.StartInfo.RedirectStandardOutput = true;
            process.StartInfo.RedirectStandardError = true;
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            //挂进主进程 Job，防孤儿进程锁安装目录文件
            ChildProcessJob.Assign(process);
            //等待必须有上限：本方法在壁纸枚举路径上被调用，正常截取约 200ms，10s 兜底避免坏文件长时间卡住列表
            if (!process.WaitForExit(10000))
            {
                try { process.Kill(); } catch { }
                Logger.Warn($"生成封面超时（10s），已终止 mpv：{videoPath}");
                TryDeleteEmptyOrFailedCover(output);
                return false;
            }
            if (process.ExitCode != 0 || !File.Exists(output) || new FileInfo(output).Length == 0)
            {
                Logger.Warn($"mpv 生成封面失败（exit={process.ExitCode}）：{videoPath}");
                TryDeleteEmptyOrFailedCover(output);
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "Failed to take screenshot.");
            TryDeleteEmptyOrFailedCover(output);
            return false;
        }
    }

    private static void TryDeleteEmptyOrFailedCover(string output)
    {
        try
        {
            if (!string.IsNullOrEmpty(output) && File.Exists(output))
                File.Delete(output);
        }
        catch { }
    }

    #endregion

    #region private methods

    private static WallpaperManager GetRunningManager(uint screenIndex, WallpaperManager? customManager = null)
    {
        RunningWallpapers.TryGetValue(screenIndex, out WallpaperManager manager);
        if (manager == null)
        {
            manager = customManager ?? new WallpaperManager();
            RunningWallpapers.TryAdd(screenIndex, manager);
        }

        return manager;
    }

    static void SetPerMonitorV2DpiAwareness()
    {
        try
        {
            // 首先，尝试将DPI感知设置为PerMonitorV2
            if (PInvoke.SetProcessDpiAwarenessContext(new Windows.Win32.UI.HiDpi.DPI_AWARENESS_CONTEXT(-4)))
            {
                Logger.Info("成功设置为PerMonitorV2 DPI感知。");
            }
            else
            {
                // 如果函数失败，可以尝试使用较旧的方法设置
                if (PInvoke.SetProcessDpiAwareness(Windows.Win32.UI.HiDpi.PROCESS_DPI_AWARENESS.PROCESS_PER_MONITOR_DPI_AWARE).Succeeded)
                {
                    Logger.Info("成功设置为PerMonitor DPI感知。");
                }
                else
                {
                    Logger.Info("无法设置DPI感知。");
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Error($"设置DPI感知时出错：{ex.Message}");
        }
    }

    #endregion

    #region internal methods

    //确保目录存在
    internal static void EnsureDir(string path, bool isPath = false)
    {
        string dir = path;
        if (isPath)
            dir = Path.GetDirectoryName(path);
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
    }

    #endregion
}
