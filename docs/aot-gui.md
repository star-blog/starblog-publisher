# GUI Native AOT

本地脚本和发布流水线从 GUI 项目文件读取 AOT 配置。构建脚本默认选择当前主机支持的 AOT 目标。

## 构建

```powershell
dotnet run --file .\build.cs -- --profile aot
dotnet publish StarBlogPublisher/StarBlogPublisher.csproj -c Release -r win-x64 --self-contained true -p:PublishAot=true
```

Windows 需要 Visual Studio 的「使用 C++ 的桌面开发」工作负载。`build.cs` 生成 ZIP，并将最后一次成功发布的 Windows EXE 及其原生 DLL 放在 `dist/` 下。分发 AOT 版本时，请使用完整的 ZIP。

## Windows x64 复测

使用 .NET SDK 10.0.404 和空白应用配置。大小按十进制 MB 计算，排除调试符号。窗口时间从启动进程到检测到主窗口，取预热后 8 轮交替运行的中位数。

| 产物 | 解压体积 | ZIP | 主窗口出现 |
| --- | ---: | ---: | ---: |
| Native AOT，默认优化（实验基线） | 97.10 MB | 36.83 MB | 378 ms |
| Framework-dependent 单文件 | 63.96 MB | 23.51 MB | 1,516 ms |
| Self-contained 单文件，未裁剪 | 137.33 MB | 55.27 MB | 1,506 ms |

启用 `OptimizationPreference=Size` 后，AOT 为 **84.09 MB 解压 / 35.59 MB ZIP**。独立配对复测中，默认优化和 Size 的窗口中位数分别为 551 ms 和 541 ms。Framework-dependent 需要目标机器安装 .NET 10。

应用也会记录内部阶段到 `%LocalAppData%\StarBlogPublisher\startup.log`。`window_opened` 对应 Avalonia 的 `Opened` 事件，`webview_navigation_completed` 对应首次 WebView 导航完成。系统冷启动和预览就绪需单独测量。

## 进一步瘦身

以下对照均使用 `OptimizationPreference=Size`、win-x64 和相同的 ZIP 压缩级别。Skia、HarfBuzz 和 ANGLE 三个原生 DLL 合计 18.84 MB。

| 配置 | 解压体积 | ZIP |
| --- | ---: | ---: |
| Size 基线 | 84.09 MB | 35.59 MB |
| **复用微信图标几何，移除 Font Awesome 依赖** | **79.43 MB** | **34.87 MB** |
| 移除项目文件的 `TrimmerRootAssembly` 项 | 83.27 MB | 35.21 MB |
| 再移除 `rd.xml` 的 Avalonia、Avalonia.Markup.Xaml 和 FluentAvalonia 整库保留 | 78.67 MB | 33.30 MB |
| 再移除 GUI 应用程序集的整库保留 | 77.67 MB | 32.92 MB |
| 复用图标并移除三项 UI 整库保留，保留 GUI 应用程序集 | 74.01 MB | 32.57 MB |

发布默认采用图标复用，并去掉 Avalonia / FluentAvalonia / AvaloniaEdit / FluentIcons 的整库保留，只保留 GUI 应用程序集。2026-12-17 用 SDK 10.0.400 复测：

| 配置 | 解压体积 | ZIP | 预热开窗 |
| --- | ---: | ---: | ---: |
| 图标复用（旧默认） | 79.42 MB | 34.98 MB | 273 ms |
| 只去掉 rd.xml 的 Avalonia / Markup.Xaml / FluentAvalonia 根 | 78.62 MB | 34.64 MB | 273 ms |
| 再去掉三项 UI `TrimmerRootAssembly` | 74.00 MB | 32.68 MB | 200 ms |
| Windows 发布去掉 Inter 字体包 | 74.00 MB | — | — |
| 审校改为直接 `ChatClient`，去掉 MAF Workflows | 70.79 MB | 31.38 MB | 225 ms |
| 剩余应用 JSON 改源生成，去掉反射 Binding 和 GUI ReactiveUI | 70.94 MB | 31.44 MB | 224 ms |
| **关掉 STJ 反射默认，元数据草案走源生成（当前默认）** | **70.30 MB** | **31.17 MB** | **226 ms** |

exe 从 60.58 MB 降到 51.46 MB。Skia + ANGLE + HarfBuzz 仍是 18.84 MB。当前默认已用实际 AOT 产物确认主窗口能打开。

上一刀把应用 JSON 改成源生成后，`JsonSerializerIsReflectionEnabledByDefault` 仍为 true，解压体积曾到 70.94 MB。文章元数据草案改为 `ChatResponseFormat.ForJsonSchema` 加源生成反序列化后，该开关可以关掉，反射 STJ 实现被裁掉，解压 −0.64 MB。生产代码里的 `new Binding(string)` 已换成属性赋值或 `IObservable` 覆盖；GUI 的 `ReactiveUI` 24 没有代码引用，已从项目文件移除。Core 里的 `ReactiveUI.Primitives` 仍由 Refit 15 带入。

只去掉 `rd.xml` 的 UI 根几乎没瘦（−0.80 MB），因为 `FluentAvalonia` 还在 `TrimmerRootAssembly` 里。三项 UI 根一起拿掉才对上此前 74.01 MB 的记录。

win-x64 Native AOT 会把 `OperatingSystem.IsWindows()` 当成常量，Inter 那条分支本来就会被消掉，所以再排除 `Avalonia.Fonts.Inter` 体积不变。条件引用仍保留，避免非 AOT 的 win-* 发布带上字体程序集，Linux/macOS 发布继续用 Inter。

去掉 `Microsoft.Agents.AI.Workflows` 后，发布前审校走 `IChatClient.GetResponseAsync`。结构化输出仍需要显式引用 `Microsoft.Extensions.AI`（以前靠 Workflows 间接带上）。AI 相关单元测试 90 项通过。

## SimdSkia 0.1.16（未跑通窗口）

把 GUI 渲染后端和 Core 的 `SK*` 从 SkiaSharp 3.119.4 换成 [SimdSkia](https://www.nuget.org/packages/SimdSkia/0.1.16) 纯 C# SIMD 实现，目标是拿掉 Skia + ANGLE + HarfBuzz 合计 18.84 MB 的原生地板。启动改为 `UseSimdSkiaDesktop(options => options.UseCpu())`，并显式加入 Segoe UI / 微软雅黑 glyf 字体。`Sdcb.WordCloud` 绑的是原版 `SkiaSharp.dll` 程序集身份，兼容层无法替代，词云对话框只保留 API 拉取。

FluentAvaloniaUI 3.1.0 仍传递依赖 `Avalonia.Skia`，项目里用 `ExcludeAssets=all` 挡住编译期的 `SK*` 类型冲突。ILC 会把 FA 里引用 SkiaSharp 的方法编成永远抛异常的桩。

| 产物 | 解压体积 | ZIP | 主窗口 |
| --- | ---: | ---: | ---: |
| 当前默认（SkiaSharp + ANGLE + HarfBuzz） | 70.30 MB | 31.17 MB | 226 ms，可开窗 |
| SimdSkia AOT exe（不含三个原生 DLL） | **56.35 MB** | **25.66 MB** | 未稳定开窗 |
| 相对默认 | **−13.95 MB** | **−5.51 MB** | — |
| AOT exe 本身 | 51.46 → 56.35 MB（+4.89 MB 托管光栅进 ILC） | — | — |

`dotnet publish -o` 仍会把 `libSkiaSharp.dll` / `libHarfBuzzSharp.dll` 抄到输出目录（包内时间戳 2026-02/05），ANGLE `av_libglesv2.dll` 已消失。ILC `native\` 目录里只有 exe。上表按「只有 exe、不含旁路原生库」计算。

### 跑不起来的原因

1. **JIT**：`window_opened` 约 1.2 s 后，首次绘制 FluentIcons 时 `SimdSkia.Text.TrueTypeFont` 抛 `NotSupportedException: Only TrueType glyf fonts are supported; CFF/WOFF require separate parsers.` FluentIcons.Resources.Avalonia 的嵌入字体不是 glyf TTF。异常发生在 `WndProc` 绘制路径，`Dispatcher.UnhandledException` 接不住，进程以 `STATUS_FATAL_USER_CALLBACK_EXCEPTION` 退出。
2. **AOT**：壳层构造完成后 `FileNotFoundException: SkiaSharp`。ILC 日志里 `IconSourceConverter`、`FAIconHelpers.CreateFromUnknown`、`FAProgressRingAnimatedVisual` 都因为缺少 SkiaSharp 程序集而变成 throw 桩。FluentAvalonia 编译时绑定的是强名称 `SkiaSharp.dll`，SimdSkia 兼容层程序集身份不同，不能当二进制替换。
3. **Core 成像**：495 项测试里 494 通过。失败的一项是 8×70000 透明 PNG，SimdSkia 编解码认不出这个极端尺寸。封面、方向、GIF、常规压缩路径可用。
4. **词云**：`Sdcb.WordCloud` 2.0.1 同样绑定原版 SkiaSharp 程序集，实验里拿掉了该包。

结论：体积账对得上，这 18.84 MB 原生地板确实是下一刀；当前 FA 3.1.0 + FluentIcons 嵌入字体 + 词云包把这条路堵住了。要继续需要 SimdSkia 能跳过/解析 CFF 图标字体，并且 FluentAvalonia 不再硬依赖原版 SkiaSharp 程序集。

## 下一步

- FluentAvalonia / FluentIcons 对原版 SkiaSharp 和 CFF 图标字体的硬依赖，是 SimdSkia 替换的阻塞项。
- Refit `RestService.For<T>` 仍整库反射，`rd.xml` 保留 Refit 与 Newtonsoft.Json。Core 里的 `ReactiveUI.Primitives` 由 Refit 15 带入，去不掉。这是剩下最大的应用侧反射根。

## AOT 兼容性

- Avalonia 12.1.2 的资源解析器通过 `Assembly.GetName()` 查找程序集。对带本地化资源的程序集，invariant globalization 可能令查找失败，导致缺少 `avares://FluentAvalonia/Assets/ControlStrings.json`。同一份代码切换该选项即可复现。开启 globalization 的体积差约 0.21 MB。
- `Program.PrimeAotAssemblies` 在主题加载前引用 UI 程序集。应用图标使用嵌入资源，`ViewLocator` 使用显式映射。
- 工作区历史、文章属性快照、公众号主题、设置导出、微信草稿、AI 模型列表和文章元数据草案已使用 JSON 源生成。AOT 发布关闭 STJ 反射默认。`rd.xml` 仍整库保留 Refit 与 Newtonsoft.Json，并按类型保留 Core 的 API 模型。FluentAvalonia 只靠编译绑定和 GUI 程序集根到达。Refit 路径仍有裁剪警告，需要在发布产物上验证。
