using NLog;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace WallpaperCore.Libs;

public static class DeskTopHelper
{
    private static readonly Logger _logger = LogManager.GetCurrentClassLogger();

    public static unsafe void Refresh()
    {
        //刷新桌面，清楚残影
        PInvoke.SystemParametersInfo(Windows.Win32.UI.WindowsAndMessaging.SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETDESKWALLPAPER, 0, null, Windows.Win32.UI.WindowsAndMessaging.SYSTEM_PARAMETERS_INFO_UPDATE_FLAGS.SPIF_UPDATEINIFILE);
    }

    /// <summary>
    /// 通过不公开命名创建workerW，此方法可以清除背景残影
    /// </summary>
    public static void CreateWorkerW()
    {
        var _progman = PInvoke.FindWindow("Progman", null);
        if (_progman == HWND.Null)
            return;
        unsafe
        {
            PInvoke.SendMessageTimeout(_progman,
                                   0x052C,
                                   new WPARAM(0xD),
                                   new IntPtr(0x1),
                                   Windows.Win32.UI.WindowsAndMessaging.SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_NORMAL,
                                   1000
                                   );
        }
    }

    private static HWND FindWorkerW()
    {
        HWND workerw = HWND.Null;
        PInvoke.EnumWindows(new Windows.Win32.UI.WindowsAndMessaging.WNDENUMPROC((tophandle, topparamhandle) =>
     {
         var shelldll_defview = PInvoke.FindWindowEx(tophandle,
                                     HWND.Null,
                                     "SHELLDLL_DefView",
                                     null);

         if (shelldll_defview != HWND.Null)
         {
             string tophandleClassName = string.Empty;
             PWSTR pwstr;
             unsafe
             {
                 char* value = stackalloc char[201];
                 pwstr = new PWSTR(value);
             }
             if (PInvoke.GetClassName(tophandle, pwstr, 201) != 0)
             {
                 tophandleClassName = pwstr.ToString();
             }

             if (tophandleClassName != "WorkerW")
                 return true;

             workerw = PInvoke.FindWindowEx(HWND.Null,
                                      tophandle,
                                      "WorkerW",
                                     null);

             return false;
         }

         return true;
     }), new LPARAM());

        if (workerw.IsNull)
        {
            //部分特殊机型
            var progman = PInvoke.FindWindow("Progman", null);
            if (progman != HWND.Null)
                workerw = PInvoke.FindWindowEx(progman, HWND.Null, "WorkerW", null);
        }

        return workerw;
    }

    public static IntPtr GetWorkerW()
    {
        CreateWorkerW();
        return FindWorkerW().Value;
    }

    public static bool IsValidWindow(IntPtr handler)
    {
        return handler != IntPtr.Zero && PInvoke.IsWindow(new HWND(handler));
    }

    //查找已挂载到 WorkerW 下且属于指定进程的窗口句柄（用于快照恢复后回找 mpv 窗口）
    public static IntPtr FindDesktopChildWindowByProcessId(int processId)
    {
        if (processId <= 0)
            return IntPtr.Zero;

        var worker = FindWorkerW();
        if (worker.IsNull)
            return IntPtr.Zero;

        HWND found = HWND.Null;
        PInvoke.EnumChildWindows(worker, new Windows.Win32.UI.WindowsAndMessaging.WNDENUMPROC((child, _) =>
        {
            uint childPid;
            unsafe
            {
                PInvoke.GetWindowThreadProcessId(child, &childPid);
            }
            if (childPid == (uint)processId)
            {
                found = child;
                return false;
            }
            return true;
        }), new LPARAM());

        return found.Value;
    }

    //屏幕分辨率/布局变化时原地校准窗口位置与父窗口：不触发 0x052C、不隐藏移出屏幕、不重启播放器
    public static bool EnsureWindowOnDesktop(IntPtr handler, Rectangle bounds)
    {
        if (!IsValidWindow(handler))
            return false;

        //优先复用已存在的 WorkerW，避免无故发送 0x052C 引起桌面重绘
        var worker = FindWorkerW();
        if (worker.IsNull)
            worker = new HWND(GetWorkerW());
        if (worker.IsNull)
            return false;

        var hwnd = new HWND(handler);
        //mpv 窗口经 BorderlessWindow 处理后不带 WS_CHILD，GetParent 会返回 0；
        //必须用 GetAncestor(GA_PARENT) 才能准确判断是否仍挂在目标 WorkerW 下
        var currentParent = PInvoke.GetAncestor(hwnd, Windows.Win32.UI.WindowsAndMessaging.GET_ANCESTOR_FLAGS.GA_PARENT);
        bool alreadyParented = currentParent == worker;

        if (alreadyParented)
        {
            if (PInvoke.GetWindowRect(hwnd, out var curRect) &&
                curRect.left == bounds.Left &&
                curRect.top == bounds.Top &&
                curRect.right == bounds.Right &&
                curRect.bottom == bounds.Bottom)
            {
                //父窗口和矩形都完全一致，直接跳过，零闪烁
                return true;
            }
        }
        else
        {
            BorderlessWindow(hwnd);
            var res = HWND.Null;
            int attempts = 0;
            const int maxAttempts = 20;
            while (res.IsNull && attempts < maxAttempts)
            {
                res = PInvoke.SetParent(hwnd, worker);
                if (res.IsNull)
                    System.Threading.Thread.Sleep(50);
                attempts++;
            }

            if (res.IsNull)
            {
                _logger.Warn($"EnsureWindowOnDesktop SetParent failed {handler} worker:{worker}");
                return false;
            }
        }

        Span<Point> points = new Point[2];
        points[0] = new Point(bounds.X, bounds.Y);
        points[1] = new Point(bounds.Right, bounds.Bottom);
        PInvoke.MapWindowPoints(HWND.Null, worker, points);

        var tmpBounds = new Rectangle(points[0].X, points[0].Y, points[1].X - points[0].X, points[1].Y - points[0].Y);
        const Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS flags =
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE |
            Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOZORDER;
        _ = PInvoke.SetWindowPos(hwnd, HWND.Null, tmpBounds.X, tmpBounds.Y, tmpBounds.Width, tmpBounds.Height, flags);

        _logger.Info($"EnsureWindowOnDesktop {handler} worker:{worker} reparented:{!alreadyParented} bounds:{bounds} tmpBounds:{tmpBounds}");
        return true;
    }

    public static bool SendHandleToDesktopBottom(IntPtr handler, Rectangle? bounds)
    {
        if (handler == IntPtr.Zero || bounds == null)
            return false;

        var workerw = GetWorkerW();
        if (workerw == IntPtr.Zero)
            return false;

        //HideInAltTab(hwnd);

        //_ = PInvoke.GetWindowRect(hwnd, out _);

        //_parentHandler = PInvoke.GetParent(_currentHandler);

        //System.Diagnostics.Debug.WriteLine($"FullScreen {_targetBounds}");
        var hwnd = new HWND(handler);
        var worker = new HWND(workerw);

        //有bug暂时屏蔽
        //RemoveFromTaskbar(hwnd);
        BorderlessWindow(hwnd);

        //先放到屏幕外，防止产生残影
        _ = PInvoke.SetWindowPos(hwnd, HWND.Null, -10000, 0, 0, 0, Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

        var res = HWND.Null;
        int attempts = 0;
        const int maxAttempts = 50; // 尝试次数
        while (res.IsNull && attempts < maxAttempts)
        {
            res = PInvoke.SetParent(hwnd, worker);
            if (res.IsNull)
            {
                // 获取错误
                // var test = PInvoke.GetLastError();
                System.Threading.Thread.Sleep(100); // 等待100ms后重试
            }
            attempts++;
            _logger.Info($"SendHandleToDesktopBottom {handler} worker:{worker} SetParentRes:{res} attempts:{attempts}");
        }

        ////检查parent是否生效
        //var parent = PInvoke.GetParent(hwnd);
        //if (parent != worker)
        //{
        //    _logger.Error($"SendHandleToDesktopBottom {handler} worker:{worker} parent:{parent}");
        //    return false;
        //}

        //转换相对worker坐标
        Span<Point> points = new Point[2];
        points[0] = new Point(bounds.Value.X, bounds.Value.Y);
        points[1] = new Point(bounds.Value.Right, bounds.Value.Bottom);
        PInvoke.MapWindowPoints(HWND.Null, worker, points);

        //重新设置大小
        var tmpBounds = new Rectangle(points[0].X, points[0].Y, points[1].X - points[0].X, points[1].Y - points[0].Y);
        _ = PInvoke.SetWindowPos(hwnd, HWND.Null, tmpBounds.X, tmpBounds.Y, tmpBounds.Width, tmpBounds.Height, Windows.Win32.UI.WindowsAndMessaging.SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

        _logger.Info($"SendHandleToDesktopBottom {handler} worker:{worker} SetParentRes:{res} bounds:{bounds} tmpBounds:{tmpBounds}");
        return true;
    }

    #region private methods
    private static void BorderlessWindow(HWND hwnd)
    {
        //移除一些窗体样式
        var style = PInvoke.GetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_CAPTION;
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_THICKFRAME;
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_MINIMIZEBOX;
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_MAXIMIZEBOX;
        style &= ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_STYLE.WS_SYSMENU;
        PInvoke.SetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_STYLE, style);
    }

    private static void RemoveFromTaskbar(HWND hwnd)
    {
        var tmp = (PInvoke.GetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_STYLE)
            | (int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)
            & ~(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_EX_STYLE.WS_EX_APPWINDOW;
        PInvoke.SetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, tmp);

        ////处理alt+tab可以看见本程序
        ////https://stackoverflow.com/questions/357076/best-way-to-hide-a-window-from-the-alt-tab-program-switcher
        //int exStyle = PInvoke.GetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        //exStyle |= (int)(int)Windows.Win32.UI.WindowsAndMessaging.WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        //_ = PInvoke.SetWindowLong(hwnd, Windows.Win32.UI.WindowsAndMessaging.WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, exStyle);
    }

    #endregion
}
