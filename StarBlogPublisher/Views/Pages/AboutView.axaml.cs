using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using StarBlogPublisher.Services;

namespace StarBlogPublisher.Views;

public partial class AboutView : UserControl {
    public AboutView() {
        InitializeComponent();
        AboutLogo.Source = AppAssets.TryLoadLogo();
        SizeChanged += (_, _) => UpdateFeatureColumns();
    }

    protected override void OnLoaded(RoutedEventArgs e) {
        base.OnLoaded(e);
        UpdateFeatureColumns();
    }

    private void UpdateFeatureColumns() {
        if (FeatureList.ItemsPanelRoot is UniformGrid grid) {
            grid.Columns = Bounds.Width < 900 ? 2 : 3;
        }
    }
}
