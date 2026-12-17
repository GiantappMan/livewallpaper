using System;

namespace Client.Libs;

/// <summary>
/// 解析 livewallpaper3:// 自定义协议参数为客户端壳内路由（如 hub?target=...）。
/// 兼容 Chromium/Edge 规范化吞掉内嵌协议冒号（livewallpaper3://https//...）与 URL 编码格式。
/// </summary>
public static class ProtocolUriParser
{
    private const string SchemePrefix = "livewallpaper3://";

    public static string? TryParseShellPath(string? rawArg, bool allowLocalhost = false)
    {
        if (string.IsNullOrWhiteSpace(rawArg))
            return null;

        string trimmed = rawArg!.Trim();
        if (!trimmed.StartsWith(SchemePrefix, StringComparison.OrdinalIgnoreCase))
            return null;

        string payload = trimmed.Substring(SchemePrefix.Length).Trim();
        if (payload.Length == 0)
            return null;

        string candidate = ExtractTargetUrl(payload);
        candidate = RestoreEmbeddedHttpScheme(candidate);

        if (!IsAllowedTargetUrl(candidate, allowLocalhost))
            return null;

        return $"hub?target={Uri.EscapeDataString(candidate)}";
    }

    private static string ExtractTargetUrl(string payload)
    {
        // 兼容结构化格式：livewallpaper3://open?url=<encoded>
        if (payload.StartsWith("open?", StringComparison.OrdinalIgnoreCase))
        {
            string query = payload.Substring("open?".Length);
            foreach (string part in query.Split('&'))
            {
                if (part.StartsWith("url=", StringComparison.OrdinalIgnoreCase))
                {
                    return Uri.UnescapeDataString(part.Substring(4)).Trim();
                }
            }
        }

        // 兼容整体编码格式：livewallpaper3://https%3A%2F%2F...
        if (payload.StartsWith("https%3A", StringComparison.OrdinalIgnoreCase)
            || payload.StartsWith("http%3A", StringComparison.OrdinalIgnoreCase))
        {
            return Uri.UnescapeDataString(payload).Trim();
        }

        return payload;
    }

    private static string RestoreEmbeddedHttpScheme(string value)
    {
        // Chromium/Edge 解析 livewallpaper3://https://host 时会吞掉内嵌冒号，变成 https//host 或 http//host
        if (value.StartsWith("https//", StringComparison.OrdinalIgnoreCase))
            return "https://" + value.Substring("https//".Length);
        if (value.StartsWith("http//", StringComparison.OrdinalIgnoreCase))
            return "http://" + value.Substring("http//".Length);
        if (value.StartsWith("https/", StringComparison.OrdinalIgnoreCase)
            && !value.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return "https://" + value.Substring("https/".Length);
        if (value.StartsWith("http/", StringComparison.OrdinalIgnoreCase)
            && !value.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            return "http://" + value.Substring("http/".Length);
        return value;
    }

    private static bool IsAllowedTargetUrl(string url, bool allowLocalhost)
    {
        if (UrlGuard.IsSafeHttpUrl(url))
            return true;

        if (!allowLocalhost)
            return false;

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return false;

        return (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) && uri.IsLoopback;
    }
}
