using System;
using System.Linq;
using FluentAssertions;
using StarBlogPublisher.Services;

namespace StarBlogPublisher.Tests.Services;

public class ClipboardHtmlTests {
    [Fact]
    public void PreferredWriteFormats_MatchCurrentOs() {
        if (OperatingSystem.IsWindows()) {
            ClipboardHtml.PreferredWriteFormats.Should().Equal("HTML Format");
        }
        else if (OperatingSystem.IsMacOS() || OperatingSystem.IsIOS()) {
            ClipboardHtml.PreferredWriteFormats.Should().Equal("public.html");
        }
        else {
            ClipboardHtml.PreferredWriteFormats.Should().Contain("text/html");
        }
    }

    [Fact]
    public void FormatsForRead_PutsPreferredFormatsFirstThenFallbacks() {
        var formats = ClipboardHtml.FormatsForRead().ToList();

        formats.Should().Contain("HTML Format");
        formats.Should().Contain("text/html");
        formats.Should().Contain("public.html");
        formats[0].Should().Be(ClipboardHtml.PreferredWriteFormats[0]);
        formats.Should().OnlyHaveUniqueItems();
    }
}
