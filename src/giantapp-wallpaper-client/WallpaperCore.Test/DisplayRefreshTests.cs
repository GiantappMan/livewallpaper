using System.Drawing;
using WallpaperCore.Libs;
using WallpaperCore.WallpaperRenders;

namespace WallpaperCore.Test;

[TestClass]
public class DisplayRefreshTests
{
    private sealed class FakeVideoRender : BaseRender
    {
        public override WallpaperType[] SupportTypes { get; protected set; } = new[] { WallpaperType.Video };
        public int PlayCount { get; private set; }
        public int StopCount { get; private set; }
        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int DisplayChangedCount { get; private set; }
        public Rectangle? LastBounds { get; private set; }
        public bool HandleDisplayChangeInPlace { get; set; } = true;
        public bool IsRunning { get; private set; }
        public int StopDelayMs { get; set; }

        internal override Task Play(Wallpaper? wallpaper)
        {
            PlayCount++;
            IsRunning = true;
            return Task.CompletedTask;
        }

        internal override void Pause()
        {
            PauseCount++;
        }

        internal override void Resume()
        {
            ResumeCount++;
        }

        internal override void Stop()
        {
            StopCount++;
            IsRunning = false;
        }

        internal override async Task StopAsync()
        {
            if (StopDelayMs > 0)
                await Task.Delay(StopDelayMs);
            StopCount++;
            IsRunning = false;
        }

        internal override Task<bool> OnDisplayChangedAsync(Rectangle bounds)
        {
            DisplayChangedCount++;
            LastBounds = bounds;
            return Task.FromResult(IsRunning && HandleDisplayChangeInPlace);
        }
    }

    private static Wallpaper CreateVideoWallpaper(uint screenIndex = 0)
    {
        return new Wallpaper("test.mp4")
        {
            Meta = new WallpaperMeta { Type = WallpaperType.Video },
            RunningInfo = new WallpaperRunningInfo { ScreenIndexes = new[] { screenIndex } }
        };
    }

    [TestMethod]
    public async Task DisplayChanged_WhenHandledInPlace_DoesNotStopOrRestart()
    {
        var render = new FakeVideoRender { HandleDisplayChangeInPlace = true };
        var manager = new WallpaperManager(new BaseRender[] { render });
        manager.Wallpaper = CreateVideoWallpaper();
        await manager.Play();

        var newBounds = new Rectangle(0, 0, 2560, 1440);
        await manager.OnDisplayChangedAsync(newBounds);

        Assert.AreEqual(1, render.PlayCount, "原地调整成功时不应重启播放器");
        Assert.AreEqual(0, render.StopCount, "原地调整成功时不应停止播放器");
        Assert.AreEqual(1, render.DisplayChangedCount);
        Assert.AreEqual(newBounds, render.LastBounds);
    }

    [TestMethod]
    public async Task DisplayChanged_WhenInPlaceFails_FallsBackToReplay()
    {
        var render = new FakeVideoRender { HandleDisplayChangeInPlace = false };
        var manager = new WallpaperManager(new BaseRender[] { render });
        manager.Wallpaper = CreateVideoWallpaper();
        await manager.Play();

        await manager.OnDisplayChangedAsync(new Rectangle(0, 0, 1920, 1080));

        Assert.AreEqual(2, render.PlayCount, "播放器已异常退出无法原地调整时应回退重启");
        Assert.AreEqual(0, render.StopCount);
        Assert.AreEqual(1, render.DisplayChangedCount);
    }

    [TestMethod]
    public async Task DisplayChanged_WhileCoveredWithPause_DefersUntilUncovered()
    {
        var prevBehavior = WallpaperApi.Settings.CoveredBehavior;
        WallpaperApi.Settings.CoveredBehavior = WallpaperCoveredBehavior.Pause;
        try
        {
            var render = new FakeVideoRender { HandleDisplayChangeInPlace = true };
            var manager = new WallpaperManager(new BaseRender[] { render });
            manager.Wallpaper = CreateVideoWallpaper();
            await manager.Play();

            // 模拟进入独占全屏游戏（如 CS2 4:3）
            manager.SetScreenMaximized(true);
            Assert.AreEqual(1, render.PauseCount);

            await manager.OnDisplayChangedAsync(new Rectangle(0, 0, 1280, 960));
            Assert.AreEqual(0, render.DisplayChangedCount, "全屏遮挡期间不应把壁纸缩成游戏分辨率");
            Assert.AreEqual(1, render.PlayCount);

            // 模拟切回桌面
            manager.SetScreenMaximized(false);
            await Task.Delay(100);
            Assert.AreEqual(1, render.ResumeCount);
            Assert.AreEqual(1, render.PlayCount, "切回桌面不应杀死重开 mpv");
            Assert.AreEqual(0, render.StopCount);
            if (WallpaperApi.GetScreen(0) != null)
            {
                Assert.AreEqual(1, render.DisplayChangedCount, "切回桌面后应校准一次当前屏幕尺寸");
            }
        }
        finally
        {
            WallpaperApi.Settings.CoveredBehavior = prevBehavior;
        }
    }

    [TestMethod]
    public async Task DisplayChanged_WhileCoveredWithStop_DoesNotRestartWhileCovered_AndResumesOnce()
    {
        var prevBehavior = WallpaperApi.Settings.CoveredBehavior;
        WallpaperApi.Settings.CoveredBehavior = WallpaperCoveredBehavior.Stop;
        try
        {
            var render = new FakeVideoRender { HandleDisplayChangeInPlace = true, StopDelayMs = 40 };
            var manager = new WallpaperManager(new BaseRender[] { render });
            manager.Wallpaper = CreateVideoWallpaper();
            await manager.Play();

            // 进入全屏停止壁纸
            manager.SetScreenMaximized(true);
            await Task.Delay(120);
            Assert.AreEqual(1, render.StopCount);

            // 全屏期间触发分辨率变更：不应拉起壁纸
            await manager.OnDisplayChangedAsync(new Rectangle(0, 0, 1280, 960));
            Assert.AreEqual(1, render.PlayCount, "遮挡已停止期间发生分辨率变更不应重新拉起壁纸");

            // 切回桌面同时发生分辨率变更：应只拉起一次，不重复 Play
            manager.SetScreenMaximized(false);
            await manager.OnDisplayChangedAsync(new Rectangle(0, 0, 1920, 1080));
            await Task.Delay(100);
            Assert.AreEqual(2, render.PlayCount, "恢复与显示变更并发时应只重启一次");
        }
        finally
        {
            WallpaperApi.Settings.CoveredBehavior = prevBehavior;
        }
    }

    [TestMethod]
    public void DeskTopHelper_InvalidHandle_ReturnsFalseSafely()
    {
        Assert.IsFalse(DeskTopHelper.IsValidWindow(IntPtr.Zero));
        Assert.IsFalse(DeskTopHelper.EnsureWindowOnDesktop(IntPtr.Zero, new Rectangle(0, 0, 1920, 1080)));
        Assert.AreEqual(IntPtr.Zero, DeskTopHelper.FindDesktopChildWindowByProcessId(0));
    }
}
