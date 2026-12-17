using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using StarBlogPublisher.Services;
using StarBlogPublisher.Utils;
using StarBlogPublisher.ViewModels;
using StarBlogPublisher.Views.Controls;

namespace StarBlogPublisher.Views;

public partial class SitePostsView : UserControl {
    public SitePostsView() {
        InitializeComponent();
    }

    private async void OnBreadcrumbClicked(object? sender, int index) {
        if (DataContext is SitePostsViewModel vm) await vm.NavigateBreadcrumbAsync(index);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e) {
        if (e.Key == Key.Enter && DataContext is SitePostsViewModel vm) {
            vm.SearchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void OnPostDoubleTapped(object? sender, TappedEventArgs e) {
        if (DataContext is SitePostsViewModel vm) vm.OpenSelectedCommand.Execute(null);
    }

    private void OnPostContextRequested(object? sender, ContextRequestedEventArgs e) {
        if (DataContext is not SitePostsViewModel { IsBusy: false, NeedsLogin: false } vm) return;

        var atPointer = e.TryGetPosition(PostList, out _);
        var row = (e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true);
        if (!atPointer && row == null && vm.SelectedPost != null) {
            row = PostList.ContainerFromItem(vm.SelectedPost) as ListBoxItem;
        }
        if (row?.Content is not SitePostListItem post) return;

        PostList.SelectedItem = post;
        var move = new MenuItem { Header = "移动到…" };
        var edit = new MenuItem { Header = "编辑文章" };
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Items = { move, edit } };
        move.Click += async (_, _) => {
            menu.Hide();
            await ShowMoveDialogAsync(vm, post);
        };
        edit.Click += (_, _) => vm.OpenEditor(post.Id);
        menu.ShowAt(row, atPointer);
        e.Handled = true;
    }

    private async Task ShowMoveDialogAsync(SitePostsViewModel vm, SitePostListItem post) {
        if (vm.IsBusy || vm.NeedsLogin || TopLevel.GetTopLevel(this) is not Window owner) return;

        var picker = new CategoryPicker {
            SelectedCategory = CategoryTreeHelper.FindById(vm.MoveCategories, post.CategoryId),
            RefreshCommand = vm.LoadFiltersCommand,
            ShowManagementActions = false,
            SelectionDescription = "选择要移入的分类"
        };
        void SyncPicker() {
            picker.Categories = vm.MoveCategories;
            picker.IsRefreshing = vm.IsLoadingCategories;
        }
        SyncPicker();
        void OnVmPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) {
            if (args.PropertyName is nameof(SitePostsViewModel.MoveCategories)
                or nameof(SitePostsViewModel.IsLoadingCategories)
                or null) {
                SyncPicker();
            }
        }
        vm.PropertyChanged += OnVmPropertyChanged;
        try {
            var dialog = new FAContentDialog {
                Title = $"移动「{post.Title}」",
                Content = picker,
                PrimaryButtonText = "移动",
                CloseButtonText = "取消",
                IsPrimaryButtonEnabled = false
            };
            picker.PropertyChanged += (_, args) => {
                if (args.Property == CategoryPicker.SelectedCategoryProperty) {
                    dialog.IsPrimaryButtonEnabled = picker.SelectedCategory is { Id: > 0 } category && category.Id != post.CategoryId;
                }
            };

            if (await GuiHost.ShowDialogAsync(dialog, owner) == FAContentDialogResult.Primary && picker.SelectedCategory is { } target) {
                await vm.MoveToCategoryAsync(post, target);
            }
        }
        finally {
            vm.PropertyChanged -= OnVmPropertyChanged;
        }
    }
}
