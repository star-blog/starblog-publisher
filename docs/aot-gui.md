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

发布默认采用图标复用方案，已用实际 AOT 产物确认公众号页空状态和侧栏的微信标志正常显示。其余裁剪方案能打开主窗口，发布前还需要覆盖 Markdown 预览、站点文章与设置等依赖运行时加载或反射的路径。

## AOT 兼容性

- Avalonia 12.1.2 的资源解析器通过 `Assembly.GetName()` 查找程序集。对带本地化资源的程序集，invariant globalization 可能令查找失败，导致缺少 `avares://FluentAvalonia/Assets/ControlStrings.json`。同一份代码切换该选项即可复现。开启 globalization 的体积差约 0.21 MB。
- `Program.PrimeAotAssemblies` 在主题加载前引用 UI 程序集。应用图标使用嵌入资源，`ViewLocator` 使用显式映射。
- 工作区历史、文章属性快照和公众号主题已使用 JSON 源生成。`rd.xml` 保留 Refit、Newtonsoft.Json 和 UI 所需的反射元数据。站点文章、设置导出和公众号草稿等路径仍有裁剪或 AOT 警告，需要在发布产物上验证。
