using System.Collections.Generic;
using Avalonia.Media;
using FluentIcons.Common;

namespace FluentIcons.Resources.Avalonia;

internal static class TypefaceManager {
    private static readonly Dictionary<IconSize, Typeface> Fluent = new() {
        [IconSize.Size10] = Face("Fluent System Icons Size10"),
        [IconSize.Size12] = Face("Fluent System Icons Size12"),
        [IconSize.Size16] = Face("Fluent System Icons Size16"),
        [IconSize.Size20] = Face("Fluent System Icons Size20"),
        [IconSize.Size24] = Face("Fluent System Icons Size24"),
        [IconSize.Size28] = Face("Fluent System Icons Size28"),
        [IconSize.Size32] = Face("Fluent System Icons Size32"),
        [IconSize.Size48] = Face("Fluent System Icons Size48"),
    };

    private static readonly Typeface Seagull = Face("Seagull Fluent Icons");

    internal static Typeface GetFluent(IconSize size, IconVariant variant) => size switch {
        IconSize.Resizable when variant != IconVariant.Light => Fluent[IconSize.Size20],
        IconSize.Resizable => Fluent[IconSize.Size32],
        _ => Fluent[size],
    };

    internal static Typeface GetSeagull() => Seagull;

    private static Typeface Face(string family) =>
        new($"avares://FluentIcons.Resources.Avalonia/Assets#{family}");
}
