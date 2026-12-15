using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using StarBlogPublisher.Models;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;
using StarBlogPublisher.Services.AI;
using StarBlogPublisher.Utils;

namespace StarBlogPublisher.Services.Application;

/// <summary>
/// AI 应用服务
/// 封装 AI 辅助写作相关的业务流程，供 GUI、CLI、MCP 共用
/// </summary>
public class AiApplicationService {
    public async Task<string> GenerateCoverPromptAsync(CoverPromptRequest request, CancellationToken cancellationToken = default) {
        var template = PromptTemplates.Cover.Find(t => t.Key == request.StyleKey) ?? PromptTemplates.Cover[0];
        var prompt = PromptBuilder.Create(template.Prompt.Replace("16:9", request.AspectRatio))
            .AddParameter("title", request.Title).AddParameter("summary", request.Summary).AddParameter("content", request.Content).Build();
        var result = new StringBuilder();
        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt + "\n" + request.Reservation + ". Image only, no typography.").WithCancellation(cancellationToken))
            result.Append(update.Text);
        cancellationToken.ThrowIfCancellationRequested();
        return result.ToString();
    }
    public async Task<string[]> SuggestCoverTitlesAsync(string title, string summary, CancellationToken cancellationToken = default) {
        var prompt = $"为文章提供恰好三个简短、准确的中文封面标题，每个建议不超过18字，每行一个，不要编号或解释。\n标题：{title}\n摘要：{summary}";
        var result = new StringBuilder();
        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt).WithCancellation(cancellationToken)) result.Append(update.Text);
        cancellationToken.ThrowIfCancellationRequested();
        var suggestions = result.ToString().Split('\n')
            .Select(line => System.Text.RegularExpressions.Regex.Replace(line.Trim(), @"^(?:[-*•]\s*|\d+[.、)）]\s*)", ""))
            .Where(line => line.Length > 0).Distinct().Take(3).ToArray();
        if (suggestions.Length != 3) throw new InvalidOperationException("AI 未返回三个有效标题，请重试");
        return suggestions;
    }
    private readonly AiService _aiService;
    private readonly AppSettings _settings;

    public AiApplicationService(AiService aiService, AppSettings settings) {
        _aiService = aiService;
        _settings = settings;
    }

    /// <summary>
    /// AI 功能是否可用
    /// </summary>
    public bool IsEnabled => _settings.EnableAI;

    /// <summary>
    /// Generates all publication metadata in one structured request. The result is a proposal only;
    /// callers decide which fields to apply.
    /// </summary>
    public async Task<AiResult<ArticleMetadataDraft>> GenerateMetadataDraftAsync(
        string title,
        string content,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        var prompt = PromptBuilder
            .Create(PromptTemplates.ArticleMetadataDraft)
            .AddParameter("title", title)
            .AddParameter("content", content)
            .Build();
        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        try {
            var draft = await _aiService.GenerateStructuredAsync<ArticleMetadataDraft>(prompt, cancellationToken);
            var normalized = draft.Normalize(CleanSlug);
            return new AiResult<ArticleMetadataDraft>(
                normalized,
                new AiExecutionInfo(
                    "article-metadata-draft",
                    _settings.AIProvider,
                    _settings.AIModel,
                    startedAt,
                    stopwatch.Elapsed),
                normalized.Warnings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) {
            // Older OpenAI-compatible gateways often do not implement JSON-schema output.
            // Keep them usable during migration, while making the lower-quality path visible.
            var summary = await GenerateSummaryAsync(title, content);
            var tags = await GenerateKeywordsAsync(title, content);
            var slug = await GenerateSlugAsync(title);
            var legacyDraft = new ArticleMetadataDraft(
                [new TitleCandidate(title, "保留原始标题：当前模型不支持结构化标题候选。")],
                summary,
                tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                [slug],
                ["当前模型或网关不支持结构化输出，已使用兼容模式生成草案。"])
                .Normalize(CleanSlug);

            return new AiResult<ArticleMetadataDraft>(
                legacyDraft,
                new AiExecutionInfo(
                    "article-metadata-draft",
                    _settings.AIProvider,
                    _settings.AIModel,
                    startedAt,
                    stopwatch.Elapsed,
                    UsedFallback: true),
                legacyDraft.Warnings);
        }
    }

    /// <summary>
    /// 生成文章摘要（流式）
    /// </summary>
    public async IAsyncEnumerable<string> GenerateSummaryStreamAsync(string title, string content) {
        var prompt = PromptBuilder
            .Create(PromptTemplates.SummaryInput)
            .AddParameter("title", title)
            .AddParameter("content", content)
            .Build();

        await foreach (var update in _aiService.GenerateChatReplyStreamAsync(
                           new ChatMessage(ChatRole.System, PromptTemplates.SummaryInstructions),
                           new ChatMessage(ChatRole.User, prompt))) {
            if (!string.IsNullOrEmpty(update.Text)) {
                yield return update.Text;
            }
        }
    }

    /// <summary>
    /// 生成文章摘要（一次性返回）
    /// </summary>
    public async Task<string> GenerateSummaryAsync(string title, string content) {
        var sb = new StringBuilder();
        await foreach (var chunk in GenerateSummaryStreamAsync(title, content)) {
            sb.Append(chunk);
        }
        return sb.ToString();
    }

    public async Task<string[]> SuggestArticleTitlesAsync(string title, string content, string keywords, TitleOptimizationTemplate template) {
        var prompt = PromptBuilder.Create(PromptTemplates.TitleSuggestions)
            .AddParameter("direction", template.Description)
            .AddParameter("title", title)
            .AddParameter("keywords", keywords)
            .AddParameter("content", content)
            .Build();
        var response = new StringBuilder();
        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt)) {
            response.Append(update.Text);
        }

        // Some chat models wrap the requested array in a Markdown fence.
        var output = response.ToString();
        var start = output.IndexOf('[');
        var end = output.LastIndexOf(']');
        const string error = "AI 没有返回可用的新标题，请重试。";
        if (start < 0 || end <= start) throw new InvalidOperationException(error);
        try {
            var items = JsonSerializer.Deserialize<string?[]>(output[start..(end + 1)]);
            var titles = (items ?? []).Select(CleanTitle)
                .Where(t => t.Length > 0 && !t.Equals(title.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToArray();
            return titles.Length > 0 ? titles : throw new InvalidOperationException(error);
        }
        catch (JsonException ex) {
            throw new InvalidOperationException(error, ex);
        }
    }

    private static string CleanTitle(string? value) {
        var title = value?.Trim() ?? "";
        if (title is ['《', .., '》'] or ['“', .., '”'] or ['"', .., '"']) {
            title = title[1..^1].Trim();
        }
        return title.Contains('\n') || title.Contains('\r') || title.StartsWith("```") ? "" : title;
    }

    /// <summary>
    /// 润色标题（流式）
    /// </summary>
    public async IAsyncEnumerable<string> RefineTitleStreamAsync(string title, string content, string? keywords = null, string? templateKey = null) {
        var template = PromptTemplates.TitleOptimizationTemplates.Find(t => t.Key == templateKey)
                       ?? PromptTemplates.TitleOptimizationTemplates.Find(t => t.IsDefault)
                       ?? PromptTemplates.TitleOptimizationTemplates[0];

        var prompt = PromptBuilder
            .Create(template.Template)
            .AddParameter("title", title)
            .AddParameter("keywords", keywords ?? "")
            .AddParameter("content", content)
            .Build();

        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt)) {
            if (!string.IsNullOrEmpty(update.Text)) {
                yield return update.Text;
            }
        }
    }

    /// <summary>
    /// 润色标题（一次性返回）
    /// </summary>
    public async Task<string> RefineTitleAsync(string title, string content, string? keywords = null, string? templateKey = null) {
        var sb = new StringBuilder();
        await foreach (var chunk in RefineTitleStreamAsync(title, content, keywords, templateKey)) {
            sb.Append(chunk);
        }
        var result = CleanTitle(sb.ToString());
        return result.Length > 0 ? result : throw new InvalidOperationException("AI 未返回单行标题，请重试。");
    }

    /// <summary>
    /// 生成关键词（流式）
    /// </summary>
    public async IAsyncEnumerable<string> GenerateKeywordsStreamAsync(string title, string content) {
        var prompt = PromptBuilder
            .Create(PromptTemplates.KeywordExtraction)
            .AddParameter("title", title)
            .AddParameter("content", content)
            .Build();

        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt)) {
            if (!string.IsNullOrEmpty(update.Text)) {
                yield return update.Text;
            }
        }
    }

    /// <summary>
    /// 生成关键词（一次性返回）
    /// </summary>
    public async Task<string> GenerateKeywordsAsync(string title, string content) {
        var sb = new StringBuilder();
        await foreach (var chunk in GenerateKeywordsStreamAsync(title, content)) {
            sb.Append(chunk);
        }
        return ExtractKeywordsFromJson(sb.ToString());
    }

    /// <summary>
    /// 生成 URL Slug（流式）
    /// </summary>
    public async IAsyncEnumerable<string> GenerateSlugStreamAsync(string title) {
        var prompt = PromptBuilder
            .Create(PromptTemplates.UrlSlugGeneration)
            .AddParameter("title", title)
            .Build();

        await foreach (var update in _aiService.GenerateTextStreamAsync(prompt)) {
            if (!string.IsNullOrEmpty(update.Text)) {
                yield return update.Text;
            }
        }
    }

    /// <summary>
    /// 生成 URL Slug（一次性返回）
    /// </summary>
    public async Task<string> GenerateSlugAsync(string title) {
        var sb = new StringBuilder();
        await foreach (var chunk in GenerateSlugStreamAsync(title)) {
            sb.Append(chunk);
        }
        return CleanSlug(sb.ToString().Trim());
    }

    /// <summary>
    /// 生成封面图提示词（一次性返回）
    /// </summary>
    /// <param name="title">文章标题</param>
    /// <param name="summary">文章摘要</param>
    /// <param name="templateKey">封面风格模板 Key，为空则使用第一个</param>
    public async Task<string> GenerateCoverPromptAsync(string title, string summary, string? templateKey = null) {
        var template = PromptTemplates.Cover.Find(t => t.Key == templateKey)
                       ?? PromptTemplates.Cover[0];

        var prompt = PromptBuilder
            .Create(template.Prompt)
            .AddParameter("title", title)
            .AddParameter("summary", summary)
            .Build();

        return await _aiService.GenerateTextAsync(prompt);
    }

    /// <summary>
    /// 从 AI 返回的 JSON 格式中提取关键词
    /// </summary>
    internal static string ExtractKeywordsFromJson(string jsonOutput) {
        try {
            var startIndex = jsonOutput.IndexOf('[');
            var endIndex = jsonOutput.LastIndexOf(']');

            if (startIndex >= 0 && endIndex > startIndex) {
                var jsonArray = jsonOutput.Substring(startIndex, endIndex - startIndex + 1);
                var keywords = new List<string>();
                var matches = System.Text.RegularExpressions.Regex.Matches(jsonArray, @"""([^""]+)""");

                foreach (System.Text.RegularExpressions.Match match in matches) {
                    var keyword = match.Groups[1].Value.Trim();
                    if (!string.IsNullOrEmpty(keyword) && !keyword.StartsWith("//")) {
                        keywords.Add(keyword);
                    }
                }

                return string.Join(", ", keywords);
            }
        }
        catch {
            // JSON 解析失败返回空字符串
        }

        return string.Empty;
    }

    /// <summary>
    /// 清理 Slug，确保符合 URL 友好格式
    /// </summary>
    public static string CleanSlug(string slug) {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(slug, @"[^a-z0-9\-]", "");
        cleaned = System.Text.RegularExpressions.Regex.Replace(cleaned, @"\-+", "-");
        cleaned = cleaned.Trim('-');
        if (cleaned.Length > 50) {
            cleaned = cleaned.Substring(0, 50).TrimEnd('-');
        }
        return cleaned;
    }
}
