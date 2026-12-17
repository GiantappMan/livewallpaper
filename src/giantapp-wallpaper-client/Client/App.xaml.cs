using System.Windows;
using Client.Libs;
using NLog;
using Client.Apps;
using System.Security.Policy;

namespace GiantappWallpaper;

public partial class App : Application
{
    private static readonly Logger _logger = LogManager.GetCurrentClassLogger();

    public App()
    {
        //启动最早处启用 TLS 1.2/系统默认 TLS，避免 net462 请求现代 CDN/R2 握手失败
        DownloadService.EnsureModernTls();
        //日志初始化
        NLogHelper.Init(AppService.ProductName);
    }

    #region override

    protected override async void OnStartup(StartupEventArgs e)
    {
        _logger.Info($"{AppService.ProductName} Start {string.Join(" ", e.Args)}");

        string? protocolPath = null;
        if (e.Args.Length > 0)
        {
#if DEBUG
            const bool allowLocalhost = true;
#else
            const bool allowLocalhost = false;
#endif
            protocolPath = ProtocolUriParser.TryParseShellPath(e.Args[0], allowLocalhost);
            if (protocolPath == null)
                _logger.Warn($"Ignored invalid protocol arg: {e.Args[0]}");
        }

        // 已有实例运行时优先通过命名管道转发目标路由并退出，避免杀旧启新；
        // 本地 Debug 无参启动仍允许直接起新实例调试。
#if DEBUG_LOCAL && DEBUG
        bool shouldTryForward = protocolPath != null;
#else
        bool shouldTryForward = true;
#endif
        if (shouldTryForward && SingleInstanceIpc.TryForward(protocolPath))
        {
            _logger.Info($"Forwarded activation to running instance: {protocolPath ?? "(show)"}");
            Shutdown();
            return;
        }

        //诊断模式（bun dev:debug）下启动 UI 冻结看门狗
        UiFreezeMonitor.Start();
        await AppService.Init(protocolPath);

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SingleInstanceIpc.StopServer();
        _logger.Info($"{AppService.ProductName} Exit");
        base.OnExit(e);
    }

    #endregion
}
