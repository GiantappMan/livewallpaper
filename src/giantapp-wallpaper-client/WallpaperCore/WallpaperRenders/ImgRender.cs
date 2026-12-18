using System.Diagnostics;
using System.Text.Json;
using WallpaperCore.Libs;

namespace WallpaperCore.WallpaperRenders;

public class ImgSnapshot : BaseSnapshot
{
    public override string Key { get; set; } = nameof(ImgSnapshot);
    public string? OldWallpaper { get; set; }
    public DesktopWallpaperPosition? OldPosition { get; set; }
}

internal class ImgRender : BaseRender
{
    ImgSnapshot? _snapshot;
    string? _currentMonitorId;
    Wallpaper? _currentWallpaper;
    public override WallpaperType[] SupportTypes { get; protected set; } = new WallpaperType[] { WallpaperType.Img };

    internal override void Init(WallpaperManagerSnapshot? snapshotObj)
    {
        _snapshot = GetSnapshot<ImgSnapshot>(snapshotObj);
        //if (snapshotObj?.Snapshots == null)
        //    return;

        //foreach (var item in snapshotObj.Snapshots)
        //{
        //    if (item is JsonElement jsonElement)
        //    {
        //        try
        //        {
        //            _snapshot = JsonSerializer.Deserialize<ImgSnapshot>(jsonElement, WallpaperApi.JsonOptitons);
        //        }
        //        catch (JsonException ex)
        //        {
        //            Debug.WriteLine(ex);
        //        }
        //        break;
        //    }
        //    else if (item is ImgSnapshot snapshot)
        //    {
        //        _snapshot = snapshot;
        //        break;
        //    }
        //}
    }

    internal override object? GetSnapshot()
    {
        return _snapshot;
    }

    internal override async Task Play(Wallpaper? wallpaper)
    {
        await Task.Run(() =>
        {
            if (wallpaper == null)
                return;

            _currentWallpaper = wallpaper;
            uint screenIndex = wallpaper.RunningInfo.ScreenIndexes[0];
            var currentScreen = WallpaperApi.GetScreen(screenIndex);
            if (currentScreen == null)
                return;

            _currentMonitorId = DesktopWallpaperApi.GetMonitoryId(currentScreen);
            var oldWallpaper = DesktopWallpaperApi.GetWallpaper(_currentMonitorId);
            var oldPosition = DesktopWallpaperApi.GetPosition(_currentMonitorId);
            DesktopWallpaperApi.SetWallpaper(wallpaper.FilePath, _currentMonitorId, wallpaper.Setting.Fit);
            _snapshot ??= new();

            //记录旧壁纸，用于退出时还原。已有记录就不覆盖：连续播多张图片、或切走后（见 SwitchOutAsync）
            //再切回来时，系统当前壁纸是我们自己设的图，覆盖掉就再也还原不回用户原来的壁纸了
            if (_snapshot.OldWallpaper == null)
            {
                _snapshot.OldWallpaper = oldWallpaper;
                _snapshot.OldPosition = oldPosition;
            }
        });
    }

    internal override void ReApplySetting(Wallpaper? wallpaper)
    {
        _ = Play(wallpaper);
    }

    internal override void Stop()
    {
        if (_currentMonitorId == null || _snapshot?.OldWallpaper == null)
            return;

        try
        {
            DesktopWallpaperApi.SetWallpaper(_snapshot.OldWallpaper, _currentMonitorId, _snapshot.OldPosition);
        }
        catch (Exception ex)
        {
            //旧壁纸文件可能已被删除
            Debug.WriteLine(ex);
        }
        _snapshot = null;
        _currentWallpaper = null;
    }

    internal override Task SwitchOutAsync()
    {
        //切到视频等壁纸时不还原系统壁纸：还原会触发 Explorer 换壁纸（过渡动画/重绘 WorkerW），
        //把紧接着挂到桌面底层的播放器窗口盖掉，表现为"视频闪一下就没了"。
        //新壁纸本来就盖满屏幕，旧壁纸留在快照里，等最终停止时（WallpaperManager 停止流程）再还原
        return Task.CompletedTask;
    }

    internal override bool HasPendingRestore => _currentMonitorId != null && _snapshot?.OldWallpaper != null;

    internal override async Task<bool> OnDisplayChangedAsync(Rectangle bounds)
    {
        if (_currentWallpaper == null || _currentWallpaper.RunningInfo.ScreenIndexes.Length == 0)
            return true;

        uint screenIndex = _currentWallpaper.RunningInfo.ScreenIndexes[0];
        var currentScreen = WallpaperApi.GetScreen(screenIndex);
        if (currentScreen == null)
            return true;

        //仅在显示器顺序变化（对应 monitorId 改变）时重新应用静态壁纸；同显示器分辨率变化由系统自带缩放处理
        var monitorId = DesktopWallpaperApi.GetMonitoryId(currentScreen);
        if (!string.IsNullOrEmpty(monitorId) && monitorId != _currentMonitorId)
        {
            await Play(_currentWallpaper);
        }

        return true;
    }

    internal override async Task Dispose()
    {
        if (_currentWallpaper == null)
            return;

        if (!_currentWallpaper.Setting.KeepWallpaper)
        {
            Stop();
            //等待壁纸还原
            await Task.Delay(300);
        }
    }
}
