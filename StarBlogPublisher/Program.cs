using Avalonia;
using Avalonia.Threading;
using AvaloniaEdit;
using FluentAvalonia.UI;
using FluentAvalonia.UI.Windowing;
using System;
using System.IO;
using System.Reflection;
using SimdSkia.Avalonia;
using StarBlogPublisher.Services;

namespace StarBlogPublisher;

public sealed class Program {
    [STAThread]
    public static void Main(string[] args) {
        StartupLog.Mark("main_enter");
        AppDomain.CurrentDomain.AssemblyResolve += ResolveSkiaSharpForwarder;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            LogCrash("domain", e.ExceptionObject as Exception);
        try {
            BuildAvaloniaApp()
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex) {
            LogCrash("main", ex);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() {
        var appBuilder = AppBuilder.Configure<App>()
            .UseSimdSkiaDesktop(options => {
                options.UseCpu();
                var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
                foreach (var name in new[] { "segoeui.ttf", "segoeuib.ttf", "msyh.ttc", "msyhbd.ttc", "msyh.ttf" }) {
                    var path = Path.Combine(fonts, name);
                    if (File.Exists(path)) options.FontFiles.Add(path);
                }
            })
            // Prime satellite UI assemblies before FALocalizationHelper / theme fonts resolve avares://.
            .AfterPlatformServicesSetup(_ => {
                PrimeAotAssemblies();
                Dispatcher.UIThread.UnhandledException += (_, e) =>
                    LogCrash("dispatcher", e.Exception);
            });

#if DEBUG
        appBuilder = appBuilder.LogToTrace();
#endif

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
        _ = typeof(FluentIcons.Resources.Avalonia.TypefaceManager).Assembly;
        StartupLog.Mark("aot_assemblies_primed");
    }

    private static Assembly? ResolveSkiaSharpForwarder(object? sender, ResolveEventArgs args) {
        var name = new AssemblyName(args.Name).Name;
        if (!string.Equals(name, "SkiaSharp", StringComparison.OrdinalIgnoreCase)) {
            return null;
        }

        var dir = AppContext.BaseDirectory;
        var path = Path.Combine(dir, "SkiaSharp.dll");
        return File.Exists(path) ? Assembly.LoadFrom(path) : null;
    }

    private static void LogCrash(string source, Exception? ex) {
        try {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "StarBlogPublisher");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "simdskia-crash.log"),
                $"{DateTime.UtcNow:O} {source}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch {
            // Experiment diagnostics must not throw during crash reporting.
        }
    }
}
