using Avalonia;
using Avalonia.Media;
using AvaloniaEdit;
using FluentAvalonia.UI;
using FluentAvalonia.UI.Windowing;
using System;
using Optris.Icons.Avalonia;
using Optris.Icons.Avalonia.FontAwesome;
using StarBlogPublisher.Services;

namespace StarBlogPublisher;

sealed class Program {
    [STAThread]
    public static void Main(string[] args) {
        StartupLog.Mark("main_enter");
        BuildAvaloniaApp()
            .StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() {
        IconProvider.Current.Register<FontAwesomeIconProvider>();

        var appBuilder = AppBuilder.Configure<App>()
            .UsePlatformDetect()
            // Prime satellite UI assemblies before FALocalizationHelper / theme fonts resolve avares://.
            .AfterPlatformServicesSetup(_ => PrimeAotAssemblies());

#if DEBUG
        appBuilder = appBuilder.LogToTrace();
#endif

        if (!OperatingSystem.IsWindows()) {
            appBuilder = appBuilder.WithInterFont()
                .With(new FontManagerOptions {
                    DefaultFamilyName = "fonts:Inter#Inter"
                });
        }

        StartupLog.Mark("avalonia_builder_ready");
        return appBuilder;
    }

    /// <summary>
    /// Native AOT cannot load assemblies dynamically. Reference the UI assemblies
    /// before Avalonia looks for their avares:// resources.
    /// </summary>
    private static void PrimeAotAssemblies() {
        _ = typeof(App).Assembly;
        _ = typeof(FAAppWindow).Assembly;
        _ = typeof(FALocalizationHelper).Assembly;
        _ = typeof(TextEditor).Assembly;
        _ = typeof(FluentIcons.Avalonia.Fluent.SymbolIcon).Assembly;
        _ = typeof(FontAwesomeIconProvider).Assembly;
        StartupLog.Mark("aot_assemblies_primed");
    }
}
