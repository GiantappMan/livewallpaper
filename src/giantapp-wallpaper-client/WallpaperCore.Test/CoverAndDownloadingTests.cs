using System;
using System.IO;
using WallpaperCore.Libs;

namespace WallpaperCore.Test;

[TestClass]
public class CoverAndDownloadingTests
{
    [TestMethod]
    public void DownloadingFiles_ReferenceCountsNestedScopes()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lw3_ref_{Guid.NewGuid():N}.mp4");
        Assert.IsFalse(DownloadingFiles.Contains(path));

        DownloadingFiles.Begin(path);
        DownloadingFiles.Begin(path.ToUpperInvariant());
        Assert.IsTrue(DownloadingFiles.Contains(path));

        // 释放内层后，外层占位仍有效
        DownloadingFiles.End(path);
        Assert.IsTrue(DownloadingFiles.Contains(path));

        // 释放外层后彻底注销
        DownloadingFiles.End(path);
        Assert.IsFalse(DownloadingFiles.Contains(path));

        // 多余 End 幂等不抛异常
        DownloadingFiles.End(path);
        Assert.IsFalse(DownloadingFiles.Contains(path));
    }

    [TestMethod]
    public void ImageWallpaper_WithoutMeta_UsesSelfAsCoverWithoutMpv()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"lw3_img_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string imgPath = Path.Combine(dir, "sample.jpg");
        File.WriteAllBytes(imgPath, new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 });
        try
        {
            var wp = Wallpaper.From(imgPath);
            Assert.IsNotNull(wp);
            Assert.AreEqual(WallpaperType.Img, wp.Meta.Type);
            Assert.AreEqual(imgPath, wp.CoverPath);
            // 不应为静态图片创建 .metadata/*.cover.png
            Assert.IsFalse(Directory.Exists(Path.Combine(dir, Wallpaper.MetaFolder)));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [TestMethod]
    public void BrokenVideo_FallbackCoverPathExistsOnDisk()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"lw3_vid_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string vidPath = Path.Combine(dir, "broken.mp4");
        File.WriteAllBytes(vidPath, new byte[] { 0x00, 0x01, 0x02, 0x03 });
        try
        {
            var wp = Wallpaper.From(vidPath);
            Assert.IsNotNull(wp);
            Assert.AreEqual(WallpaperType.Video, wp.Meta.Type);
            Assert.IsFalse(string.IsNullOrEmpty(wp.CoverPath));
            Assert.IsTrue(File.Exists(wp.CoverPath), $"Fallback cover should exist at {wp.CoverPath}");
            Assert.IsTrue(new FileInfo(wp.CoverPath!).Length > 0);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [TestMethod]
    public void TakeScreenshot_NonExistentFile_ReturnsFalseWithoutEmptyOutput()
    {
        string outPath = Path.Combine(Path.GetTempPath(), $"lw3_out_{Guid.NewGuid():N}.png");
        bool ok = WallpaperApi.TakeScreenshot(Path.Combine(Path.GetTempPath(), "does_not_exist_12345.mp4"), outPath);
        Assert.IsFalse(ok);
        Assert.IsFalse(File.Exists(outPath));
    }
}
