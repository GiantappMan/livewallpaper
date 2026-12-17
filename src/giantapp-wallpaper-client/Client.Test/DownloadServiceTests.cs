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

    [TestMethod]
    public void IsTransientStatusCode_Covers429And5xx()
    {
        Assert.IsTrue(DownloadService.IsTransientStatusCode((HttpStatusCode)429));
        Assert.IsTrue(DownloadService.IsTransientStatusCode(HttpStatusCode.RequestTimeout));
        Assert.IsTrue(DownloadService.IsTransientStatusCode(HttpStatusCode.ServiceUnavailable));
        Assert.IsFalse(DownloadService.IsTransientStatusCode(HttpStatusCode.NotFound));
        Assert.IsFalse(DownloadService.IsTransientStatusCode(HttpStatusCode.Forbidden));
    }

    [TestMethod]
    public async Task DownloadAsync_RetriesOn429AndSucceeds()
    {
        using var listener = new HttpListener();
        int port;
        var tcp = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        try
        {
            tcp.Start();
            port = ((IPEndPoint)tcp.LocalEndpoint).Port;
        }
        finally
        {
            tcp.Stop();
        }
        string prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();

        int requestCount = 0;
        byte[] payload = System.Text.Encoding.UTF8.GetBytes("mock-wallpaper-content");
        var serverTask = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch { break; }

                int n = Interlocked.Increment(ref requestCount);
                if (n <= 2)
                {
                    ctx.Response.StatusCode = 429;
                    ctx.Response.Headers["Retry-After"] = "1";
                    ctx.Response.Close();
                }
                else
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentLength64 = payload.Length;
                    await ctx.Response.OutputStream.WriteAsync(payload, 0, payload.Length);
                    ctx.Response.Close();
                    break;
                }
            }
        });

        string destPath = Path.Combine(Path.GetTempPath(), $"lw3_dl_429_{Guid.NewGuid():N}.mp4");
        try
        {
            bool ok = await DownloadService.DownloadAsync($"{prefix}wallpaper.mp4", destPath, "test-429-id", "test-429");
            Assert.IsTrue(ok);
            Assert.AreEqual(3, requestCount);
            Assert.IsTrue(File.Exists(destPath));
            CollectionAssert.AreEqual(payload, File.ReadAllBytes(destPath));
        }
        finally
        {
            listener.Stop();
            await serverTask;
            if (File.Exists(destPath)) File.Delete(destPath);
        }
    }
}
