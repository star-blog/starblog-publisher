using System;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using StarBlogPublisher.ViewModels;
using StarBlogPublisher.Views;
using StarBlogPublisher.Views.Controls;

namespace StarBlogPublisher;

/// <summary>
/// Maps view-models to views without reflection so Native AOT / trimming can keep the mapping.
/// </summary>
public class ViewLocator : IDataTemplate {
    public Control? Build(object? param) {
        if (param is null)
            return null;

        try {
            return param switch {
                ArticleWorkspaceViewModel => new ArticleWorkspaceView(),
                PublishViewModel => new PublishView(),
                WeChatViewModel => new WeChatView(),
                SitePostsViewModel => new SitePostsView(),
                SitePostEditorViewModel => new SitePostEditorView(),
                SettingsViewModel => new SettingsView(),
                AboutViewModel => new AboutView(),
                ModelCatalogPageViewModel => new ModelCatalogPageView(),
                CategoryManageViewModel => new CategoryManageView(),
                AddCategoryViewModel => new AddCategoryView(),
                CoverStudioViewModel => new CoverStudioView(),
                CoverPromptViewModel => new CoverPromptView(),
                ImageGalleryViewModel => new ImageGalleryView(),
                WordCloudViewModel => new WordCloudView(),
                PublishResultViewModel => new PublishResultView(),
                PublicationReviewViewModel => new PublicationReviewView(),
                AiMetadataDraftViewModel => new AiMetadataDraftView(),
                CommandPaletteViewModel => new CommandPaletteView(),
                _ => CreateMissing(param.GetType().FullName ?? param.GetType().Name)
            };
        }
        catch (Exception ex) {
            var message = ex.InnerException?.Message ?? ex.Message;
            return new TextBlock {
                Text = $"Failed to create view for {param.GetType().Name}: {message}",
                TextWrapping = TextWrapping.Wrap
            };
        }
    }

    public bool Match(object? data) => data is ViewModelBase;

    private static Control CreateMissing(string name) =>
        new TextBlock { Text = "Not Found: " + name };
}
