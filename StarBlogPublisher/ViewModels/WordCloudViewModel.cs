using System;
using System.Threading.Tasks;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using StarBlogPublisher.Services;

namespace StarBlogPublisher.ViewModels;

public partial class WordCloudViewModel : ViewModelBase {
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private Bitmap? _wordCloudImage;

    public WordCloudViewModel() {
        _ = GenerateWordCloudImage();
    }

    private async Task GenerateWordCloudImage() {
        IsLoading = true;
        HasError = false;
        ErrorMessage = string.Empty;

        try {
            var response = await ApiService.Instance.Categories.GetWordCloud();
            if (response == null || response.Count == 0) {
                HasError = true;
                ErrorMessage = "没有可用的词云数据";
                return;
            }

            // Sdcb.WordCloud is compiled against the native SkiaSharp assembly identity.
            // SimdSkia's SK* facade cannot satisfy that reference, so this experiment
            // keeps the dialog and API fetch and skips the native layout engine.
            HasError = true;
            ErrorMessage = $"已获取 {response.Count} 个词条。词云绘制依赖 Sdcb.WordCloud（原版 SkiaSharp），SimdSkia 实验暂未接入。";
        }
        catch (Exception ex) {
            HasError = true;
            ErrorMessage = $"获取词云数据失败：{ex.Message}";
        }
        finally {
            IsLoading = false;
        }
    }
}
