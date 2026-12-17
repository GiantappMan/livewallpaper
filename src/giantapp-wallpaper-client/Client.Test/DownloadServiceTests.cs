using Client.Apps;
using System.Net;

namespace Client.Test;

[TestClass]
public class DownloadServiceTests
{
    [TestMethod]
    public void EnsureModernTls_EnablesSystemDefaultOrTls12()
    {
        DownloadService.EnsureModernTls();
        var proto = ServicePointManager.SecurityProtocol;
        bool isSystemDefault = proto == 0;
        bool hasTls12 = (proto & SecurityProtocolType.Tls12) == SecurityProtocolType.Tls12;
        Assert.IsTrue(isSystemDefault || hasTls12, $"Unexpected SecurityProtocol: {proto}");
    }

    [TestMethod]
    public void GetUrlExtension_HandlesPlainAndQueryStringUrls()
    {
        Assert.AreEqual(".mp4", DownloadService.GetUrlExtension("https://res2.giantapp.cn/upload/a/b/video.mp4"));
        Assert.AreEqual(".jpg", DownloadService.GetUrlExtension("https://res2.giantapp.cn/upload/a/b/cover.jpg?r=7819&sign=abc"));
        Assert.AreEqual(".png", DownloadService.GetUrlExtension("https://res.giantapp.cc/avatar.png#v1"));
        Assert.AreEqual(string.Empty, DownloadService.GetUrlExtension(""));
    }

    [TestMethod]
    public async Task DownloadAsync_Failure_EmitsStatusChangedAndMarksNotDownloading()
    {
        int statusChangedCount = 0;
        EventHandler handler = (_, _) => Interlocked.Increment(ref statusChangedCount);
        DownloadService.StatusChangedEvent += handler;
        string destPath = Path.Combine(Path.GetTempPath(), $"lw3_dl_test_{Guid.NewGuid():N}.mp4");
        try
        {
            // 127.0.0.1:1 必然立即连接拒绝，用来验证失败路径不会遗漏状态通知且不留空文件
            bool ok = await DownloadService.DownloadAsync("http://127.0.0.1:1/nonexistent.mp4", destPath, "test-fail-id", "test-fail");
            Assert.IsFalse(ok);
            Assert.IsFalse(File.Exists(destPath));
            var item = DownloadService.Status.Items.FirstOrDefault(x => x.Id == "test-fail-id");
            Assert.IsNotNull(item);
            Assert.IsFalse(item.IsDownloading);
            Assert.IsFalse(item.IsDownloadCompleted);
            Assert.IsTrue(statusChangedCount >= 2, $"Expected >=2 StatusChangedEvent invocations (start+end), got {statusChangedCount}");
        }
        finally
        {
            DownloadService.StatusChangedEvent -= handler;
            if (File.Exists(destPath)) File.Delete(destPath);
        }
    }
}
