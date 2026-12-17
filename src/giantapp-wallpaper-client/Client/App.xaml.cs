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
        //诊断模式（bun dev:debug）下启动 UI 冻结看门狗
        UiFreezeMonitor.Start();
        await AppService.Init();
        //读取参数
        if (e.Args.Length > 0)
        {
            string parameter = e.Args[0]["livewallpaper3://".Length..];
            AppService.ShowShell($"hub?target={parameter}");
        }

        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger.Info($"{AppService.ProductName} Exit");
        base.OnExit(e);
    }

    #endregion
}
