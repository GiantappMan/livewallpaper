


using System.Diagnostics;
using System.Text.Json;

namespace WallpaperCore.WallpaperRenders;
public abstract class BaseSnapshot
{
    public virtual string Key { get; set; } = "";
}
public abstract class BaseRender
{
    //支持的类型
    public virtual WallpaperType[] SupportTypes { get; protected set; } = new WallpaperType[0];
    //是否支持进度设置
    public virtual bool IsSupportProgress { get; protected set; } = false;

    internal T? GetSnapshot<T>(WallpaperManagerSnapshot? snapshotObj)
    {
        if (snapshotObj?.Snapshots == null)
            return default;

        foreach (var item in snapshotObj.Snapshots)
        {
            if (item is JsonElement jsonElement)
            {
                jsonElement.TryGetProperty("key", out JsonElement keyProperty);
                var typeName = typeof(T).Name;
                if (keyProperty.ValueKind == JsonValueKind.Undefined || keyProperty.GetString() != typeName)
                {
                    continue;
                }
                try
                {
                    var _snapshot = JsonSerializer.Deserialize<T>(jsonElement, WallpaperApi.JsonOptitons);
                    return _snapshot;
                }
                catch (JsonException ex)
                {
                    Debug.WriteLine(ex);
                }
                break;
            }
            else if (item is T snapshot)
            {
                return snapshot;
            }
        }

        return default;
    }

    internal virtual Task Dispose()
    {
        return Task.CompletedTask;
    }

    internal virtual double GetDuration()
    {
        return 0;
    }

    internal virtual object? GetSnapshot()
    {
        return null;
    }

    internal virtual double GetTimePos()
    {
        return 0;
    }

    internal virtual void Init(WallpaperManagerSnapshot? snapshotObj)
    {
    }

    internal virtual void Pause()
    {
    }

    internal virtual Task Play(Wallpaper? wallpaper)
    {
        return Task.CompletedTask;
    }

    internal virtual void ReApplySetting(Wallpaper? wallpaper)
    {
    }

    internal virtual void Resume()
    {
    }

    internal virtual void SetProgress(double progress)
    {
    }

    internal virtual void SetVolume(uint volume)
    {
    }

    internal virtual void Stop()
    {
    }

    //彻底停止，并等到画面真正撤下（播放器进程退出、系统壁纸还原完）才返回
    internal virtual Task StopAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    //切换到其他类型的壁纸前调用：撤下自己的画面，返回后才允许新壁纸上桌面。默认等同 StopAsync
    internal virtual Task SwitchOutAsync()
    {
        return StopAsync();
    }

    //是否还欠着一次系统壁纸还原（切走时延后了还原，最终停止时要补上）
    internal virtual bool HasPendingRestore => false;

    //显示器分辨率/布局变化时原地调整窗口；返回 false 表示无法原地调整，需要上层重新 Play
    internal virtual Task<bool> OnDisplayChangedAsync(Rectangle bounds)
    {
        return Task.FromResult(true);
    }
}
