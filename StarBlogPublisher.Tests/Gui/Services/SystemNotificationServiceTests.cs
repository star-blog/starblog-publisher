using Avalonia.Controls;
using FluentAssertions;
using Moq;
using StarBlogPublisher.Models;
using StarBlogPublisher.Services;
using StarBlogPublisher.ViewModels;

namespace StarBlogPublisher.Tests.Gui.Services;

[Collection("AppSettings")]
public class SystemNotificationServiceTests : IDisposable {
    public SystemNotificationServiceTests() {
        SystemNotificationService.TestSink = null;
    }

    public void Dispose() {
        SystemNotificationService.TestSink = null;
    }

    [Fact]
    public void ShouldShow_OnlyWhenBackgroundedAndAWindowExists() {
        SystemNotificationService.ShouldShow(true, true, false, WindowState.Normal).Should().BeTrue();
        SystemNotificationService.ShouldShow(true, true, true, WindowState.Minimized).Should().BeTrue();
        SystemNotificationService.ShouldShow(true, true, true, WindowState.Normal).Should().BeFalse();
        SystemNotificationService.ShouldShow(true, false, false, WindowState.Normal).Should().BeFalse();
        SystemNotificationService.ShouldShow(false, true, false, WindowState.Normal).Should().BeFalse();
    }

    [Fact]
    public void BuildToastXml_EscapesMarkupInTitleAndBody() {
        var xml = SystemNotificationService.BuildToastXml("草稿 <已创建>", "查看 & 草稿箱 \"ID\"");

        xml.Should().Contain("<text>草稿 &lt;已创建&gt;</text>");
        xml.Should().Contain("<text>查看 &amp; 草稿箱 &quot;ID&quot;</text>");
        xml.Should().Contain("template=\"ToastGeneric\"");
        xml.Should().NotContain("草稿 <已创建>");
    }

    [Fact]
    public void Show_DeliversToTestSink() {
        string? title = null;
        string? body = null;
        SystemNotificationService.TestSink = (t, b, _) => {
            title = t;
            body = b;
        };

        SystemNotificationService.Show("草稿已创建", "可在公众号后台草稿箱查看");

        title.Should().Be("草稿已创建");
        body.Should().Be("可在公众号后台草稿箱查看");
    }

    [Fact]
    public void WindowsToast_SmokeShowsOsNotificationWhenEnabled() {
        if (Environment.GetEnvironmentVariable("STARBLOG_TOAST_SMOKE") != "1") return;
        if (!OperatingSystem.IsWindows()) return;
        WindowsToastNotification.Show("StarBlog Publisher", "草稿已创建，可在公众号后台草稿箱查看");
    }

    [Fact]
    public void WeChatStatusTone_SuccessAndErrorExposeIconFlags() {
        var viewModel = new WeChatViewModel(Mock.Of<IHttpClientFactory>());

        viewModel.HasStatusIcon.Should().BeFalse();
        viewModel.IsStatusSuccess.Should().BeFalse();

        viewModel.StatusTone = StatusBarTone.Success;
        viewModel.IsStatusSuccess.Should().BeTrue();
        viewModel.HasStatusIcon.Should().BeTrue();
        viewModel.IsStatusError.Should().BeFalse();

        viewModel.StatusTone = StatusBarTone.Error;
        viewModel.IsStatusError.Should().BeTrue();
        viewModel.IsStatusSuccess.Should().BeFalse();
        viewModel.HasStatusIcon.Should().BeTrue();
    }
}
