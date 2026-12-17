using Client.Libs;
using NLog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using WallpaperCore.Libs;

namespace Client.Apps;

public class DonwloadItem
{
    public string Id { get; set; } = string.Empty;
    public string Desc { get; set; } = string.Empty;
    public int Percent { get; set; }
    public double TotalBytes { get; set; }
    public double ReceivedBytes { get; set; }
    public bool IsDownloading { get; set; }
    public bool IsDownloadCompleted { get; set; }
    public bool IsCanceled { get; set; }
}

//下载完成的历史记录，持久化到配置文件夹
public class DownloadRecord
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public double TotalBytes { get; set; }
    public DateTime Time { get; set; }
}

public class DonwloadStatus
{
    //Items
    public List<DonwloadItem> Items { get; set; } = new List<DonwloadItem>();
}
public class DownloadService
{
    private static readonly Logger _logger = LogManager.GetCurrentClassLogger();
    private static readonly object semaphoreLock = new(); // 用于同步
    private static int maxParallel = 2; // 默认并发数
    private static SemaphoreSlim semaphore = new(maxParallel, maxParallel);
    private static readonly ConcurrentDictionary<string, CancellationTokenSource> _activeCts = new();
    private static readonly TimeSpan ResponseHeadersTimeout = TimeSpan.FromSeconds(30);
    private const int MaxRequestAttempts = 5;

    static DownloadService()
    {
        EnsureModernTls();
    }

    /// <summary>
    /// net462 默认仅启用 Ssl3|Tls，连接要求 TLS 1.2+ 的 CDN/R2（如 res2.giantapp.cn）会握手失败。
    /// 优先启用系统默认 TLS（Win10/11 自动协商 TLS 1.2/1.3）；若已初始化为非 SystemDefault(0)，
    /// 再兜底叠加 Tls12（不硬编码 Tls13，避免旧版 Windows SChannel 报不支持）。
    /// </summary>
    public static void EnsureModernTls()
    {
        AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto", false);
        AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions", false);
        if (ServicePointManager.SecurityProtocol != 0)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }
    }

    /// <summary>
    /// 从下载地址提取文件扩展名，忽略查询串与 fragment，避免带 ? 的签名 URL 触发 Path.GetExtension 非法字符异常。
    /// </summary>
    public static string GetUrlExtension(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return string.Empty;
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return Path.GetExtension(uri.AbsolutePath);
        int cut = url!.IndexOfAny(new[] { '?', '#' });
        string clean = cut >= 0 ? url.Substring(0, cut) : url;
        return Path.GetExtension(clean);
    }

    /// <summary>
    /// 判断是否为可退避重试的瞬时 HTTP 状态码（含 429 Too Many Requests；net462 无该枚举成员，按数值判断）。
    /// </summary>
    public static bool IsTransientStatusCode(HttpStatusCode statusCode)
    {
        int code = (int)statusCode;
        return code == 429 || code == 408 || (code >= 500 && code <= 504);
    }

    private static TimeSpan GetRetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter != null)
        {
            TimeSpan? serverDelay = retryAfter.Delta
                ?? (retryAfter.Date.HasValue ? retryAfter.Date.Value - DateTimeOffset.UtcNow : null);
            if (serverDelay.HasValue)
            {
                double ms = Math.Max(500, Math.Min(serverDelay.Value.TotalMilliseconds, 10_000));
                return TimeSpan.FromMilliseconds(ms);
            }
        }
        return TimeSpan.FromMilliseconds(Math.Min(1500 * attempt, 5000));
    }

    private static async Task<HttpResponseMessage> GetResponseWithRetryAsync(
        HttpClient httpClient, string url, string id, CancellationToken cancelToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            using var headerTimeoutCts = new CancellationTokenSource(ResponseHeadersTimeout);
            using var headerLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancelToken, headerTimeoutCts.Token);
            var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, headerLinkedCts.Token);

            if (response.IsSuccessStatusCode || !IsTransientStatusCode(response.StatusCode) || attempt >= MaxRequestAttempts)
            {
                return response;
            }

            var delay = GetRetryDelay(response, attempt);
            int statusCode = (int)response.StatusCode;
            response.Dispose();
            _logger.Warn($"Download HTTP {statusCode} (attempt {attempt}/{MaxRequestAttempts}), retrying in {delay.TotalMilliseconds:F0}ms: id={id}, url={url}");
            await Task.Delay(delay, cancelToken);
        }
    }
    public static int MaxParallel
    {
        get => maxParallel;
        set
        {
            lock (semaphoreLock)
            {
                if (value != maxParallel)
                {
                    maxParallel = value;
                    // 重新创建 SemaphoreSlim 实例以应用新的并发限制
                    semaphore = new SemaphoreSlim(maxParallel);
                }
            }
        }
    }
    public static event EventHandler? StatusChangedEvent;
    public static DonwloadStatus Status { get; private set; } = new DonwloadStatus();

    private const string HistoryConfigKey = "DownloadHistory";
    private const int MaxHistoryCount = 200;
    private static readonly object _historyLock = new();

    public static List<DownloadRecord> GetHistory()
    {
        lock (_historyLock)
        {
            return Configer.Get<List<DownloadRecord>>(HistoryConfigKey) ?? new List<DownloadRecord>();
        }
    }

    public static void AddHistory(DownloadRecord record)
    {
        lock (_historyLock)
        {
            var list = GetHistory();
            //相同的任务只保留一条
            list.RemoveAll(x => x.Id == record.Id);
            list.Insert(0, record);
            if (list.Count > MaxHistoryCount)
                list.RemoveRange(MaxHistoryCount, list.Count - MaxHistoryCount);
            Configer.Set(HistoryConfigKey, list, out _, true);
        }
    }

    public static void ClearHistory()
    {
        lock (_historyLock)
        {
            Configer.Set(HistoryConfigKey, new List<DownloadRecord>(), out _, true);
        }
    }

    //清理已结束的任务状态(保留正在下载的)
    public static void RemoveFinishedItems()
    {
        Status.Items.RemoveAll(x => !x.IsDownloading);
        StatusChangedEvent?.Invoke(null, EventArgs.Empty);
    }

    public static void Cancel(string id)
    {
        var item = Status.Items.FirstOrDefault(x => x.Id == id);
        if (item != null)
        {
            item.IsCanceled = true;
        }
        if (_activeCts.TryGetValue(id, out var cts))
        {
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    public static async Task<bool> DownloadAsync(string url, string destPath, string id, string? desc, bool updateStatus = true)
    {
        EnsureModernTls();
        var item = new DonwloadItem
        {
            Id = id,
            Desc = desc ?? string.Empty,
            IsDownloading = true,
            Percent = 0,
            ReceivedBytes = 0,
            TotalBytes = 0 // This will be updated once the download starts
        };

        if (updateStatus)
        {
            //清理已完成或已取消的状态
            Status.Items.RemoveAll(x => x.IsDownloadCompleted || x.IsCanceled);

            Status.Items.Add(item);
            StatusChangedEvent?.Invoke(null, EventArgs.Empty);
        }
        //登记下载中的目标文件，壁纸枚举据此跳过半成品（见 DownloadingFiles 注释）
        DownloadingFiles.Begin(destPath);
        using var taskCts = new CancellationTokenSource();
        _activeCts[id] = taskCts;
        bool acquired = false;
        bool createdFile = false;
        try
        {
            await semaphore.WaitAsync(taskCts.Token);
            acquired = true;

            using var httpClient = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
            using var response = await GetResponseWithRetryAsync(httpClient, url, id, taskCts.Token);
            response.EnsureSuccessStatusCode();

            var totalBytes = response.Content.Headers.ContentLength ?? 0;
            item.TotalBytes = totalBytes;

            var destFolder = Path.GetDirectoryName(destPath);
            //判断文件夹不存在
            if (!string.IsNullOrEmpty(destFolder) && !Directory.Exists(destFolder))
            {
                Directory.CreateDirectory(destFolder);
            }

            using (var contentStream = await response.Content.ReadAsStreamAsync())
            using (var fileStream = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                createdFile = true;
                var totalReadBytes = 0L;
                var buffer = new byte[81920];
                int lastPercent = -1;
                var notifyWatch = Stopwatch.StartNew();

                while (true)
                {
                    if (item.IsCanceled || taskCts.IsCancellationRequested)
                    {
                        return false;
                    }

                    var read = await contentStream.ReadAsync(buffer, 0, buffer.Length, taskCts.Token);
                    if (read == 0)
                    {
                        break;
                    }

                    await fileStream.WriteAsync(buffer, 0, read, taskCts.Token);

                    totalReadBytes += read;
                    item.ReceivedBytes = totalReadBytes;
                    int percent = totalBytes > 0 ? (int)((totalReadBytes / (double)totalBytes) * 100) : 0;
                    item.Percent = percent;

                    if (updateStatus && (percent != lastPercent || notifyWatch.ElapsedMilliseconds >= 200))
                    {
                        lastPercent = percent;
                        notifyWatch.Restart();
                        StatusChangedEvent?.Invoke(null, EventArgs.Empty);
                    }
                }
            }
            item.IsDownloadCompleted = true;
            return true;
        }
        catch (OperationCanceledException) when (item.IsCanceled || taskCts.IsCancellationRequested)
        {
            _logger.Info($"Download canceled: id={id}, url={url}");
            return false;
        }
        catch (Exception ex)
        {
            _logger.Error(ex, $"Download failed: id={id}, url={url}");
            Debug.WriteLine(ex);
            return false;
        }
        finally
        {
            if (_activeCts.TryGetValue(id, out var existing) && ReferenceEquals(existing, taskCts))
            {
                _activeCts.TryRemove(id, out _);
            }
            if (createdFile && !item.IsDownloadCompleted)
            {
                try
                {
                    if (File.Exists(destPath))
                        File.Delete(destPath);
                }
                catch (Exception cleanupEx)
                {
                    _logger.Warn(cleanupEx, $"Failed to delete incomplete download: {destPath}");
                }
            }
            item.IsDownloading = false;
            if (acquired)
            {
                semaphore.Release();
            }
            DownloadingFiles.End(destPath);
            if (updateStatus)
            {
                StatusChangedEvent?.Invoke(null, EventArgs.Empty);
            }
        }
    }
}
