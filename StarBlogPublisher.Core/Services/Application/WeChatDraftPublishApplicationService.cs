using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using StarBlogPublisher.Models;
using StarBlogPublisher.Utils;

namespace StarBlogPublisher.Services.Application;

/// <summary>
/// 将微信公众号排版后的文章上传为草稿箱图文。
/// </summary>
public sealed class WeChatDraftPublishApplicationService {
    private const int MaxDownloadImageBytes = 20 * 1024 * 1024;
    private const int MaxCoverImageBytes = 2 * 1024 * 1024;
    /// <summary>WeChat draft title limit in weighted words.</summary>
    public const int MaxTitleLength = 64;
    /// <summary>WeChat draft author hard limit.</summary>
    public const int MaxAuthorLength = 16;
    /// <summary>WeChat draft digest (description) limit in weighted words.</summary>
    public const int MaxDigestLength = 120;
    /// <summary>WeChat draft content_source_url hard limit.</summary>
    public const int MaxContentSourceUrlBytes = 1024;
    private static readonly SemaphoreSlim TokenLock = new(1, 1);
    private static readonly ConcurrentDictionary<string, WeChatAccessToken> TokenCache = new(StringComparer.Ordinal);
    // WeChat draft/add expects raw UTF-8 in JSON. Default System.Text.Json emits \uXXXX for
    // non-ASCII; UnsafeRelaxedJsonEscaping keeps BMP Chinese but still encodes emoji and other
    // supplementary-plane characters as UTF-16 surrogate pairs (\uD83D\uDE02). WeChat stores
    // those escapes literally, so SerializeWeChatJson unescapes them after serialize.
    private static readonly WeChatDraftJsonContext WeChatJson = new(new JsonSerializerOptions {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    });
    private static readonly WeChatDraftJsonContext DraftJson = new(new JsonSerializerOptions {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    });
    private readonly AppSettings? _legacySettings;
    private readonly IHttpClientFactory _httpClientFactory;

    public WeChatDraftPublishApplicationService(IHttpClientFactory httpClientFactory) {
        _httpClientFactory = httpClientFactory;
    }

    public WeChatDraftPublishApplicationService(AppSettings settings, IHttpClientFactory httpClientFactory) : this(httpClientFactory) {
        _legacySettings = settings;
    }

    public Task<WeChatDraftPublishResult> PublishAsync(
        WeChatFormatResult formatResult,
        string sourceDirectory,
        string summary,
        string? coverPath,
        Action<int, string>? onProgress = null,
        WeChatDraftMetadata? metadata = null) {
        if (_legacySettings == null) {
            throw new InvalidOperationException("A WeChat account must be selected before publishing.");
        }
        return PublishAsync(_legacySettings.CurrentWeChatAccount, formatResult, sourceDirectory, summary, coverPath, onProgress, metadata);
    }

    public async Task<WeChatDraftPublishResult> PublishAsync(
        WeChatAccountProfile account,
        WeChatFormatResult formatResult,
        string sourceDirectory,
        string summary,
        string? coverPath,
        Action<int, string>? onProgress = null,
        WeChatDraftMetadata? metadata = null) {
        try {
            if (metadata?.CoverCrops is { IsValid: false }) return WeChatDraftPublishResult.Fail("封面裁切参数无效");
            if (metadata?.CoverCrops != null && (metadata.CoverWidth < 1 || metadata.CoverHeight < 1))
                return WeChatDraftPublishResult.Fail("封面裁切需要有效的图片尺寸");
            if (string.IsNullOrWhiteSpace(account.AppId) || string.IsNullOrWhiteSpace(account.AppSecret)) {
                return WeChatDraftPublishResult.Fail("请先在设置中配置微信公众号 AppId 和 AppSecret");
            }

            if (!TryNormalizeContentSourceUrl(metadata?.ContentSourceUrl, out var contentSourceUrl, out var sourceUrlError)) {
                return WeChatDraftPublishResult.Fail(sourceUrlError!);
            }

            if (string.IsNullOrWhiteSpace(coverPath) || !File.Exists(coverPath)) {
                return WeChatDraftPublishResult.Fail("请先选择有效的公众号封面图");
            }

            onProgress?.Invoke(10, "正在获取微信公众号访问凭据...");
            var token = await GetAccessTokenAsync(account);

            onProgress?.Invoke(25, "正在上传正文图片...");
            var (html, imageUrls) = await UploadContentImagesAsync(account, formatResult.Html, sourceDirectory, token, onProgress);

            onProgress?.Invoke(75, "正在上传封面图...");
            var thumbMediaId = await UploadCoverAsync(account, coverPath, token);

            onProgress?.Invoke(88, "正在创建公众号草稿...");
            var openComment = metadata?.OpenComment ?? true;
            var draftMediaId = await CreateDraftAsync(
                account,
                token,
                formatResult.Title,
                html,
                thumbMediaId,
                metadata?.Author ?? account.Author,
                summary,
                contentSourceUrl,
                openComment,
                openComment && (metadata?.FansOnlyComment ?? false),
                metadata?.CoverWidth ?? 0,
                metadata?.CoverHeight ?? 0, metadata?.CoverCrops);

            onProgress?.Invoke(96, "正在校验公众号草稿...");
            await VerifyDraftAsync(account, token, draftMediaId);
            onProgress?.Invoke(100, "草稿已创建");

            return WeChatDraftPublishResult.Ok(draftMediaId, html, thumbMediaId, imageUrls);
        }
        catch (Exception ex) {
            return WeChatDraftPublishResult.Fail($"上传公众号草稿失败: {ex.Message}");
        }
    }

    private async Task<string> GetAccessTokenAsync(WeChatAccountProfile account) {
        var cacheKey = $"{WeChatHttpClientRegistration.GetApiBaseAddress(account)}:{account.AppId}:{account.AppSecret}:{account.ApiAuthorization}";
        if (TokenCache.TryGetValue(account.Id, out var cached) && cached.Key == cacheKey && cached.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) {
            return cached.Token;
        }

        await TokenLock.WaitAsync();
        try {
            if (TokenCache.TryGetValue(account.Id, out var refreshedCache) && refreshedCache.Key == cacheKey && refreshedCache.ExpiresAt > DateTimeOffset.UtcNow.AddMinutes(5)) {
                return refreshedCache.Token;
            }

            using var client = CreateApiClient(account);
            var url = "cgi-bin/token?grant_type=client_credential"
                + $"&appid={Uri.EscapeDataString(account.AppId)}"
                + $"&secret={Uri.EscapeDataString(account.AppSecret)}";
            using var response = await client.GetAsync(url);
            var document = await ReadResponseAsync(response);
            ThrowIfWeChatError(response, document, "获取 access token");

            var token = GetRequiredString(document, "access_token", "获取 access token");
            var expiresIn = document.RootElement.TryGetProperty("expires_in", out var expiresElement) && expiresElement.TryGetInt32(out var seconds)
                ? seconds
                : 7200;
            TokenCache[account.Id] = new WeChatAccessToken(cacheKey, token, DateTimeOffset.UtcNow.AddSeconds(expiresIn));
            return token;
        }
        finally {
            TokenLock.Release();
        }
    }

    private async Task<(string Html, IReadOnlyList<string> ImageUrls)> UploadContentImagesAsync(
        WeChatAccountProfile account,
        string html,
        string sourceDirectory,
        string token,
        Action<int, string>? onProgress) {
        var matches = Regex.Matches(html, @"<img\b(?<prefix>[^>]*?\bsrc\s*=\s*)(?<quote>[""'])(?<src>[^""']*)\k<quote>(?<suffix>[^>]*)>", RegexOptions.IgnoreCase);
        if (matches.Count == 0) return (html, Array.Empty<string>());

        var output = new StringBuilder();
        var urls = new List<string>();
        var cursor = 0;
        var completed = 0;
        foreach (Match match in matches) {
            output.Append(html, cursor, match.Index - cursor);
            var source = WebUtility.HtmlDecode(match.Groups["src"].Value);
            var replacement = match.Value;
            if (!source.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                && !source.Contains("mmbiz.qpic.cn", StringComparison.OrdinalIgnoreCase)
                && !WeChatChromeHtml.ContainsIndexInProfileCard(html, match.Index)) {
                string? temporaryPath = null;
                try {
                    var imagePath = source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || source.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        ? temporaryPath = await DownloadExternalImageAsync(source)
                        : ResolveLocalImagePath(sourceDirectory, source);
                    if (imagePath == null || !File.Exists(imagePath)) {
                        throw new InvalidOperationException($"找不到正文图片: {source}");
                    }

                    onProgress?.Invoke(25 + (int)(completed * 45.0 / matches.Count), $"正在处理正文图片 ({completed + 1}/{matches.Count})...");
                    var prepared = await WeChatContentImageService.PrepareAsync(imagePath);
                    var uploadedUrl = await UploadImageAsync(
                        account,
                        "cgi-bin/media/uploadimg",
                        token,
                        prepared.Bytes,
                        prepared.Extension,
                        "url",
                        "上传正文图片");
                    replacement = match.Value.Replace(match.Groups["src"].Value, WebUtility.HtmlEncode(uploadedUrl), StringComparison.Ordinal);
                    urls.Add(uploadedUrl);
                }
                finally {
                    if (temporaryPath != null) File.Delete(temporaryPath);
                }
            }

            completed++;
            onProgress?.Invoke(25 + (int)(completed * 45.0 / matches.Count), $"正在上传正文图片 ({completed}/{matches.Count})...");
            output.Append(replacement);
            cursor = match.Index + match.Length;
        }

        output.Append(html, cursor, html.Length - cursor);
        return (output.ToString(), urls);
    }

    private async Task<string> UploadCoverAsync(WeChatAccountProfile account, string coverPath, string token) {
        ValidateImage(coverPath, MaxCoverImageBytes, "封面图");
        // Permanent image material (not thumb): draft thumb_media_id accepts image media_id,
        // and type=image matches our 2 MB JPG/PNG cover prep path.
        return await UploadImageAsync(
            account,
            "cgi-bin/material/add_material?type=image",
            token,
            coverPath,
            "media_id",
            "上传封面图");
    }

    private async Task<string> UploadImageAsync(
        WeChatAccountProfile account,
        string endpoint,
        string token,
        string imagePath,
        string resultField,
        string action) {
        var fileBytes = await File.ReadAllBytesAsync(imagePath);
        return await UploadImageAsync(account, endpoint, token, fileBytes, Path.GetExtension(imagePath), resultField, action);
    }

    private async Task<string> UploadImageAsync(
        WeChatAccountProfile account,
        string endpoint,
        string token,
        byte[] fileBytes,
        string extension,
        string resultField,
        string action) {
        using var client = CreateApiClient(account);
        using var content = CreateWeChatMediaContent(fileBytes, extension);

        var separator = endpoint.Contains('?') ? "&" : "?";
        using var response = await client.PostAsync(
            $"{endpoint}{separator}access_token={Uri.EscapeDataString(token)}",
            content);
        var document = await ReadResponseAsync(response);
        ThrowIfWeChatError(response, document, action);
        return GetRequiredString(document, resultField, action);
    }

    /// <summary>
    /// Builds a curl-compatible multipart body. WeChat rejects .NET MultipartFormDataContent
    /// (unquoted disposition fields / filename*) with 41005 media data missing.
    /// </summary>
    internal static ByteArrayContent CreateWeChatMediaContent(byte[] fileBytes, string extension) {
        var boundary = "----StarBlogFormBoundary" + Guid.NewGuid().ToString("N");
        var normalizedExtension = NormalizeImageExtension(extension);
        var fileName = "media" + normalizedExtension;
        var mime = normalizedExtension == ".png" ? "image/png" : "image/jpeg";

        var header = $"--{boundary}\r\n" +
                     $"Content-Disposition: form-data; name=\"media\"; filename=\"{fileName}\"\r\n" +
                     $"Content-Type: {mime}\r\n\r\n";
        var footer = $"\r\n--{boundary}--\r\n";

        var headerBytes = Encoding.UTF8.GetBytes(header);
        var footerBytes = Encoding.UTF8.GetBytes(footer);
        var body = new byte[headerBytes.Length + fileBytes.Length + footerBytes.Length];
        Buffer.BlockCopy(headerBytes, 0, body, 0, headerBytes.Length);
        Buffer.BlockCopy(fileBytes, 0, body, headerBytes.Length, fileBytes.Length);
        Buffer.BlockCopy(footerBytes, 0, body, headerBytes.Length + fileBytes.Length, footerBytes.Length);

        var content = new ByteArrayContent(body);
        // Keep boundary unquoted; MediaTypeHeaderValue quoting can break WeChat parsers.
        content.Headers.TryAddWithoutValidation("Content-Type", $"multipart/form-data; boundary={boundary}");
        return content;
    }

    private static string NormalizeImageExtension(string extension) {
        var normalized = extension.ToLowerInvariant();
        return normalized is ".png" or ".jpg" or ".jpeg" ? (normalized == ".jpeg" ? ".jpg" : normalized) : ".jpg";
    }

    /// <summary>Truncates a draft title to WeChat's 64-word weighted limit.</summary>
    public static string TruncateTitle(string? title) => WeChatTextLength.Truncate(title, MaxTitleLength);

    /// <summary>Truncates a draft author to WeChat's 16-character limit.</summary>
    public static string TruncateAuthor(string? author) {
        if (string.IsNullOrEmpty(author)) return string.Empty;
        return author.Length <= MaxAuthorLength ? author : author[..MaxAuthorLength];
    }

    /// <summary>StarBlog post URL used as the WeChat "read original" link after a successful publish.</summary>
    public static string? PublishedContentSourceUrl(PublishResult? result) {
        if (result is not { Success: true } || string.IsNullOrWhiteSpace(result.PostUrl)) return null;
        return result.PostUrl.Trim();
    }

    /// <summary>Accepts an empty link, or an absolute HTTP(S) URL of at most 1 KB.</summary>
    public static bool TryNormalizeContentSourceUrl(string? value, out string? normalized, out string? error) {
        normalized = null;
        error = null;
        if (string.IsNullOrWhiteSpace(value)) return true;

        var trimmed = value.Trim();
        if (Encoding.UTF8.GetByteCount(trimmed) > MaxContentSourceUrlBytes) {
            error = "阅读原文链接不能超过 1 KB";
            return false;
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) ||
            (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
             !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))) {
            error = "阅读原文需要是 HTTP 或 HTTPS 链接";
            return false;
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>Truncates digest to WeChat's 120-word weighted limit.</summary>
    public static string TruncateDigest(string? summary) => WeChatTextLength.Truncate(summary, MaxDigestLength);

    internal static string SerializeWeChatJson(WeChatJsonText value) =>
        SerializeWeChatJson(value, WeChatJson.WeChatJsonText);

    internal static string SerializeWeChatJson<T>(T value, JsonTypeInfo<T> typeInfo) =>
        UnescapeJsonUnicode(JsonSerializer.Serialize(value, typeInfo));

    /// <summary>
    /// Turns JSON <c>\uXXXX</c> into the actual UTF-16 code unit, except for characters that
    /// must stay escaped for the payload to remain valid JSON (quotes, backslash, controls).
    /// Leaves already-escaped backslashes alone so a literal <c>\uXXXX</c> in article text
    /// stays <c>\\uXXXX</c> in the JSON.
    /// </summary>
    internal static string UnescapeJsonUnicode(string json) {
        if (json.IndexOf("\\u", StringComparison.Ordinal) < 0) return json;

        var builder = new StringBuilder(json.Length);
        for (var i = 0; i < json.Length;) {
            if (json[i] == '\\' && i + 1 < json.Length) {
                var next = json[i + 1];
                if (next == 'u'
                    && i + 5 < json.Length
                    && IsHex(json[i + 2]) && IsHex(json[i + 3]) && IsHex(json[i + 4]) && IsHex(json[i + 5])) {
                    var code = (HexValue(json[i + 2]) << 12)
                               | (HexValue(json[i + 3]) << 8)
                               | (HexValue(json[i + 4]) << 4)
                               | HexValue(json[i + 5]);
                    if (code is >= 0x20 and not '"' and not '\\') {
                        builder.Append((char)code);
                        i += 6;
                        continue;
                    }
                }

                builder.Append('\\');
                builder.Append(next);
                i += 2;
                continue;
            }

            builder.Append(json[i]);
            i++;
        }

        return builder.ToString();
    }

    private static bool IsHex(char c) =>
        c is (>= '0' and <= '9') or (>= 'A' and <= 'F') or (>= 'a' and <= 'f');

    private static int HexValue(char c) => c switch {
        >= '0' and <= '9' => c - '0',
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => c - 'a' + 10
    };

    /// <summary>
    /// Removes whitespace between HTML tags for draft/add. WeChat's rich-text editor treats
    /// those newlines/spaces as editable breaks (unlike paste from clipboard), which warps lists.
    /// Code blocks inside &lt;pre&gt; are preserved.
    /// </summary>
    public static string MinifyHtmlForWeChatDraft(string html) {
        if (string.IsNullOrEmpty(html)) return string.Empty;

        var protectedBlocks = new List<string>();
        string Protect(Match match) {
            protectedBlocks.Add(match.Value);
            return $"\u0000PRE{protectedBlocks.Count - 1}\u0000";
        }

        var result = Regex.Replace(html, @"<pre\b[^>]*>[\s\S]*?</pre>", Protect, RegexOptions.IgnoreCase);
        // Collapse gaps between tags, and between tags and protected pre placeholders.
        result = Regex.Replace(result, @">\s+<", "><");
        result = Regex.Replace(result, @">\s+\u0000", ">\u0000");
        result = Regex.Replace(result, @"\u0000\s+<", "\u0000<");
        for (var index = 0; index < protectedBlocks.Count; index++) {
            result = result.Replace($"\u0000PRE{index}\u0000", protectedBlocks[index], StringComparison.Ordinal);
        }

        return result;
    }

    private async Task<string> CreateDraftAsync(
        WeChatAccountProfile account,
        string token,
        string title,
        string html,
        string thumbMediaId,
        string author,
        string summary,
        string? contentSourceUrl,
        bool openComment,
        bool fansOnlyComment,
        int coverWidth,
        int coverHeight, CoverCropSet? coverCrops = null) {
        using var client = CreateApiClient(account);
        var normalizedAuthor = TruncateAuthor(author).Trim();
        var digest = TruncateDigest(summary);
        var crops = coverCrops == null ? WeChatCoverCrops.Center(coverWidth, coverHeight) : WeChatCoverCrops.From(coverCrops, coverWidth, coverHeight);
        var payload = new DraftAddBody {
            articles = [
                new DraftArticleBody {
                    title = TruncateTitle(title.Trim()),
                    author = normalizedAuthor.Length == 0 ? null : normalizedAuthor,
                    digest = digest.Length == 0 ? null : digest,
                    content = MinifyHtmlForWeChatDraft(html),
                    content_source_url = contentSourceUrl,
                    thumb_media_id = thumbMediaId,
                    need_open_comment = openComment ? 1 : 0,
                    only_fans_can_comment = fansOnlyComment ? 1 : 0,
                    cover_info = crops.Length == 0 ? null : new DraftCoverBody { crop_percent_list = crops }
                }
            ]
        };
        using var content = new StringContent(SerializeWeChatJson(payload, DraftJson.DraftAddBody), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"cgi-bin/draft/add?access_token={Uri.EscapeDataString(token)}", content);
        var document = await ReadResponseAsync(response);
        ThrowIfWeChatError(response, document, "创建公众号草稿");
        return GetRequiredString(document, "media_id", "创建公众号草稿");
    }

    private async Task VerifyDraftAsync(WeChatAccountProfile account, string token, string draftMediaId) {
        using var client = CreateApiClient(account);
        using var content = new StringContent(SerializeWeChatJson(new DraftGetBody { media_id = draftMediaId }, WeChatJson.DraftGetBody), Encoding.UTF8, "application/json");
        using var response = await client.PostAsync($"cgi-bin/draft/get?access_token={Uri.EscapeDataString(token)}", content);
        var document = await ReadResponseAsync(response);
        ThrowIfWeChatError(response, document, "校验公众号草稿");
        if (!document.RootElement.TryGetProperty("news_item", out _)) {
            throw new InvalidOperationException("公众号未返回已创建的草稿内容");
        }
    }

    private HttpClient CreateApiClient(WeChatAccountProfile account) {
        var client = _httpClientFactory.CreateClient(WeChatHttpClientRegistration.ApiClientName);
        WeChatHttpClientRegistration.ConfigureApiClient(client, account);
        return client;
    }

    private async Task<string?> DownloadExternalImageAsync(string url) {
        using var client = _httpClientFactory.CreateClient(WeChatHttpClientRegistration.ImageDownloadClientName);
        using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        // Format is detected from downloaded bytes, including extensionless image URLs.
        if (response.Content.Headers.ContentLength is > MaxDownloadImageBytes) {
            throw new InvalidOperationException("在线正文图片不能超过 20 MB");
        }

        var tempPath = Path.Combine(Path.GetTempPath(), $"starblog-wechat-{Guid.NewGuid():N}.img");
        try {
            await using var input = await response.Content.ReadAsStreamAsync();
            await using var output = File.Create(tempPath);
            var buffer = new byte[81920];
            var totalBytes = 0;
            int read;
            while ((read = await input.ReadAsync(buffer)) > 0) {
                totalBytes += read;
                if (totalBytes > MaxDownloadImageBytes) throw new InvalidOperationException("在线正文图片不能超过 20 MB");
                await output.WriteAsync(buffer.AsMemory(0, read));
            }
            return tempPath;
        }
        catch {
            File.Delete(tempPath);
            throw;
        }
    }

    private static string? ResolveLocalImagePath(string sourceDirectory, string source) {
        var decodedPath = Uri.UnescapeDataString(source).Replace('/', Path.DirectorySeparatorChar);
        return Path.IsPathRooted(decodedPath)
            ? decodedPath
            : Path.GetFullPath(Path.Combine(sourceDirectory, decodedPath));
    }

    private static void ValidateImage(string imagePath, int maxBytes, string imageType) {
        var extension = Path.GetExtension(imagePath).ToLowerInvariant();
        if (extension is not ".jpg" and not ".jpeg" and not ".png") {
            throw new InvalidOperationException($"{imageType}仅支持 JPG 或 PNG 格式");
        }
        if (new FileInfo(imagePath).Length > maxBytes) {
            throw new InvalidOperationException($"{imageType}不能超过 {maxBytes / 1024 / 1024} MB");
        }
    }

    private static async Task<JsonDocument> ReadResponseAsync(HttpResponseMessage response) {
        var text = await response.Content.ReadAsStringAsync();
        try {
            return JsonDocument.Parse(text);
        }
        catch (JsonException) {
            if (response.StatusCode == HttpStatusCode.Unauthorized) {
                throw new InvalidOperationException("中转服务认证失败（HTTP 401）。请检查中转认证是否与服务器配置一致；Nginx auth_basic 需要填写 Basic 加 Base64(username:password)。");
            }
            throw new InvalidOperationException($"微信公众号接口返回了无效响应（HTTP {(int)response.StatusCode}）");
        }
    }

    private static void ThrowIfWeChatError(HttpResponseMessage response, JsonDocument document, string action) {
        if (!response.IsSuccessStatusCode) {
            throw new InvalidOperationException($"{action}失败（HTTP {(int)response.StatusCode}）");
        }
        if (document.RootElement.TryGetProperty("errcode", out var errorCode) && errorCode.GetInt32() != 0) {
            var message = document.RootElement.TryGetProperty("errmsg", out var errorMessage) ? errorMessage.GetString() : "未知错误";
            throw new InvalidOperationException($"{action}失败（{errorCode.GetInt32()}: {message}）");
        }
    }

    private static string GetRequiredString(JsonDocument document, string propertyName, string action) {
        if (document.RootElement.TryGetProperty(propertyName, out var value) && !string.IsNullOrWhiteSpace(value.GetString())) {
            return value.GetString()!;
        }
        throw new InvalidOperationException($"{action}未返回 {propertyName}");
    }

    private sealed record WeChatAccessToken(string Key, string Token, DateTimeOffset ExpiresAt);

    internal sealed class DraftGetBody {
        public required string media_id { get; init; }
    }

    internal sealed class DraftAddBody {
        public DraftArticleBody[] articles { get; init; } = [];
    }

    internal sealed class DraftArticleBody {
        public string article_type { get; init; } = "news";
        public required string title { get; init; }
        public string? author { get; init; }
        public string? digest { get; init; }
        public required string content { get; init; }
        public string? content_source_url { get; init; }
        public required string thumb_media_id { get; init; }
        public int need_open_comment { get; init; }
        public int only_fans_can_comment { get; init; }
        public DraftCoverBody? cover_info { get; init; }
    }

    internal sealed class DraftCoverBody {
        public required WeChatCoverCrop[] crop_percent_list { get; init; }
    }
}

internal sealed class WeChatJsonText {
    public string? title { get; set; }
    public string? author { get; set; }
    public string? digest { get; set; }
    public string? content { get; set; }
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(WeChatDraftPublishApplicationService.DraftAddBody))]
[JsonSerializable(typeof(WeChatDraftPublishApplicationService.DraftArticleBody))]
[JsonSerializable(typeof(WeChatDraftPublishApplicationService.DraftCoverBody))]
[JsonSerializable(typeof(WeChatDraftPublishApplicationService.DraftGetBody))]
[JsonSerializable(typeof(WeChatJsonText))]
[JsonSerializable(typeof(WeChatCoverCrop))]
[JsonSerializable(typeof(WeChatCoverCrop[]))]
internal partial class WeChatDraftJsonContext : JsonSerializerContext;

/// <summary>
/// 公众号草稿上传结果。
/// </summary>
public sealed class WeChatDraftPublishResult {
    public bool Success { get; init; }
    public string? DraftMediaId { get; init; }
    public string? FormattedHtml { get; init; }
    public string? CoverMediaId { get; init; }
    public IReadOnlyList<string> ContentImageUrls { get; init; } = Array.Empty<string>();
    public string? ErrorMessage { get; init; }

    public static WeChatDraftPublishResult Ok(string draftMediaId, string html, string coverMediaId, IReadOnlyList<string> contentImageUrls) => new() {
        Success = true,
        DraftMediaId = draftMediaId,
        FormattedHtml = html,
        CoverMediaId = coverMediaId,
        ContentImageUrls = contentImageUrls
    };

    public static WeChatDraftPublishResult Fail(string errorMessage) => new() { ErrorMessage = errorMessage };
}
