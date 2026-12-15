using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.VisualTree;
using AvaloniaEdit;
using StarBlogPublisher.Models;
using StarBlogPublisher.Services;
using StarBlogPublisher.Services.Application;
using StarBlogPublisher.ViewModels;
using StarBlogPublisher.Views;
using StarBlogPublisher.Views.Controls;

namespace StarBlogPublisher.DesktopTests;

internal sealed partial class WorkspaceScenarios {
    public async Task SitePostsLayout() {
        // Populate disposable view models: this scenario never contacts or changes a real site.
        var library = shell.SitePostsPage;
        library.HasLoaded = true;
        shell.ActivePage = library;
        await Task.Delay(200);
        var listView = window.GetVisualDescendants().OfType<SitePostsView>().First();
        if (!listView.FindControl<StackPanel>("EmptyState")!.IsVisible)
            throw new Exception("Logged-out library has no empty state");
        Capture(window, Path.Combine(output, "site-posts-login.png"));

        for (var i = 0; i < 28; i++) library.Posts.Add(new SitePostListItem(new BlogPost {
            Id = $"preview-{i}", Title = i == 0 ? "团队 Web 开发规范：DjangoStarter 与 Next.js 的工程约定" : $"第 {i + 1} 篇站点文章",
            Category = new Category { Id = 1, Text = "开发笔记" }, IsPublish = i % 3 != 0,
            LastUpdateTime = new DateTime(2026, 10, 3, 9, 30, 0), Slug = $"preview-{i}"
        }));
        library.TotalCount = 48;
        library.TotalPages = 3;
        library.StatusMessage = "已加载线上文章";
        library.SelectedPost = library.Posts[0];
        await Task.Delay(150);
        if (listView.FindControl<StackPanel>("EmptyState")!.IsVisible)
            throw new Exception("Empty state overlays populated rows");
        await CheckSiteLayout("site-posts-list");
        var childCategory = new Category { Id = 2, Text = "工程实践" };
        var category = new Category { Id = 1, Text = "开发笔记",
            Nodes = [.. Enumerable.Range(3, 20).Select(i => new Category { Id = i, Text = $"分类 {i}" }), childCategory] };
        library.HasLoaded = false; // Exercise selection bindings without requesting the real site.
        library.CategoryFilters.Add(category);
        await CheckCategoryPicker(listView.FindControl<Button>("CategoryFilterButton")!, category, childCategory,
            chosen => {
                if (!ReferenceEquals(library.SelectedCategoryFilter, chosen)) throw new Exception("Category tree did not update list filter");
            }, "site-posts-category-filter");
        library.SelectedCategoryFilter = SitePostsViewModel.AllCategoriesSentinel;
        library.HasLoaded = true;

        var api = ApiService.Instance;
        var auth = new AuthApplicationService(AppSettings.Instance, GlobalState.Instance, api);
        var editorVm = new SitePostEditorViewModel(shell, new ArticleLibraryApplicationService(api, auth),
            new CategoryApplicationService(api, auth), "preview", _ => { }) {
            Title = "团队 Web 开发规范", Content = "# 团队 Web 开发规范\n\n## 一、总体约定\n\n统一代码风格，保持前后端接口一致。\n\n```csharp\nvar title = \"StarBlog\";\n```\n\n" + string.Join("\n\n", Enumerable.Range(1, 30).Select(i => $"### {i}. 开发约定\n\n提交前检查代码与文章内容。")),
            Summary = "团队开发与发布约定。", Slug = "team-web-guide", PostUrl = "https://example.com/p/team-web-guide", IsPublish = true
        };
        editorVm.Categories.Add(category);
        editorVm.SelectedCategory = childCategory;
        editorVm.IsLoaded = true;
        editorVm.StatusMessage = "已加载线上文章";
        library.OpenStackPage(editorVm, "编辑文章");
        await Task.Delay(200);
        var editorView = window.GetVisualDescendants().OfType<SitePostEditorView>().First();
        var source = editorView.FindControl<MarkdownEditorView>("OnlineEditor")!.FindControl<TextEditor>("Editor")!;
        if (source.Text != editorVm.Content) throw new Exception("Remote content did not reach Markdown editor");
        await CheckCategoryPicker(editorView.FindControl<Button>("EditorCategoryButton")!, category, childCategory,
            chosen => {
                if (!ReferenceEquals(editorVm.SelectedCategory, chosen)) throw new Exception("Category tree did not update online article");
            }, "site-posts-editor-category");
        source.Document.Insert(0, "编辑测试\n");
        if (editorVm.Content != source.Text || !editorVm.IsDirty || !editorVm.CanSave)
            throw new Exception("Markdown editor changes did not reach save state");
        await CheckSiteLayout("site-posts-editor");
        editorVm.Content = "# 服务端返回的正文\n\n保存后的内容。";
        if (source.Text != editorVm.Content) throw new Exception("Reloaded content did not update editor");

        var categories = new CategoryManageViewModel(new CategoryApplicationService(api, auth));
        categories.Items.Add(new CategoryManageItem { Id = 1, Name = "开发笔记", Visible = true });
        categories.Items.Add(new CategoryManageItem { Id = 2, ParentId = 1, Depth = 1, Name = "工程实践", Visible = true });
        categories.Items.Add(new CategoryManageItem { Id = 3, Name = "生活记录", Visible = false });
        categories.SelectedItem = categories.Items[0];
        categories.StatusMessage = "共 3 个分类";
        library.OpenStackPage(categories, "分类管理");
        await Task.Delay(150);
        await CheckSiteLayout("site-posts-categories");
        library.ActiveStackPage = null;
        library.IsStackNavigating = false;
        library.Posts.Clear();
        shell.ActivePage = shell.Workspace;
        var localPath = Path.Combine(output, "category-picker.md");
        await File.WriteAllTextAsync(localPath, "# 分类选择验证\n\n共享分类树。");
        await shell.Workspace.OpenPathAsync(localPath);
        var year = new Category { Id = 2026, Text = "2026" };
        var essays = new Category { Id = 30, Text = "随笔",
            Nodes = [.. Enumerable.Range(2022, 4).Select(i => new Category { Id = i, Text = i.ToString() }), year] };
        shell.PublishPage.Categories = [new Category { Id = 31, Text = "计算机基础" }, essays,
            new Category { Id = 32, Text = "开箱评测" }, category];
        shell.PublishPage.IsLoggedIn = true;
        await Task.Delay(150);
        var inspector = window.GetVisualDescendants().OfType<ArticleInspectorView>().First();
        await CheckCategoryPicker(inspector.FindControl<Button>("WorkspaceCategoryButton")!, essays, year,
            chosen => {
                if (!ReferenceEquals(shell.PublishPage.SelectedCategory, chosen)) throw new Exception("Shared tree broke workspace category selection");
            }, "workspace-category", showManagementActions: true);
        shell.PublishPage.IsLoggedIn = false;
    }

    public async Task SitePostsPreview() {
        var api = ApiService.Instance;
        var auth = new AuthApplicationService(AppSettings.Instance, GlobalState.Instance, api);
        var document = new SitePostEditorViewModel(shell, new ArticleLibraryApplicationService(api, auth),
            new CategoryApplicationService(api, auth), "preview", _ => { }) {
            Title = "站点文章预览", Content = "# 站点文章预览\n\n实时预览正文。\n\n| 项目 | 状态 |\n| --- | --- |\n| 共享编辑器 | 已启用 |\n\n```csharp\nvar mode = \"Split\";\n```\n\n" + string.Join("\n\n", Enumerable.Range(1, 35).Select(i => $"## 章节 {i}\n\n第 {i} 段正文。")),
            IsLoaded = true, PostUrl = "https://example.com/p/preview"
        };
        shell.ActivePage = shell.SitePostsPage;
        shell.SitePostsPage.OpenStackPage(document, "编辑文章");
        await Task.Delay(150);
        var view = window.GetVisualDescendants().OfType<SitePostEditorView>().First();
        var source = view.FindControl<MarkdownEditorView>("OnlineEditor")!.FindControl<TextEditor>("Editor")!;
        var toolbar = view.GetVisualDescendants().OfType<MarkdownEditorToolbar>().First();
        void Mode(string name) {
            var button = toolbar.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
                .First(b => b.CommandParameter as string == name);
            if (button.Command == null) throw new Exception("Shared editor toolbar command did not bind");
            button.Command.Execute(button.CommandParameter);
        }
        Mode("Split");
        var browser = (await WaitUntilAsync(() => Task.FromResult(view.GetVisualDescendants().OfType<NativeWebView>()
            .FirstOrDefault(b => b.Name == "PreviewBrowser")), "Site preview WebView was not created", 15000))!;
        await WaitUntilAsync(async () => {
            try { return await browser.InvokeScript("!!document.querySelector('table') && !!document.querySelector('pre code')") == "true"; }
            catch (InvalidOperationException) { return false; }
        }, "Site article preview did not render tables and code", 15000);
        if (!document.IsSplitMode || !source.IsVisible || document.InspectorColumnWidth.Value != 0)
            throw new Exception("Split mode did not allocate space to source and preview");
        source.Document.Insert(0, "# 实时编辑验证\n\n");
        await WaitUntilAsync(async () => {
            try { return await browser.InvokeScript("document.querySelector('h1')?.textContent === '实时编辑验证'") == "true"; }
            catch (InvalidOperationException) { return false; }
        }, "Site preview did not update after editing", 10000);
        Mode("Preview");
        if (!document.IsPreviewMode || document.IsSourcePaneVisible) throw new Exception("Preview toolbar button did not change mode");
        shell.PreviewTheme(ThemeMode.Dark);
        await WaitUntilAsync(async () => {
            try { return await browser.InvokeScript("document.body.classList.contains('preview-dark')") == "true"; }
            catch (InvalidOperationException) { return false; }
        }, "Site preview did not follow dark theme", 10000);
        Mode("Source");
        if (!document.IsSourceMode || source.Text != document.Content || document.InspectorColumnWidth.Value < 240)
            throw new Exception("Returning to source mode lost content or inspector");
        shell.PreviewTheme(ThemeMode.Light);
        shell.SitePostsPage.ActiveStackPage = null;
        shell.SitePostsPage.IsStackNavigating = false;
        shell.ActivePage = shell.Workspace;
        shell.PublishPage.EditorMode = MarkdownEditorMode.Split;
        var localBrowser = await WaitForPreviewBrowserAsync();
        await WaitUntilAsync(async () => {
            try { return await localBrowser.InvokeScript("document.querySelector('h1')?.textContent === '分类选择验证'") == "true"; }
            catch (InvalidOperationException) { return false; }
        }, "Shared preview regressed the local article editor", 10000);
        shell.PublishPage.EditorMode = MarkdownEditorMode.Source;
    }

    private async Task CheckCategoryPicker(Button button, Category parent, Category child, Action<Category> check, string name, bool showManagementActions = false) {
        var flyout = (Flyout)button.Flyout!;
        flyout.ShowAt(button);
        await Task.Delay(150);
        var picker = (CategoryPicker)flyout.Content!;
        if (picker.ShowManagementActions != showManagementActions) throw new Exception("Picker management actions have the wrong visibility");
        picker.FindControl<TextBox>("CategorySearch")!.Text = child.DisplayName;
        await Task.Delay(150);
        var tree = picker.FindControl<TreeView>("CategoryTree")!;
        var buttons = tree.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("CategoryPickerItem")).ToArray();
        var parentButton = buttons.First(b => b.DataContext is Category c && c.Id == parent.Id);
        if (ReferenceEquals(parentButton.DataContext, parent)) throw new Exception("Search did not retain filtered ancestor branch");
        parentButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(parent); // Searching creates ancestor copies; selection must resolve the original model.
        buttons.First(b => b.DataContext is Category c && c.Id == child.Id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(child);
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)picker.Bounds.Width, (int)picker.Bounds.Height));
        bitmap.Render(picker);
        bitmap.Save(Path.Combine(output, name + ".png"), PngBitmapEncoderOptions.Default);
        flyout.Hide();
        await Task.Delay(100);
        if (!button.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == $"{parent.DisplayName} / {child.DisplayName}"))
            throw new Exception($"{name} did not show the category path");
        flyout.ShowAt(button);
        await Task.Delay(200);
        var branch = tree.ContainerFromItem(parent) as TreeViewItem;
        var panel = picker.FindAncestorOfType<FlyoutPresenter>()!;
        using var panelBitmap = new RenderTargetBitmap(new PixelSize((int)panel.Bounds.Width, (int)panel.Bounds.Height));
        panelBitmap.Render(panel);
        panelBitmap.Save(Path.Combine(output, name + "-open.png"), PngBitmapEncoderOptions.Default);
        var row = branch?.ContainerFromItem(child) as TreeViewItem;
        var choice = row?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("CategoryPickerItem"));
        if (branch?.IsExpanded != true || row?.IsSelected != true || choice == null ||
            choice.TranslatePoint(default, tree) is not { } point || point.Y < 0 || point.Y + choice.Bounds.Height > tree.Bounds.Height + 1)
            throw new Exception($"{name} expanded={branch?.IsExpanded}, selected={row?.IsSelected}, position={row?.TranslatePoint(default, tree)}, bounds={tree.Bounds}, search={picker.CategorySearchText}");
        flyout.Hide();
        await Task.Delay(100);
    }

    private async Task CheckSiteLayout(string name) {
        foreach (var width in new[] { 1280, 800 }) {
            window.Width = width;
            await Task.Delay(150);
            var controls = window.GetVisualDescendants().OfType<ScrollViewer>().Where(s => s.IsEffectivelyVisible);
            if (controls.Any(s => s.Extent.Width > s.Viewport.Width + 1))
                throw new Exception($"{name} overflows horizontally at {width}px");
            Capture(window, Path.Combine(output, $"{name}-{width}.png"));
        }
        shell.PreviewTheme(ThemeMode.Dark);
        await Task.Delay(150);
        if (window.ActualThemeVariant != ThemeVariant.Dark) throw new Exception("Dark theme was not applied");
        Capture(window, Path.Combine(output, $"{name}-dark.png"));
        shell.PreviewTheme(ThemeMode.Light);
        window.Width = 1280;
        await Task.Delay(100);
    }
}
