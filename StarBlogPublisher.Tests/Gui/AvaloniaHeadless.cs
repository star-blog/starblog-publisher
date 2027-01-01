using Avalonia;
using SimdSkia.Avalonia;

namespace StarBlogPublisher.Tests.Gui;

internal static class AvaloniaHeadless {
    private static readonly object Gate = new();
    private static bool _started;

    public static void Ensure() {
        lock (Gate) {
            if (_started || Application.Current != null) return;
            AppBuilder.Configure<Application>()
                .UseSimdSkiaDesktop()
                .SetupWithoutStarting();
            _started = true;
        }
    }
}
