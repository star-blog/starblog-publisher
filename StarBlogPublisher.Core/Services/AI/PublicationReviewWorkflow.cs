using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.AI;

namespace StarBlogPublisher.Services.AI;

/// <summary>
/// Read-only publication review. Applying changes or publishing stays in the UI.
/// </summary>
public sealed class PublicationReviewWorkflow {
    private const string ReviewerInstructions =
        "You are a read-only publication reviewer. Review the supplied Markdown for title/content consistency, Markdown readability, SEO metadata, image alt text, and WeChat readability. Return concise Markdown grouped by severity. Do not claim facts that are not in the article. Do not call tools and do not suggest publishing automatically.";

    private readonly AiService _aiService;

    public PublicationReviewWorkflow(AiService aiService) {
        _aiService = aiService;
    }

    public async Task<AiResult<string>> ReviewAsync(
        string title,
        string content,
        string? summary,
        CancellationToken cancellationToken = default) {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        var startedAt = DateTimeOffset.UtcNow;
        var stopwatch = Stopwatch.StartNew();
        var response = await _aiService.ChatClient.GetResponseAsync(
            [
                new ChatMessage(ChatRole.System, ReviewerInstructions),
                new ChatMessage(ChatRole.User, BuildPrompt(title, content, summary))
            ],
            cancellationToken: cancellationToken);

        var reviewText = response.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reviewText)) {
            throw new InvalidOperationException("发布前审校工作流没有返回可显示的结果。");
        }

        return new AiResult<string>(
            reviewText,
            new AiExecutionInfo(
                "publication-review",
                AppSettings.Instance.AIProvider,
                AppSettings.Instance.AIModel,
                startedAt,
                stopwatch.Elapsed));
    }

    private static string BuildPrompt(string title, string content, string? summary) =>
        $"""
        Title:
        {title}

        Summary:
        {summary ?? "(not supplied)"}

        Markdown:
        {content}
        """;
}
