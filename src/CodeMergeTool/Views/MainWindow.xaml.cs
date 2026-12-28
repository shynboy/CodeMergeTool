using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using CodeMergeTool.Themes;
using CodeMergeTool.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CodeMergeTool.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel = App.Services.GetRequiredService<MainViewModel>();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyTitleBar(this);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _viewModel.HasProject)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _viewModel.SaveProject();
        base.OnClosed(e);
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        ThemeManager.Apply(!ThemeManager.IsDark);
        var settings = App.Services.GetRequiredService<SettingsStore>();
        settings.Current.DarkTheme = ThemeManager.IsDark;
        settings.Save();
    }

    private void OnRecentFolderClick(object sender, RoutedEventArgs e) => RecentToggle.IsChecked = false;

    // Preview events, because text boxes otherwise claim drops for themselves.
    private void OnPreviewDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = _viewModel.IsBusy ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void OnPreviewDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } paths) return;
        e.Handled = true;
        await _viewModel.AddFoldersAsync(paths);
    }

    private async void OnTreeSelectionChanged(object sender, RoutedPropertyChangedEventArgs<object> e) =>
        await _viewModel.ShowContentAsync(e.NewValue as FileTreeNode);

    private void OnContentChanged(object sender, TextChangedEventArgs e) => ContentBox.ScrollToHome();

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || FileTree.SelectedItem is not FileTreeNode { CanSelect: true } node) return;
        node.IsChecked = node.IsChecked == false;
        e.Handled = true;
    }
}
