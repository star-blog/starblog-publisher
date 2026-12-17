using System;
using Avalonia.Controls;
using FluentAvalonia.UI.Controls;

namespace StarBlogPublisher.Services;

/// <summary>
/// OS notification center toasts for long-running work when the main window is not in the foreground.
/// </summary>
public static class SystemNotificationService {
    public const string AppUserModelId = "StarBlog.StarBlogPublisher";
    public const string AppDisplayName = "StarBlog Publisher";

    /// <summary>Optional test sink; when set, <see cref="Show"/> delivers here instead of the OS.</summary>
    public static Action<string, string, FAInfoBarSeverity>? TestSink { get; set; }

    public static void Initialize() {
        if (!OperatingSystem.IsWindows()) return;
        try {
            WindowsToastNotification.Initialize();
        }
        catch {
            // Notifications are optional; never block startup.
        }
    }

    public static void Shutdown() {
        if (!OperatingSystem.IsWindows()) return;
        try {
            WindowsToastNotification.Shutdown();
        }
        catch {
            // Best-effort tray cleanup.
        }
    }

    public static bool ShouldShow(
        bool notifyWhenBackgrounded,
        bool hasWindow,
        bool isActive,
        WindowState windowState) =>
        notifyWhenBackgrounded && hasWindow && (!isActive || windowState == WindowState.Minimized);

    public static string BuildToastXml(string title, string body) =>
        "<toast><visual><binding template=\"ToastGeneric\">" +
        "<text>" + EscapeXml(title) + "</text>" +
        "<text>" + EscapeXml(body) + "</text>" +
        "</binding></visual></toast>";

    public static void Show(string title, string body, FAInfoBarSeverity severity = FAInfoBarSeverity.Informational) {
        if (TestSink != null) {
            TestSink(title, body, severity);
            return;
        }

        if (!OperatingSystem.IsWindows()) return;
        try {
            WindowsToastNotification.Show(title, body);
        }
        catch {
            // Never fail the caller because the OS toast could not be shown.
        }
    }

    internal static string EscapeXml(string value) =>
        string.IsNullOrEmpty(value)
            ? string.Empty
            : value
                .Replace("&", "&amp;", StringComparison.Ordinal)
                .Replace("<", "&lt;", StringComparison.Ordinal)
                .Replace(">", "&gt;", StringComparison.Ordinal)
                .Replace("\"", "&quot;", StringComparison.Ordinal)
                .Replace("'", "&apos;", StringComparison.Ordinal);
}
