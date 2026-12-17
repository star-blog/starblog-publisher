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
| **剩余应用 JSON 改源生成，去掉反射 Binding 和 GUI ReactiveUI（当前默认）** | **70.94 MB** | **31.44 MB** | **224 ms** |

exe 从 60.58 MB 降到 52.10 MB。Skia + ANGLE + HarfBuzz 仍是 18.84 MB。当前默认已用实际 AOT 产物确认主窗口能打开。

JSON 源生成清掉了设置导出、微信草稿和 AI 模型列表的 IL2026，但 `JsonSerializerIsReflectionEnabledByDefault` 仍为 true（MEAI `GenerateStructuredAsync<T>` 还走反射 STJ），所以源生成元数据叠在反射实现上，解压体积 +0.16 MB。生产代码里的 `new Binding(string)` 已换成属性赋值或 `IObservable` 覆盖；GUI 的 `ReactiveUI` 24 没有代码引用，已从项目文件移除。Core 里的 `ReactiveUI.Primitives` 仍由 Refit 15 带入。

只去掉 `rd.xml` 的 UI 根几乎没瘦（−0.80 MB），因为 `FluentAvalonia` 还在 `TrimmerRootAssembly` 里。三项 UI 根一起拿掉才对上此前 74.01 MB 的记录。

win-x64 Native AOT 会把 `OperatingSystem.IsWindows()` 当成常量，Inter 那条分支本来就会被消掉，所以再排除 `Avalonia.Fonts.Inter` 体积不变。条件引用仍保留，避免非 AOT 的 win-* 发布带上字体程序集，Linux/macOS 发布继续用 Inter。

去掉 `Microsoft.Agents.AI.Workflows` 后，发布前审校走 `IChatClient.GetResponseAsync`。结构化输出仍需要显式引用 `Microsoft.Extensions.AI`（以前靠 Workflows 间接带上）。AI 相关单元测试 90 项通过。

## 下一步

- 挡住关闭 STJ 反射默认的路径只剩 MEAI `GenerateStructuredAsync<T>`。关掉 `JsonSerializerIsReflectionEnabledByDefault` 才是 STJ 体积上的真正收益。
- Refit `RestService.For<T>` 仍整库反射，`rd.xml` 保留 Refit 与 Newtonsoft.Json。Core 里的 `ReactiveUI.Primitives` 由 Refit 15 带入，去不掉。

## AOT 兼容性

- Avalonia 12.1.2 的资源解析器通过 `Assembly.GetName()` 查找程序集。对带本地化资源的程序集，invariant globalization 可能令查找失败，导致缺少 `avares://FluentAvalonia/Assets/ControlStrings.json`。同一份代码切换该选项即可复现。开启 globalization 的体积差约 0.21 MB。
- `Program.PrimeAotAssemblies` 在主题加载前引用 UI 程序集。应用图标使用嵌入资源，`ViewLocator` 使用显式映射。
- 工作区历史、文章属性快照、公众号主题、设置导出、微信草稿和 AI 模型列表已使用 JSON 源生成。`rd.xml` 仍整库保留 Refit 与 Newtonsoft.Json，并按类型保留 Core 的 API 模型。FluentAvalonia 只靠编译绑定和 GUI 程序集根到达。Refit 路径仍有裁剪警告，需要在发布产物上验证。
