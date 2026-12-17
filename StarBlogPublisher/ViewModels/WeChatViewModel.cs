using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentIcons.Common;
using StarBlogPublisher.Models;
using StarBlogPublisher.Services;
using StarBlogPublisher.Services.Application;
using StarBlogPublisher.Utils;

namespace StarBlogPublisher.ViewModels;

public partial class WeChatViewModel : PageViewModelBase {
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly WeChatFormattingService _formattingService = new();
    private readonly WeChatDraftPublishApplicationService _publishService;
    private readonly WeChatCoverImageService _coverImageService;
    private PublishViewModel? _coverOwner;
    private CoverCropSet? _coverCrops;
    private int _coverLoadVersion;
    private CoverDocument? _boundApplied;
    private void OnOwnerCoverChanged() {
        if (_coverOwner is not { } owner) return;
        if (owner.CoverSession.IsClosed) { ++_coverLoadVersion; CoverPath = ""; _coverCrops = null; DisposeStackPage(); ActiveStackPage = null; IsStackNavigating = false; return; }
        if (_boundApplied != owner.CoverSession.State?.Applied) {
            _boundApplied = owner.CoverSession.State?.Applied;
            if (_boundApplied == null) { ++_coverLoadVersion; CoverPath = ""; _coverCrops = null; }
            else _ = LoadAppliedCoverAsync(owner);
        }
    }
    private string _markdown = string.Empty;
    private string _sourceFilePath = string.Empty;
    private string _previewPath = string.Empty;
    private bool _suppressTitleCustomization;
    private bool _titleCustomized;
    private bool _loadingAccounts;

    public WeChatViewModel(IHttpClientFactory httpClientFactory) : base("公众号排版", Icon.Mail) {
        _httpClientFactory = httpClientFactory;
        _publishService = new WeChatDraftPublishApplicationService(httpClientFactory);
        _coverImageService = new WeChatCoverImageService(httpClientFactory);
        Themes = new ObservableCollection<WeChatTheme>(WeChatFormattingService.Themes);
        SelectedTheme = WeChatThemeCatalog.Resolve(AppSettings.Instance.WeChatDefaultTheme);
        LoadWeChatAccounts();
        SelectedCoverSource = CoverSources.First(source => source.Id == "random");
        SelectedCoverSize = CoverSizes[0];
        SelectedRandomCoverProvider = RandomCoverProviders[0];
    }

    public ObservableCollection<WeChatTheme> Themes { get; }
    public ObservableCollection<WeChatAccountProfile> WeChatAccounts { get; } = new();
    public ObservableCollection<CoverSourceOption> CoverSources { get; } = [
        new("local", "本地图片"),
        new("url", "在线 URL"),
        new("random", "随机图片")
    ];
    public ObservableCollection<CoverSizePreset> CoverSizes { get; } = [
        new("headline", "头条封面", 900, 383, "900 × 383 · 2.35:1"),
        new("secondary", "次条封面", 500, 500, "500 × 500 · 1:1")
    ];
    public ObservableCollection<StackBreadcrumb> Breadcrumbs { get; } = new();
    public ObservableCollection<RandomCoverProvider> RandomCoverProviders { get; } = new(RandomCoverCatalog.All);

    [ObservableProperty] private WeChatTheme? _selectedTheme;
    [ObservableProperty] private bool _convertExternalLinksToReferences = true;
    [ObservableProperty] private bool _insertAccountChrome = true;
    [ObservableProperty] private WeChatAccountProfile? _selectedWeChatAccount;
    [ObservableProperty] private string _articleTitle = string.Empty;
    [ObservableProperty] private string _author = string.Empty;
    /// <summary>WeChat draft digest/description, separate from StarBlog article summary (max 120).</summary>
    [ObservableProperty] private string _digest = string.Empty;
    [ObservableProperty] private string _contentSourceUrl = string.Empty;
    [ObservableProperty] private bool _openComment = true;
    [ObservableProperty] private bool _fansOnlyComment;
    [ObservableProperty] private int _coverPixelWidth;
    [ObservableProperty] private int _coverPixelHeight;
    [ObservableProperty] private string _formattedHtml = string.Empty;
    [ObservableProperty] private string _coverPath = string.Empty;
    [ObservableProperty] private Bitmap? _coverPreview;
    [ObservableProperty] private string _coverUrl = string.Empty;
    [ObservableProperty] private string _coverSourceDescription = "尚未选择封面图";
    [ObservableProperty] private CoverSourceOption? _selectedCoverSource;
    [ObservableProperty] private CoverSizePreset? _selectedCoverSize;
    [ObservableProperty] private RandomCoverProvider? _selectedRandomCoverProvider;
    [ObservableProperty] private bool _isPreparingCover;
    [ObservableProperty] private Uri? _previewUri;
    [ObservableProperty] private string _draftMediaId = string.Empty;
    [ObservableProperty] private string _statusMessage = "请先在「发布」页加载 Markdown 文件";
    [ObservableProperty] private StatusBarTone _statusTone;
    [ObservableProperty] private string _markdownSourceMessage = string.Empty;
    [ObservableProperty] private bool _isPublishing;
    [ObservableProperty] private int _wordCount;
    [ObservableProperty] private bool _hasArticle;
    [ObservableProperty] private bool _isInspectorOpen = true;
    [ObservableProperty] private bool _isThemeSectionExpanded = true;
    [ObservableProperty] private bool _isBasicSectionExpanded = true;
    [ObservableProperty] private bool _isCoverSectionExpanded = true;
    [ObservableProperty] private bool _isSourceSectionExpanded;
    [ObservableProperty] private bool _isHtmlSectionExpanded;
    [ObservableProperty] private object? _activeStackPage;
    [ObservableProperty] private bool _isStackNavigating;

    public bool HasDraftMediaId => !string.IsNullOrWhiteSpace(DraftMediaId);
    public bool IsStatusSuccess => StatusTone == StatusBarTone.Success;
    public bool IsStatusError => StatusTone == StatusBarTone.Error;
    public bool IsStatusWarning => StatusTone == StatusBarTone.Warning;
    public bool HasStatusIcon => StatusTone != StatusBarTone.Neutral;
    public bool HasWeChatAccounts => WeChatAccounts.Count > 0;
    public bool HasFormattedHtml => !string.IsNullOrWhiteSpace(FormattedHtml);
    public bool HasCover => !string.IsNullOrWhiteSpace(CoverPath);
    public int TitleMaxLength => WeChatDraftPublishApplicationService.MaxTitleLength;
    public string TitleCounterText => FormattableString.Invariant($"{WeChatTextLength.GetLength(ArticleTitle):0.#}/{TitleMaxLength}");
    public int AuthorMaxLength => WeChatDraftPublishApplicationService.MaxAuthorLength;
    public string AuthorCounterText => $"{Author?.Length ?? 0}/{AuthorMaxLength}";
    public int ContentSourceUrlMaxLength => WeChatDraftPublishApplicationService.MaxContentSourceUrlBytes;
    public string CoverCropDetail {
        get {
            if (CoverPixelWidth <= 0 || CoverPixelHeight <= 0) {
                return "保留原图比例上传。头条 2.35:1 和次条 1:1 都按居中区域裁剪，上方切换只改变预览。";
            }

            return string.Join(Environment.NewLine, (_coverCrops == null ? WeChatCoverCrops.Center(CoverPixelWidth, CoverPixelHeight) : WeChatCoverCrops.From(_coverCrops, CoverPixelWidth, CoverPixelHeight))
                .Select(crop => $"{crop.Label}  {crop.Region}"));
        }
    }
    public int DigestMaxLength => WeChatDraftPublishApplicationService.MaxDigestLength;
    public decimal DigestRemainingLength => Math.Max(0m, DigestMaxLength - WeChatTextLength.GetLength(Digest));
    public string DigestCounterText => FormattableString.Invariant($"{WeChatTextLength.GetLength(Digest):0.#}/{DigestMaxLength}");
    public bool IsLocalCoverSource => SelectedCoverSource?.Id == "local";
    public bool IsUrlCoverSource => SelectedCoverSource?.Id == "url";
    public bool IsRandomCoverSource => SelectedCoverSource?.Id == "random";
    public bool IsHeadlineCoverSize => SelectedCoverSize?.Id == "headline";
    public bool IsSecondaryCoverSize => SelectedCoverSize?.Id == "secondary";
    public double CoverPreviewHeight => SelectedCoverSize == null
        ? 122
        : Math.Clamp(288d * SelectedCoverSize.Height / SelectedCoverSize.Width, 96, 192);
    public double InspectorPaneWidth => IsInspectorOpen ? 320 : 48;

    public void SyncFrom(PublishViewModel publish) {
        LoadWeChatAccounts();
        if (_coverOwner != publish) { DisposeStackPage(); ActiveStackPage = null; IsStackNavigating = false; }
        if (_coverOwner != null) _coverOwner.CoverSession.Changed -= OnOwnerCoverChanged;
        _coverOwner = publish; _coverOwner.CoverSession.Changed += OnOwnerCoverChanged;
        _boundApplied = publish.CoverSession.State?.Applied;
        CoverPath = ""; _coverCrops = null;
        _ = LoadAppliedCoverAsync(publish);
        if (!publish.HasLoadedArticle || string.IsNullOrWhiteSpace(publish.CurrentFilePath) ||
            string.IsNullOrWhiteSpace(publish.ArticleContent)) {
            HasArticle = false;
            PreviewUri = null;
            ContentSourceUrl = string.Empty;
            SetStatus("请先在「发布」页加载 Markdown 文件");
            return;
        }

        var publishedToStarBlog = publish.LastPublishResult?.Success == true;

        _markdown = publish.ArticleContent;
        _sourceFilePath = publish.CurrentFilePath;
        Digest = WeChatDraftPublishApplicationService.TruncateDigest(publish.ArticleDescription);
        ContentSourceUrl = WeChatDraftPublishApplicationService.PublishedContentSourceUrl(publish.LastPublishResult) ?? string.Empty;
        _titleCustomized = false;
        ApplySyncedTitle(publish.ArticleTitle);
        MarkdownSourceMessage = publishedToStarBlog
            ? "当前使用本地 Markdown 原文（含本地图片路径）。StarBlog 发布后的图片 URL 只出现在发布结果里；上传草稿时仍从本地转存到微信 CDN。"
            : "当前使用本地 Markdown；文章尚未在 StarBlog 发布，正文图片会在上传草稿时直接转存到微信 CDN。";
        HasArticle = true;
        GenerateFormat();
    }

    partial void OnSelectedThemeChanged(WeChatTheme? value) {
        if (value != null && HasArticle) GenerateFormat();
    }

    partial void OnConvertExternalLinksToReferencesChanged(bool value) {
        if (HasArticle) GenerateFormat();
    }

    partial void OnInsertAccountChromeChanged(bool value) {
        if (HasArticle) GenerateFormat();
    }

    partial void OnSelectedWeChatAccountChanged(WeChatAccountProfile? value) {
        ApplySyncedAuthor(value?.Author ?? string.Empty);
        if (value != null) {
            var settings = AppSettings.Instance;
            if (settings.CurrentWeChatAccountId != value.Id) {
                settings.CurrentWeChatAccountId = value.Id;
                settings.Save();
            }
        }

        if (!_loadingAccounts && HasArticle) GenerateFormat();
    }

    partial void OnArticleTitleChanged(string value) {
        if (WeChatTextLength.GetLength(value) > TitleMaxLength) {
            ArticleTitle = WeChatDraftPublishApplicationService.TruncateTitle(value);
            return;
        }

        if (!_suppressTitleCustomization) _titleCustomized = true;
        OnPropertyChanged(nameof(TitleCounterText));
    }

    partial void OnAuthorChanged(string value) {
        if (value.Length > AuthorMaxLength) {
            Author = WeChatDraftPublishApplicationService.TruncateAuthor(value);
            return;
        }

        OnPropertyChanged(nameof(AuthorCounterText));
    }

    partial void OnOpenCommentChanged(bool value) {
        if (!value) FansOnlyComment = false;
    }

    partial void OnCoverPixelWidthChanged(int value) => OnPropertyChanged(nameof(CoverCropDetail));

    partial void OnCoverPixelHeightChanged(int value) => OnPropertyChanged(nameof(CoverCropDetail));

    partial void OnDigestChanged(string value) {
        if (WeChatTextLength.GetLength(value) > DigestMaxLength) {
            Digest = WeChatDraftPublishApplicationService.TruncateDigest(value);
            return;
        }

        OnPropertyChanged(nameof(DigestRemainingLength));
        OnPropertyChanged(nameof(DigestCounterText));
    }

    partial void OnDraftMediaIdChanged(string value) {
        OnPropertyChanged(nameof(HasDraftMediaId));
    }

    partial void OnStatusToneChanged(StatusBarTone value) {
        OnPropertyChanged(nameof(IsStatusSuccess));
        OnPropertyChanged(nameof(IsStatusError));
        OnPropertyChanged(nameof(IsStatusWarning));
        OnPropertyChanged(nameof(HasStatusIcon));
    }

    private void SetStatus(string message, StatusBarTone tone = StatusBarTone.Neutral) {
        StatusTone = tone;
        StatusMessage = message;
    }

    partial void OnFormattedHtmlChanged(string value) {
        OnPropertyChanged(nameof(HasFormattedHtml));
    }

    partial void OnCoverPathChanged(string value) {
        OnPropertyChanged(nameof(HasCover));
        CoverPreview?.Dispose();
        CoverPreview = null;
        if (string.IsNullOrWhiteSpace(value) || !File.Exists(value)) {
            CoverPixelWidth = 0;
            CoverPixelHeight = 0;
            return;
        }

        try {
            var frame = IsSecondaryCoverSize ? CoverPreviewFrame.Secondary : CoverPreviewFrame.Headline;
            CoverPreview = new Bitmap(new MemoryStream(new CoverComposer().CreatePreviewPng(value, frame, _coverCrops)));
        }
        catch (Exception ex) {
            SetStatus($"无法加载封面预览: {ex.Message}", StatusBarTone.Warning);
        }
    }

    partial void OnSelectedCoverSourceChanged(CoverSourceOption? value) {
        OnPropertyChanged(nameof(IsLocalCoverSource));
        OnPropertyChanged(nameof(IsUrlCoverSource));
        OnPropertyChanged(nameof(IsRandomCoverSource));
    }

    partial void OnSelectedCoverSizeChanged(CoverSizePreset? value) {
        OnCoverPathChanged(CoverPath);
        OnPropertyChanged(nameof(CoverPreviewHeight));
        OnPropertyChanged(nameof(IsHeadlineCoverSize));
        OnPropertyChanged(nameof(IsSecondaryCoverSize));
    }

    partial void OnIsInspectorOpenChanged(bool value) {
        OnPropertyChanged(nameof(InspectorPaneWidth));
    }

    [RelayCommand]
    private void ToggleInspector() => IsInspectorOpen = !IsInspectorOpen;

    private async Task LoadAppliedCoverAsync(PublishViewModel owner) {
        var version = ++_coverLoadVersion;
        try {
            var prepared = await owner.CoverSession.PrepareAppliedAsync();
            if (version == _coverLoadVersion && _coverOwner == owner && !owner.CoverSession.IsClosed && prepared is { } cover)
                UsePreparedCover(cover, "文章已应用封面");
        } catch (Exception ex) { if (version == _coverLoadVersion) SetStatus("封面加载失败：" + ex.Message, StatusBarTone.Warning); }
    }
    [RelayCommand] private void ShowCoverStudio() {
        var owner = _coverOwner;
        var page = new CoverStudioViewModel(_httpClientFactory, ArticleTitle, cover => {
            if (_coverOwner == owner && (owner == null || !owner.CoverSession.IsClosed)) { ++_coverLoadVersion; UsePreparedCover(cover, "文章已应用封面"); }
        }, ArticleImageCatalog.FromHtml(FormattedHtml, owner?.ArticleSourcePath ?? _sourceFilePath),
            owner?.CoverSession, owner == null ? null : () => owner.SaveDocumentAsync(),
            () => ArticleTitle, owner == null ? null : () => owner.ArticleDescription,
            owner == null ? null : () => owner.ArticleContent);
        OpenStackPage(page, page.Title);
    }
    public void OpenStackPage(object page, string title) {
        DisposeStackPage();
        ActiveStackPage = page;
        IsStackNavigating = true;
        Breadcrumbs.Clear();
        Breadcrumbs.Add(new StackBreadcrumb { Title = Title, Target = null });
        Breadcrumbs.Add(new StackBreadcrumb { Title = title, Target = page });
    }

    public void NavigateBreadcrumbAt(int index) {
        if (index < 0 || Breadcrumbs.Count == 0) return;

        if (index == 0) {
            DisposeStackPage();
            ActiveStackPage = null;
            IsStackNavigating = false;
            Breadcrumbs.Clear();
            return;
        }

        if (index >= Breadcrumbs.Count) return;

        while (Breadcrumbs.Count > index + 1) {
            Breadcrumbs.RemoveAt(Breadcrumbs.Count - 1);
        }

        ActiveStackPage = Breadcrumbs[index].Target;
        IsStackNavigating = ActiveStackPage != null;
    }

    public void UsePreparedCover(PreparedWeChatCover prepared, string sourceDescription) {
        _coverCrops = prepared.Crops;
        CoverPath = prepared.Path;
        CoverPixelWidth = prepared.Width;
        CoverPixelHeight = prepared.Height;
        CoverSourceDescription = sourceDescription;
        OnPropertyChanged(nameof(CoverCropDetail));
        SetStatus("已使用文章封面，将按预览裁切上传");
    }

    private void DisposeStackPage() {
        if (ActiveStackPage is IDisposable disposable) disposable.Dispose();
    }

    [RelayCommand]
    private void SetCoverSource(string sourceId) {
        SelectedCoverSource = CoverSources.FirstOrDefault(source => source.Id == sourceId) ?? SelectedCoverSource;
    }

    [RelayCommand]
    private void SetCoverSize(string sizeId) {
        SelectedCoverSize = CoverSizes.FirstOrDefault(size => size.Id == sizeId) ?? SelectedCoverSize;
    }

    [RelayCommand]
    private void GenerateFormat() {
        if (!HasArticle || SelectedTheme == null) return;

        try {
            var account = InsertAccountChrome ? SelectedWeChatAccount : null;
            var result = _formattingService.Format(
                _markdown,
                ArticleTitle,
                SelectedTheme.Id,
                ConvertExternalLinksToReferences,
                account?.HeaderHtml,
                account?.FooterHtml);
            if (!_titleCustomized) ApplySyncedTitle(result.Title);
            WordCount = result.WordCount;
            FormattedHtml = result.Html;
            RefreshPreview();
            AppSettings.Instance.WeChatDefaultTheme = SelectedTheme.Id;
            SetStatus($"已按“{SelectedTheme.Name}”生成排版（约 {WordCount} 字）{ChromeStatus(account)}");
        }
        catch (Exception ex) {
            SetStatus($"排版失败: {ex.Message}", StatusBarTone.Error);
            GuiHost.ToastError("排版失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task SelectCover() {
        var topLevel = GuiHost.GetTopLevel();
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "选择公众号封面图",
            AllowMultiple = false,
            FileTypeFilter = [
                new FilePickerFileType("图片") { Patterns = ["*.jpg", "*.jpeg", "*.png"] }
            ]
        });
        if (files.Count == 0) return;

        SelectedCoverSource = CoverSources[0];
        var filePath = files[0].Path.LocalPath;
        await PrepareCoverAsync(
            () => _coverImageService.PrepareLocalAsync(filePath),
            $"本地图片 · {files[0].Name}");
    }

    [RelayCommand]
    private async Task UseCoverUrl() {
        if (!Uri.TryCreate(CoverUrl?.Trim(), UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))) {
            SetStatus("请输入有效的 HTTP 或 HTTPS 图片 URL", StatusBarTone.Warning);
            return;
        }

        SelectedCoverSource = CoverSources[1];
        await PrepareCoverAsync(
            () => _coverImageService.DownloadAndPrepareAsync(uri),
            $"在线图片 · {uri.Host}");
    }

    [RelayCommand]
    private async Task PickRandomCover() {
        var provider = SelectedRandomCoverProvider;
        if (provider == null) return;

        SelectedCoverSource = CoverSources[2];
        await PrepareCoverAsync(
            async () => await _coverImageService.DownloadAndPrepareAsync(await provider.ResolveUriAsync(
                WeChatCoverImageService.RandomSourceWidth, WeChatCoverImageService.RandomSourceHeight,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())),
            $"随机图片 · {provider.Name}");
    }

    [RelayCommand]
    private async Task CopyHtml() {
        if (string.IsNullOrWhiteSpace(FormattedHtml)) {
            SetStatus("没有可复制的排版内容", StatusBarTone.Warning);
            return;
        }

        var clipboard = GuiHost.GetTopLevel()?.Clipboard;
        if (clipboard == null) {
            SetStatus("无法访问系统剪贴板", StatusBarTone.Warning);
            return;
        }

        var item = new DataTransferItem();
        item.SetText(ToPlainText(FormattedHtml));
        item.Set(DataFormat.CreateBytesPlatformFormat("HTML Format"), Encoding.UTF8.GetBytes(CreateCfHtml(FormattedHtml)));

        var dataTransfer = new DataTransfer();
        dataTransfer.Add(item);
        await clipboard.SetDataAsync(dataTransfer);
        SetStatus("排版已作为富文本复制，可直接粘贴到公众号正文", StatusBarTone.Success);
        GuiHost.ToastSuccess("已复制", "可直接粘贴到公众号正文");
    }

    [RelayCommand]
    private async Task CopyDraftMediaId() => await CopyToClipboardAsync(DraftMediaId, "草稿 MediaId 已复制到剪贴板");

    [RelayCommand]
    private void OpenPreview() {
        if (!HasFormattedHtml) {
            SetStatus("没有可预览的排版内容", StatusBarTone.Warning);
            return;
        }

        try {
            RefreshPreview();
            if (string.IsNullOrWhiteSpace(_previewPath)) return;

            Process.Start(new ProcessStartInfo(_previewPath) { UseShellExecute = true });
            SetStatus("已在浏览器中打开排版预览", StatusBarTone.Success);
        }
        catch (Exception ex) {
            SetStatus($"打开预览失败: {ex.Message}", StatusBarTone.Error);
            GuiHost.ToastError("打开预览失败", ex.Message);
        }
    }

    [RelayCommand]
    private async Task UploadDraft() {
        if (_coverOwner?.CoverSession.IsClosed == true) { SetStatus("所属文章已关闭，请重新选择文章", StatusBarTone.Warning); return; }
        if (IsPublishing) return;
        if (string.IsNullOrWhiteSpace(FormattedHtml)) {
            SetStatus("请先生成排版内容", StatusBarTone.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(ArticleTitle)) {
            SetStatus("请填写公众号标题", StatusBarTone.Warning);
            return;
        }

        if (!WeChatDraftPublishApplicationService.TryNormalizeContentSourceUrl(ContentSourceUrl, out var contentSourceUrl, out var sourceUrlError)) {
            SetStatus(sourceUrlError ?? "阅读原文链接无效", StatusBarTone.Warning);
            return;
        }

        var currentTheme = SelectedTheme;
        if (currentTheme == null) return;
        var account = SelectedWeChatAccount;
        if (account == null) {
            SetStatus("请先在设置中添加并选择公众号账号", StatusBarTone.Warning);
            return;
        }

        IsPublishing = true;
        DraftMediaId = string.Empty;
        try {
            var formatResult = new WeChatFormatResult {
                Html = FormattedHtml,
                Title = ArticleTitle,
                WordCount = WordCount,
                Theme = currentTheme
            };
            var sourceDirectory = Path.GetDirectoryName(_sourceFilePath) ?? Environment.CurrentDirectory;
            var result = await _publishService.PublishAsync(
                account,
                formatResult,
                sourceDirectory,
                WeChatDraftPublishApplicationService.TruncateDigest(Digest),
                CoverPath,
                (progress, message) => SetStatus($"{progress}% · {message}"),
                new WeChatDraftMetadata {
                    Author = Author,
                    ContentSourceUrl = contentSourceUrl,
                    OpenComment = OpenComment,
                    FansOnlyComment = FansOnlyComment,
                    CoverWidth = CoverPixelWidth,
                    CoverHeight = CoverPixelHeight,
                    CoverCrops = _coverCrops
                });
            if (result.Success) {
                DraftMediaId = result.DraftMediaId ?? string.Empty;
                FormattedHtml = result.FormattedHtml ?? FormattedHtml;
                RefreshPreview();
                SetStatus("草稿已创建并通过校验，可在公众号后台的内容管理 → 草稿箱查看", StatusBarTone.Success);
                GuiHost.ToastSuccess("草稿已创建", "可在公众号后台草稿箱查看", notifyWhenBackgrounded: true);
            }
            else {
                SetStatus(result.ErrorMessage ?? "创建公众号草稿失败", StatusBarTone.Error);
                GuiHost.ToastError("创建草稿失败", result.ErrorMessage ?? "创建公众号草稿失败", notifyWhenBackgrounded: true);
            }
        }
        finally {
            IsPublishing = false;
        }
    }

    private async Task CopyToClipboardAsync(string content, string successMessage) {
        if (string.IsNullOrWhiteSpace(content)) {
            SetStatus("没有可复制的内容", StatusBarTone.Warning);
            return;
        }

        var clipboard = GuiHost.GetTopLevel()?.Clipboard;
        if (clipboard == null) {
            SetStatus("无法访问系统剪贴板", StatusBarTone.Warning);
            return;
        }

        await clipboard.SetTextAsync(content);
        SetStatus(successMessage, StatusBarTone.Success);
        GuiHost.ToastSuccess("已复制", successMessage);
    }

    private void ApplySyncedTitle(string title) {
        _suppressTitleCustomization = true;
        ArticleTitle = title;
        _suppressTitleCustomization = false;
    }

    private void ApplySyncedAuthor(string author) => Author = author ?? string.Empty;

    private void LoadWeChatAccounts() {
        var settings = AppSettings.Instance;
        _loadingAccounts = true;
        try {
            WeChatAccounts.Clear();
            foreach (var account in settings.WeChatAccounts) {
                WeChatAccounts.Add(account.Clone());
            }

            SelectedWeChatAccount = WeChatAccounts.FirstOrDefault(account => account.Id == settings.CurrentWeChatAccountId)
                ?? WeChatAccounts.FirstOrDefault();
            OnPropertyChanged(nameof(HasWeChatAccounts));
        }
        finally {
            _loadingAccounts = false;
        }
    }

    private static string ChromeStatus(WeChatAccountProfile? account) {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(account?.HeaderHtml)) parts.Add("开头");
        if (!string.IsNullOrWhiteSpace(account?.FooterHtml)) parts.Add("文末");
        return parts.Count == 0 ? "" : "，已插入" + string.Join("和", parts);
    }

    private async Task PrepareCoverAsync(Func<Task<PreparedWeChatCover>> prepare, string sourceDescription) {
        if (IsPreparingCover) return;

        IsPreparingCover = true;
        var owner = _coverOwner;
        var version = ++_coverLoadVersion;
        try {
            SetStatus("正在准备公众号封面图…");
            var prepared = await prepare();
            if (owner != _coverOwner || version != _coverLoadVersion) return;
            _coverCrops = prepared.Crops;
            CoverPath = prepared.Path;
            CoverPixelWidth = prepared.Width;
            CoverPixelHeight = prepared.Height;
            CoverSourceDescription = $"{sourceDescription} · {prepared.Width} × {prepared.Height}";
            SetStatus("封面图已准备，将按头条和次条居中裁剪上传");
        }
        catch (Exception ex) {
            SetStatus($"准备封面图失败: {ex.Message}", StatusBarTone.Error);
            GuiHost.ToastError("准备封面图失败", ex.Message);
        }
        finally {
            IsPreparingCover = false;
        }
    }

    /// <summary>
    /// Creates a local document for the embedded WebView. The canvas and frame styles
    /// belong only to the desktop preview; the generated fragment itself is unchanged
    /// for clipboard and draft upload operations.
    /// </summary>
    private void RefreshPreview() {
        if (!HasFormattedHtml) {
            PreviewUri = null;
            _previewPath = string.Empty;
            return;
        }

        try {
            var previewDirectory = Path.Combine(Path.GetTempPath(), "StarBlogPublisher", "wechat-preview");
            Directory.CreateDirectory(previewDirectory);
            _previewPath = Path.Combine(previewDirectory, "index.html");

            var sourceDirectory = string.IsNullOrWhiteSpace(_sourceFilePath)
                ? null
                : Path.GetDirectoryName(_sourceFilePath);
            var baseHref = string.IsNullOrWhiteSpace(sourceDirectory)
                ? string.Empty
                : new Uri(Path.EndsInDirectorySeparator(sourceDirectory)
                    ? sourceDirectory
                    : sourceDirectory + Path.DirectorySeparatorChar).AbsoluteUri;

            var previewBody = WeChatChromeHtml.ToPreviewHtml(FormattedHtml);
            var page = $$"""
                <!doctype html>
                <html lang="zh-CN">
                <head>
                  <meta charset="utf-8">
                  <meta name="viewport" content="width=device-width, initial-scale=1">
                  <base href="{{WebUtility.HtmlEncode(baseHref)}}">
                  <title>{{WebUtility.HtmlEncode(ArticleTitle)}}</title>
                  <style>
                    * { box-sizing: border-box; }
                    html, body { min-height: 100%; }
                    body { margin: 0; padding: 32px 20px 48px; background: #f3f3f3; }
                    .wechat-preview-frame { width: min(100%, 677px); min-height: 100%; margin: 0 auto; background: #fff; box-shadow: 0 2px 10px rgba(0, 0, 0, .08); }
                    @media (max-width: 720px) { body { padding: 0; background: #fff; } .wechat-preview-frame { width: 100%; box-shadow: none; } }
                  </style>
                </head>
                <body><main class="wechat-preview-frame">{{previewBody}}</main></body>
                </html>
                """;

            File.WriteAllText(_previewPath, page, Encoding.UTF8);
            PreviewUri = new Uri($"{new Uri(_previewPath).AbsoluteUri}?v={DateTime.UtcNow.Ticks}");
        }
        catch (Exception ex) {
            PreviewUri = null;
            _previewPath = string.Empty;
            SetStatus($"预览生成失败: {ex.Message}", StatusBarTone.Warning);
        }
    }

    private static string CreateCfHtml(string htmlFragment) {
        const string startFragmentMarker = "<!--StartFragment-->";
        const string endFragmentMarker = "<!--EndFragment-->";
        const string headerTemplate =
            "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";

        var htmlDocument = "<!DOCTYPE html><html><head><meta charset=\"utf-8\"></head><body>"
                           + startFragmentMarker + htmlFragment + endFragmentMarker + "</body></html>";
        var provisionalHeader = string.Format(headerTemplate, 0, 0, 0, 0);
        var startHtml = Encoding.UTF8.GetByteCount(provisionalHeader);
        var endHtml = startHtml + Encoding.UTF8.GetByteCount(htmlDocument);
        var startFragment = startHtml + Encoding.UTF8.GetByteCount(
            htmlDocument[..(htmlDocument.IndexOf(startFragmentMarker, StringComparison.Ordinal) + startFragmentMarker.Length)]);
        var endFragment = startHtml + Encoding.UTF8.GetByteCount(
            htmlDocument[..htmlDocument.IndexOf(endFragmentMarker, StringComparison.Ordinal)]);

        return string.Format(headerTemplate, startHtml, endHtml, startFragment, endFragment) + htmlDocument;
    }

    private static string ToPlainText(string html) {
        var withLineBreaks = Regex.Replace(
            html,
            @"<(?:br\s*/?|/p|/h[1-6]|/li|/blockquote|/section)>|</(?:div|tr|table)>",
            "\n",
            RegexOptions.IgnoreCase);
        var withoutTags = Regex.Replace(withLineBreaks, @"<[^>]+>", string.Empty);
        return WebUtility.HtmlDecode(withoutTags).Trim();
    }
}

public sealed record CoverSourceOption(string Id, string Name);

public sealed record CoverSizePreset(string Id, string Name, int Width, int Height, string Hint);

public sealed record RandomCoverProvider(string Name, string UrlTemplate, bool UsesStarBlogApi = false) {
    public Uri CreateUri(int width, int height, long nonce) =>
        new(string.Format(UrlTemplate, width, height, nonce));

    public Task<Uri> ResolveUriAsync(int width, int height, long nonce,
        System.Threading.CancellationToken cancellationToken = default) => UsesStarBlogApi
        ? new SitePhotoApplicationService(ApiService.Instance).GetRandomImageUriAsync(cancellationToken)
        : Task.FromResult(CreateUri(width, height, nonce));
}

public static class RandomCoverCatalog {
    public static IReadOnlyList<RandomCoverProvider> All { get; } = [
        new("StarBlog 摄影", "", UsesStarBlogApi: true),
        new("Lorem Picsum", "https://picsum.photos/{0}/{1}.jpg?random={2}"),
        new("LoremFlickr", "https://loremflickr.com/{0}/{1}?random={2}")
    ];
}
