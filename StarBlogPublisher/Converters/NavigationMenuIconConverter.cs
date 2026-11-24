using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using FluentAvalonia.UI.Controls;
using FluentIcons.Avalonia.Fluent;
using FluentIcons.Common;
using StarBlogPublisher.Services;
using StarBlogPublisher.ViewModels;

namespace StarBlogPublisher.Converters;

/// <summary>
/// 侧栏图标。公众号项使用微信标志，其余项使用 Fluent 图标。
/// 绑定值依次为 NavIcon、Tag。
/// </summary>
public sealed class NavigationMenuIconConverter : IMultiValueConverter {
    public static readonly NavigationMenuIconConverter Instance = new();

    // Font Awesome brands "weixin"。图形本身偏宽，侧栏格子又会按边界撑满，
    // 所以把标志放进方形边界里，长边只占格子的一部分，视觉大小才接近 Fluent 图标。
    private const double WeChatInkPortion = 0.8;

    private static readonly Geometry WeChatGeometry = CreateWeChatGeometry();

    private static Geometry CreateWeChatGeometry() {
        var icon = AppAssets.WeChatLogo;
        var ink = icon.Bounds;
        var side = Math.Max(ink.Width, ink.Height) / WeChatInkPortion;
        var left = ink.Center.X - side / 2;
        var top = ink.Center.Y - side / 2;

        var padding = new StreamGeometry();
        using (var context = padding.Open()) {
            context.BeginFigure(new Point(left, top), false);
            context.LineTo(new Point(left + 0.01, top));
            context.EndFigure(false);
            context.BeginFigure(new Point(left + side, top + side), false);
            context.LineTo(new Point(left + side - 0.01, top + side));
            context.EndFigure(false);
        }

        var group = new GeometryGroup();
        group.Children.Add(icon);
        group.Children.Add(padding);
        return group;
    }

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture) {
        if (values.Count > 1 && values[1] is string tag && tag == nameof(ShellPageId.WeChat)) {
            return new FAPathIconSource { Data = WeChatGeometry };
        }

        if (values.Count == 0 || values[0] is not Icon icon) {
            return null;
        }

        return new FluentIconSource {
            Icon = icon,
            IconVariant = IconVariant.Regular
        };
    }
}
