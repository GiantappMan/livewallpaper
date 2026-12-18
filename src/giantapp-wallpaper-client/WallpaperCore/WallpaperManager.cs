
using NLog;
using WallpaperCore.WallpaperRenders;

namespace WallpaperCore;

public class WallpaperManagerSnapshot
{
    //public MpvPlayerSnapshot? MpvPlayerSnapshot { get; set; }
    public List<object> Snapshots { get; set; } = new();
}

//管理一个屏幕的壁纸播放
public class WallpaperManager
{
    readonly BaseRender[] _renders;
    BaseRender? _currentRender;
    //串行化播放/停止：连点或与定时器交错时，前一次切换没收尾后一次就开始会互相踩
    readonly SemaphoreSlim _switchLock = new(1, 1);

    readonly Logger _logger = LogManager.GetCurrentClassLogger();
    WallpaperCoveredBehavior _currentCoveredBehavior = WallpaperCoveredBehavior.Pause;
    //全屏遮挡期间发生过分辨率变化，待回到桌面后再校准窗口位置
    bool _pendingDisplayRefresh;
    //因遮挡策略为 Stop 而主动停掉了当前 render，用于与刷新逻辑协同避免重复 Play
    bool _stoppedForCovered;

    public WallpaperManager(WallpaperManagerSnapshot? snapshot = null)
        : this(new BaseRender[] { new VideoRender(), new ImgRender(), new PlaylistRender(WallpaperApi.Timer), new WebRender() }, snapshot)
    {
    }

    internal WallpaperManager(BaseRender[] renders, WallpaperManagerSnapshot? snapshot = null)
    {
        _renders = renders;
        foreach (var item in _renders)
        {
            item.Init(snapshot);
        }
    }

    public Wallpaper? Wallpaper { get; set; }
    public bool IsScreenMaximized { get; private set; }

    internal async Task Dispose()
    {
        try
        {
            foreach (var item in _renders)
            {
                await item.Dispose();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Dispose WallpaperManager");
            Console.WriteLine(ex.Message);
        }
    }

    //internal int GetPlayIndex()
    //{
    //    return _mpvPlayer.GetPlayIndex();
    //}

    internal async Task Play()
    {
        await _switchLock.WaitAsync();
        try
        {
            await PlayCore();
        }
        finally
        {
            _switchLock.Release();
        }
    }

    private async Task PlayCore()
    {
        var wallpaper = Wallpaper;
        if (wallpaper == null)
            return;

        //查找wallpaper 所需的render
        var render = _renders.FirstOrDefault(m => m.SupportTypes.Contains(wallpaper.Meta.Type));
        if (render == null)
            return;

        if (_currentRender != null && render != _currentRender)
        {
            //类型换了：先把旧壁纸彻底撤下，再上新壁纸。
            //旧的视频进程没退出就设图片会黑屏，图片切走时还原系统壁纸会把新视频盖掉
            await _currentRender.SwitchOutAsync();
        }
        _currentRender = render;
        _stoppedForCovered = false;
        _pendingDisplayRefresh = false;

        await render.Play(wallpaper);
        wallpaper.RunningInfo.IsPaused = false;

        if (IsScreenMaximized)
            SetScreenMaximized(true);
    }

    internal WallpaperManagerSnapshot GetSnapshot()
    {
        var tmp = new WallpaperManagerSnapshot();
        foreach (var item in _renders)
        {
            var data = item.GetSnapshot();
            if (data == null)
                continue;
            tmp.Snapshots.Add(data);
        }
        return tmp;
    }

    internal void Pause()
    {
        _currentRender?.Pause();

        if (Wallpaper != null)
            Wallpaper.RunningInfo.IsPaused = true;
    }

    internal void Resume()
    {
        _currentRender?.Resume();

        if (Wallpaper != null)
            Wallpaper.RunningInfo.IsPaused = false;
    }

    //internal void SetVolume(int volume)
    //{
    //    _mpvPlayer.SetVolume(volume);

    //    //if (Playlist != null)
    //    //    Playlist.Setting.Volume = volume;
    //}

    internal void Stop()
    {
        Wallpaper = null;
        _ = StopAsync();
    }

    internal Task StopAndWaitAsync()
    {
        Wallpaper = null;
        return StopAsync();
    }

    private async Task StopAsync()
    {
        await _switchLock.WaitAsync();
        try
        {
            _stoppedForCovered = false;
            _pendingDisplayRefresh = false;

            if (_currentRender != null)
                await _currentRender.StopAsync();

            //切走时延后的系统壁纸还原，在当前壁纸撤干净之后补上
            foreach (var item in _renders)
            {
                if (item != _currentRender && item.HasPendingRestore)
                    await item.StopAsync();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Stop WallpaperManager");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    internal async Task OnDisplayChangedAsync(Rectangle bounds)
    {
        await _switchLock.WaitAsync();
        try
        {
            if (Wallpaper == null)
                return;

            //屏幕正被全屏游戏/应用遮挡（且策略不是无操作）时，暂缓调整窗口，
            //避免 4:3 独占全屏时把 mpv 缩成小窗，或把已停止的 mpv 重新拉起
            if (IsScreenMaximized && _currentCoveredBehavior != WallpaperCoveredBehavior.None)
            {
                _pendingDisplayRefresh = true;
                return;
            }

            _pendingDisplayRefresh = false;

            if (_currentRender == null)
                return;

            bool handled = await _currentRender.OnDisplayChangedAsync(bounds);
            if (!handled)
            {
                bool wasPaused = Wallpaper.RunningInfo.IsPaused;
                _stoppedForCovered = false;
                await PlayCore();
                if (wasPaused)
                    Pause();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "OnDisplayChangedAsync");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    internal void SetScreenMaximized(bool screenMaximized)
    {
        IsScreenMaximized = screenMaximized;
        if (IsScreenMaximized)
        {
            _currentCoveredBehavior = WallpaperApi.Settings.CoveredBehavior;
            switch (_currentCoveredBehavior)
            {
                case WallpaperCoveredBehavior.None:
                    break;
                case WallpaperCoveredBehavior.Pause:
                    _currentRender?.Pause();
                    break;
                case WallpaperCoveredBehavior.Stop:
                    _ = StopForCoveredAsync();
                    break;
            }
        }
        else
        {
            //用户已手动暂停壁纸
            if (Wallpaper == null || Wallpaper.RunningInfo.IsPaused)
            {
                if (Wallpaper != null && _pendingDisplayRefresh)
                    _ = FlushPendingDisplayRefreshAsync();
                return;
            }
            //恢复壁纸
            switch (_currentCoveredBehavior)
            {
                case WallpaperCoveredBehavior.None:
                    if (_pendingDisplayRefresh)
                        _ = FlushPendingDisplayRefreshAsync();
                    break;
                case WallpaperCoveredBehavior.Pause:
                    _currentRender?.Resume();
                    if (_pendingDisplayRefresh)
                        _ = FlushPendingDisplayRefreshAsync();
                    break;
                case WallpaperCoveredBehavior.Stop:
                    _pendingDisplayRefresh = false;
                    _ = ResumeFromCoveredAsync();
                    break;
            }
        }
    }

    private async Task StopForCoveredAsync()
    {
        await _switchLock.WaitAsync();
        try
        {
            if (!IsScreenMaximized || _currentCoveredBehavior != WallpaperCoveredBehavior.Stop || Wallpaper == null || _currentRender == null)
                return;

            await _currentRender.StopAsync();
            _stoppedForCovered = true;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "StopForCoveredAsync");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    private async Task ResumeFromCoveredAsync()
    {
        await _switchLock.WaitAsync();
        try
        {
            if (IsScreenMaximized || Wallpaper == null || Wallpaper.RunningInfo.IsPaused || !_stoppedForCovered)
                return;

            _stoppedForCovered = false;
            await PlayCore();
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "ResumeFromCoveredAsync");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    private async Task FlushPendingDisplayRefreshAsync()
    {
        await _switchLock.WaitAsync();
        try
        {
            if (!_pendingDisplayRefresh || IsScreenMaximized || Wallpaper == null || _currentRender == null)
                return;

            _pendingDisplayRefresh = false;
            if (Wallpaper.RunningInfo.ScreenIndexes.Length == 0)
                return;

            var screen = WallpaperApi.GetScreen(Wallpaper.RunningInfo.ScreenIndexes[0]);
            if (screen == null)
                return;

            bool handled = await _currentRender.OnDisplayChangedAsync(screen.Bounds);
            if (!handled)
            {
                bool wasPaused = Wallpaper.RunningInfo.IsPaused;
                _stoppedForCovered = false;
                await PlayCore();
                if (wasPaused)
                    Pause();
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "FlushPendingDisplayRefreshAsync");
        }
        finally
        {
            _switchLock.Release();
        }
    }

    internal void ReApplySetting()
    {
        _currentRender?.ReApplySetting(Wallpaper);
    }

    internal double GetTimePos()
    {
        if (_currentRender == null)
            return 0;
        return _currentRender.GetTimePos();
    }

    internal double GetDuration()
    {
        if (_currentRender == null)
            return 0;
        return _currentRender.GetDuration();
    }

    internal void SetProgress(double progress)
    {
        _currentRender?.SetProgress(progress);
    }

    internal bool CheckIsPlaying(Wallpaper wallpaper)
    {
        if (Wallpaper == null)
            return false;

        if (Wallpaper.Meta.IsPlaylist())
        {
            //传进来的是playlist
            if (wallpaper.FilePath == Wallpaper.FilePath)
                return true;

            bool isInPlaylist = Wallpaper.Meta.Wallpapers.Exists(m => m.FileUrl == wallpaper.FileUrl);
            return isInPlaylist;
        }
        else
            return Wallpaper.FilePath == wallpaper.FilePath;
    }

    internal Wallpaper? GetRunningWallpaper()
    {
        if (Wallpaper == null)
            return null;

        if (Wallpaper.Meta.IsPlaylist() && Wallpaper.Meta.PlayIndex < Wallpaper.Meta.Wallpapers.Count())
            return Wallpaper.Meta.Wallpapers[(int)Wallpaper.Meta.PlayIndex];

        return Wallpaper;
    }

    internal void SetVolume(uint volume)
    {
        _currentRender?.SetVolume(volume);
    }
}
