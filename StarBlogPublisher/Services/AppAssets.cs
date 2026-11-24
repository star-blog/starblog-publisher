using System.IO;
using System.Reflection;
using Avalonia.Media.Imaging;

namespace StarBlogPublisher.Services;

/// <summary>
/// Loads bundled images without Avalonia's avares:// assembly resolver.
/// Native AOT cannot Assembly.Load by name; EmbeddedResource streams stay reliable.
/// </summary>
internal static class AppAssets {
    private const string LogoResourceName = "StarBlogPublisher.Assets.logo.webp";

    public static Bitmap? TryLoadLogo() {
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(LogoResourceName);
        if (stream is null) {
            return null;
        }

        using (stream) {
            return new Bitmap(stream);
        }
    }
}
