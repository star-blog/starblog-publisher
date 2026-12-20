using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;
using StarBlogPublisher.Services.Application;

namespace StarBlogPublisher.Services;

/// <summary>
/// 跨平台读写剪贴板 HTML。
/// Windows: "HTML Format"（CF_HTML）；Linux: text/html；macOS: public.html。
/// </summary>
public static class ClipboardHtml {
    private static readonly string[] WindowsFormats = ["HTML Format"];
    private static readonly string[] LinuxFormats = ["text/html", "text/html;charset=utf-8"];
    private static readonly string[] AppleFormats = ["public.html"];

    private static readonly string[] AllKnownFormats = [
        "HTML Format",
        "text/html",
        "text/html;charset=utf-8",
        "public.html",
    ];

    /// <summary>当前平台写入时应使用的格式标识。</summary>
    public static IReadOnlyList<string> PreferredWriteFormats =>
        OperatingSystem.IsWindows() ? WindowsFormats
        : OperatingSystem.IsMacOS() || OperatingSystem.IsIOS() ? AppleFormats
        : LinuxFormats;

    /// <summary>读取时按优先级尝试的格式：本平台优先，再回退其它平台别名。</summary>
    public static IEnumerable<string> FormatsForRead() {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in PreferredWriteFormats) {
            if (seen.Add(id)) yield return id;
        }

        foreach (var id in AllKnownFormats) {
            if (seen.Add(id)) yield return id;
        }
    }

    public static async Task<string?> TryReadAsync(IClipboard clipboard) {
        var data = await clipboard.TryGetDataAsync();
        if (data == null) return null;

        using (data) {
            foreach (var id in FormatsForRead()) {
                // 优先读原始字节。Windows CF_HTML 与 Linux text/html 都是 UTF-8；
                // 字符串接口在部分后端会按错误编码解码。
                var bytes = await data.TryGetValueAsync(DataFormat.CreateBytesPlatformFormat(id));
                if (bytes is { Length: > 0 }) return WeChatChromeHtml.DecodeClipboardBytes(bytes);

                var text = await data.TryGetValueAsync(DataFormat.CreateStringPlatformFormat(id));
                if (!string.IsNullOrEmpty(text)) return text;
            }

            return null;
        }
    }

    public static async Task WriteAsync(IClipboard clipboard, string htmlFragment, string plainText) {
        var item = new DataTransferItem();
        item.SetText(plainText);

        if (OperatingSystem.IsWindows()) {
            item.Set(
                DataFormat.CreateBytesPlatformFormat("HTML Format"),
                Encoding.UTF8.GetBytes(WeChatChromeHtml.CreateCfHtml(htmlFragment)));
        }
        else if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) {
            item.Set(
                DataFormat.CreateBytesPlatformFormat("public.html"),
                Encoding.UTF8.GetBytes(htmlFragment));
        }
        else {
            // Linux：用 bytes 发布 text/html；部分 Avalonia/X11 后端对 string 载荷处理不稳定。
            item.Set(
                DataFormat.CreateBytesPlatformFormat("text/html"),
                Encoding.UTF8.GetBytes(htmlFragment));
        }

        var dataTransfer = new DataTransfer();
        dataTransfer.Add(item);
        await clipboard.SetDataAsync(dataTransfer);
    }
}
