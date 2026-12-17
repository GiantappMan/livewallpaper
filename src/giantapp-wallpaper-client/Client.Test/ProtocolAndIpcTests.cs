using Client.Libs;

namespace Client.Test;

[TestClass]
public class ProtocolAndIpcTests
{
    [TestMethod]
    public void TryParseShellPath_RestoresBrowserStrippedColon()
    {
        // Chromium/Edge 规范化 livewallpaper3://https://... 时会删掉内嵌冒号
        var path = ProtocolUriParser.TryParseShellPath("livewallpaper3://https//wallpaper.giantapp.cn/en/explorer?sort=hot&page=2");
        Assert.AreEqual(
            "hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fexplorer%3Fsort%3Dhot%26page%3D2",
            path);
    }

    [TestMethod]
    public void TryParseShellPath_SupportsStandardAndEncodedFormats()
    {
        var standard = ProtocolUriParser.TryParseShellPath("livewallpaper3://https://wallpaper.giantapp.cn/zh-CN/explorer");
        Assert.AreEqual("hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fzh-CN%2Fexplorer", standard);

        var encoded = ProtocolUriParser.TryParseShellPath("livewallpaper3://https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot%3Fp%3D1");
        Assert.AreEqual("hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot%3Fp%3D1", encoded);

        var structured = ProtocolUriParser.TryParseShellPath("livewallpaper3://open?url=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot");
        Assert.AreEqual("hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot", structured);
    }

    [TestMethod]
    public void TryParseShellPath_LocalhostGateAndUnsafeSchemeRejection()
    {
        // Release 默认拒绝 localhost
        Assert.IsNull(ProtocolUriParser.TryParseShellPath("livewallpaper3://http//localhost:3000/zh-CN/explorer", allowLocalhost: false));

        // Debug 放行 localhost 并补回冒号
        var local = ProtocolUriParser.TryParseShellPath("livewallpaper3://http//localhost:3000/zh-CN/explorer", allowLocalhost: true);
        Assert.AreEqual("hub?target=http%3A%2F%2Flocalhost%3A3000%2Fzh-CN%2Fexplorer", local);

        // 拒绝非 http/https 协议
        Assert.IsNull(ProtocolUriParser.TryParseShellPath("livewallpaper3://javascript:alert(1)", allowLocalhost: true));
        Assert.IsNull(ProtocolUriParser.TryParseShellPath("livewallpaper3://file:///C:/Windows/win.ini", allowLocalhost: true));
    }

    [TestMethod]
    public void SingleInstanceIpc_ForwardsProtocolPathAndShowCommand()
    {
        string pipeName = $"LiveWallpaper3_Test_{Guid.NewGuid():N}";
        var received = new List<string?>();
        using var signal = new ManualResetEventSlim(false);

        SingleInstanceIpc.StartServer(path =>
        {
            received.Add(path);
            signal.Set();
        }, pipeName);

        try
        {
            // 等待后台管道监听线程就绪
            Thread.Sleep(100);

            bool ok1 = SingleInstanceIpc.TryForward("hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot", pipeName, 1000);
            Assert.IsTrue(ok1);
            Assert.IsTrue(signal.Wait(1000));
            Assert.AreEqual("hub?target=https%3A%2F%2Fwallpaper.giantapp.cn%2Fen%2Fhot", received[0]);

            signal.Reset();
            bool ok2 = SingleInstanceIpc.TryForward(null, pipeName, 1000);
            Assert.IsTrue(ok2);
            Assert.IsTrue(signal.Wait(1000));
            Assert.IsNull(received[1]);
        }
        finally
        {
            SingleInstanceIpc.StopServer();
        }
    }
}
