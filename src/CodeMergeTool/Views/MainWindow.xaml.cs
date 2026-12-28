using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using CodeMergeTool.Themes;
using CodeMergeTool.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CodeMergeTool.Views;

public partial class MainWindow : Window
{
    private const double ColumnGap = 10;
    private readonly MainViewModel _viewModel;
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly Dictionary<TextBlock, int> _figureColors = [];
    private double _settingsWidth = 300;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel = App.Services.GetRequiredService<MainViewModel>();
        ShareFileRows(_settings.Current.ImportFilesShare);
        _viewModel.RevealRequested += ScrollTreeTo;
        _viewModel.OutputRevealRequested += ScrollOutputListTo;
        _viewModel.PositionRequested += ContentBox.ShowAtTop;
        _viewModel.PreviewExtended += ContentBox.Append;
        ContentBox.MoreNeeded += _viewModel.ShowMorePreview;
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
        // Dragging changes the star values of both rows.
        _settings.Current.ImportFilesShare = ImportRow.Height.Value / (ImportRow.Height.Value + OutputRow.Height.Value);
        _viewModel.SaveProject();
        _settings.Save();
        base.OnClosed(e);
    }

    private void ShareFileRows(double importShare)
    {
        var share = Math.Clamp(importShare, 0.1, 0.9);
        ImportRow.Height = new GridLength(share, GridUnitType.Star);
        OutputRow.Height = new GridLength(1 - share, GridUnitType.Star);
    }

    private void OnResetFileRows(object sender, MouseButtonEventArgs e) => ShareFileRows(AppSettings.DefaultImportFilesShare);

    private ColumnWidths Columns
    {
        get => new(FilesColumn.ActualWidth, SettingsColumn.ActualWidth, PreviewColumn.ActualWidth);
        set
        {
            // Star widths, so that these two also share any change in the size of the window.
            FilesColumn.Width = new GridLength(value.Files, GridUnitType.Star);
            SettingsColumn.Width = new GridLength(value.Settings);
            PreviewColumn.Width = new GridLength(value.Preview, GridUnitType.Star);
        }
    }

    private void OnFilesBorderDrag(object sender, DragDeltaEventArgs e) => Columns = Columns.MoveFilesBorder(e.HorizontalChange, _settingsWidth);

    private void OnPreviewBorderDrag(object sender, DragDeltaEventArgs e)
    {
        Columns = Columns.MovePreviewBorder(e.HorizontalChange);
        _settingsWidth = SettingsColumn.Width.Value;
    }

    // The settings keep the chosen width, unless the window is too narrow for it.
    // This listens to the outer grid, because the grid of the columns itself reports a larger width once they overflow.
    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (e.WidthChanged) SettingsColumn.Width = new GridLength(ColumnWidths.FitSettings(_settingsWidth, e.NewSize.Width - 2 * ColumnGap));
    }

    /// <summary>Gives a total that changed a random color that neither it nor another total has now.</summary>
    private void OnFigureChanged(object? sender, DataTransferEventArgs e)
    {
        if (e.TargetObject is not TextBlock figure) return;
        const int colors = 8;
        var free = Enumerable.Range(0, colors).Except(_figureColors.Values).ToArray();
        var color = free[Random.Shared.Next(free.Length)];
        _figureColors[figure] = color;
        figure.SetResourceReference(ForegroundProperty, $"FigureBrush{color}");
        if (figure.Parent is Panel { IsMouseOver: true } area) OutlineSources(area);
    }

    /// <summary>The areas where the user can change a total.</summary>
    private Border[] SourcesOf(object figure) => figure == TokensFigure
        ? [ImportOutline, OutputOutline, FormatOutline, LeaveOutOutline]
        : [OutputOutline, SizeOutline];

    private void OutlineSources(Panel figure)
    {
        if (!_figureColors.TryGetValue(figure.Children.OfType<TextBlock>().First(), out var color)) return;
        foreach (var area in SourcesOf(figure)) area.SetResourceReference(Border.BorderBrushProperty, $"FigureBrush{color}");
    }

    private void OnFigureEnter(object sender, MouseEventArgs e)
    {
        OutlineSources((Panel)sender);
        if (!SystemParameters.ClientAreaAnimation) return;
        // The file lists only get the outline: they are large, and someone may be reading them.
        foreach (var area in SourcesOf(sender).Except([ImportOutline, OutputOutline])) Shake(area);
    }

    private void OnFigureLeave(object sender, MouseEventArgs e)
    {
        foreach (var area in SourcesOf(sender)) area.ClearValue(Border.BorderBrushProperty);
    }

    /// <summary>Shakes an area once. It ends where it began, and nothing around it moves.</summary>
    private static void Shake(Border area)
    {
        if (area.RenderTransform is not TranslateTransform { IsFrozen: false } shift) area.RenderTransform = shift = new TranslateTransform();
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(400), FillBehavior = FillBehavior.Stop };
        foreach (var offset in new[] { -3.0, 3, -3, 2, -1, 0 }) shake.KeyFrames.Add(new LinearDoubleKeyFrame(offset));
        shift.BeginAnimation(TranslateTransform.XProperty, shake);
    }

    private void OnToggleTheme(object sender, RoutedEventArgs e)
    {
        ThemeManager.Apply(!ThemeManager.IsDark);
        _settings.Current.DarkTheme = ThemeManager.IsDark;
        _settings.Save();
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

    private void OnContentClick(object sender, MouseButtonEventArgs e)
    {
        // Dragging selects text to copy; only a plain click looks up the file.
        if (ContentBox.SelectionLength > 0) return;
        _viewModel.RevealAt(ContentBox.PositionAt(e.GetPosition(ContentBox)));
    }

    private void ScrollOutputListTo(OutputFile file)
    {
        OutputList.UpdateLayout();
        FindPanel(OutputList)?.BringIndexIntoViewPublic(file.Part - 1);
    }

    /// <summary>Rows outside the view do not exist yet, so each level is scrolled to before looking for the next.</summary>
    private void ScrollTreeTo(FileTreeNode node)
    {
        var path = new Stack<FileTreeNode>();
        for (var step = node; step is not null; step = step.Parent) path.Push(step);

        ItemsControl level = FileTree;
        foreach (var step in path)
        {
            level.UpdateLayout();
            if (level.ItemContainerGenerator.ContainerFromItem(step) is not TreeViewItem row)
            {
                FindPanel(level)?.BringIndexIntoViewPublic(level.Items.IndexOf(step));
                level.UpdateLayout();
                row = (level.ItemContainerGenerator.ContainerFromItem(step) as TreeViewItem)!;
                if (row is null) return;
            }
            level = row;
        }
        level.BringIntoView(new Rect(0, 0, 1, 28));
    }

    private static VirtualizingPanel? FindPanel(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as VirtualizingPanel ?? FindPanel(child)) is { } panel) return panel;
        }
        return null;
    }

    private void OnTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || FileTree.SelectedItem is not FileTreeNode { CanSelect: true } node) return;
        node.IsChecked = node.IsChecked == false;
        e.Handled = true;
    }
}
