using System;
using System.Collections.Generic;
using System.IO;

namespace WallpaperCore.Libs;

/// <summary>
/// 正在下载中的壁纸文件登记表（支持嵌套引用计数，覆盖主文件下载 → 封面下载 → meta 落盘全程）。
/// 壁纸枚举据此跳过半成品文件：避免下载未落盘时误触发 mpv 截图或产生孤儿封面。
/// </summary>
public static class DownloadingFiles
{
    static readonly object _sync = new();
    static readonly Dictionary<string, int> _refs = new();

    //windows 路径大小写/分隔符不敏感，统一成完整路径小写再比较
    static string Normalize(string path) => Path.GetFullPath(path).ToLowerInvariant();

    public static void Begin(string path)
    {
        var key = Normalize(path);
        lock (_sync)
        {
            _refs[key] = _refs.TryGetValue(key, out int count) ? count + 1 : 1;
        }
    }

    public static void End(string path)
    {
        var key = Normalize(path);
        lock (_sync)
        {
            if (!_refs.TryGetValue(key, out int count))
                return;
            if (count <= 1)
                _refs.Remove(key);
            else
                _refs[key] = count - 1;
        }
    }

    public static bool Contains(string path)
    {
        var key = Normalize(path);
        lock (_sync)
        {
            return _refs.ContainsKey(key);
        }
    }
}
