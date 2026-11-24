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

## AOT 兼容性

- Avalonia 12.1.2 的资源解析器通过 `Assembly.GetName()` 查找程序集。对带本地化资源的程序集，invariant globalization 可能令查找失败，导致缺少 `avares://FluentAvalonia/Assets/ControlStrings.json`。同一份代码切换该选项即可复现。开启 globalization 的体积差约 0.21 MB。
- `Program.PrimeAotAssemblies` 在主题加载前引用 UI 程序集。应用图标使用嵌入资源，`ViewLocator` 使用显式映射。
- 工作区历史、文章属性快照和公众号主题已使用 JSON 源生成。`rd.xml` 保留 Refit、Newtonsoft.Json 和 UI 所需的反射元数据。站点文章、设置导出和公众号草稿等路径仍有裁剪或 AOT 警告，需要在发布产物上验证。
