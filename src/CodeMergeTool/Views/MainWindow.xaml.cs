using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CodeMergeTool.Controls;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using CodeMergeTool.Themes;
using CodeMergeTool.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace CodeMergeTool.Views;

public partial class MainWindow : Window
{
    private const double ColumnGap = 10;
    private const double MinWidthForExportTotals = 1100;
    /// <summary>Where the color of a spreading outline starts to fade, as a share of its radius.</summary>
    private const double WaveEdge = 0.7;
    private static readonly TimeSpan WaveTime = TimeSpan.FromMilliseconds(900);
    private static readonly TimeSpan FadeTime = TimeSpan.FromMilliseconds(250);
    private readonly MainViewModel _viewModel;
    private readonly SettingsStore _settings = App.Services.GetRequiredService<SettingsStore>();
    private readonly Dictionary<TextBlock, int> _figureColors = [];
    private readonly PlayfulEffects _tokensEffects;
    private readonly PlayfulEffects _outputFilesEffects;
    private double _settingsWidth = 300;
    private GridLength _previewWidth = new(6, GridUnitType.Star);

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _viewModel = App.Services.GetRequiredService<MainViewModel>();
        ShareFileRows(_settings.Current.ImportFilesShare);
        _tokensEffects = new PlayfulEffects(TokensNumber, () => CanPlayOn(TokensFigure));
        _outputFilesEffects = new PlayfulEffects(OutputFilesNumber, () => CanPlayOn(OutputFilesFigure));
        _viewModel.PropertyChanged += (_, e) =>
        {
            // Another selection or another setting gives these buttons something new to do.
            if (e.PropertyName == nameof(MainViewModel.IsPreviewOn)) ShowPreviewColumn();
            if (e.PropertyName is nameof(MainViewModel.OutputFiles) or nameof(MainViewModel.TotalCharacters))
                foreach (var button in new[] { CopyButton, ExportButton }) Sleepy.Wake(button);
        };
        _viewModel.RevealRequested += ScrollTreeTo;
        _viewModel.OutputRevealRequested += ScrollOutputListTo;
        _viewModel.PositionRequested += ContentBox.ShowAtTop;
        _viewModel.PreviewExtended += ContentBox.Append;
        ContentBox.MoreNeeded += _viewModel.ShowMorePreview;
        ShowPreviewColumn();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ThemeManager.ApplyTitleBar(this);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        MemoryTrimmer.TrimSoon();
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

    /// <summary>With the preview off, its column makes room for the files.</summary>
    private void ShowPreviewColumn()
    {
        var isOn = _viewModel.IsPreviewOn;
        if (!isOn && PreviewColumn.Width.Value > 0) _previewWidth = PreviewColumn.Width;
        PreviewColumn.MinWidth = isOn ? ColumnWidths.MinPreview : 0;
        PreviewColumn.Width = isOn ? _previewWidth : new GridLength(0);
        PreviewGap.Width = new GridLength(isOn ? ColumnGap : 0);
        if (ContentArea.ActualWidth > 0) FitSettings(ContentArea.ActualWidth);
    }

    private void FitSettings(double width) => SettingsColumn.Width = new GridLength(
        ColumnWidths.FitSettings(_settingsWidth, _viewModel.IsPreviewOn ? width - 2 * ColumnGap : width - ColumnGap + ColumnWidths.MinPreview));

    private void OnFilesBorderDrag(object sender, DragDeltaEventArgs e)
    {
        if (_viewModel.IsPreviewOn) { Columns = Columns.MoveFilesBorder(e.HorizontalChange, _settingsWidth); return; }
        _settingsWidth = Columns.MoveFilesBorderWithoutPreview(e.HorizontalChange).Settings;
        SettingsColumn.Width = new GridLength(_settingsWidth);
    }

    private void OnPreviewBorderDrag(object sender, DragDeltaEventArgs e)
    {
        Columns = Columns.MovePreviewBorder(e.HorizontalChange);
        _settingsWidth = SettingsColumn.Width.Value;
    }

    // The settings keep the chosen width, unless the window is too narrow for it.
    // This listens to the outer grid, because the grid of the columns itself reports a larger width once they overflow.
    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        FitSettings(e.NewSize.Width);
        ExportTotalsArea.Visibility = e.NewSize.Width >= MinWidthForExportTotals ? Visibility.Visible : Visibility.Collapsed;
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

    private bool CanPlayOn(Panel figure) => IsActive && _viewModel.HasProject && !figure.IsMouseOver;

    /// <summary>The areas where the user can change a total, after the outline of the total itself.</summary>
    private Border[] OutlinesOf(object figure) => figure == TokensFigure
        ? [TokensOutline, ImportOutline, OutputOutline, FormatOutline, LeaveOutOutline]
        : [OutputFilesOutline, OutputOutline, SizeOutline];

    private void OnFigureEnter(object sender, MouseEventArgs e)
    {
        (sender == TokensFigure ? _tokensEffects : _outputFilesEffects).Stop();
        OutlineSources((Panel)sender);
    }

    /// <summary>Spreads the color of a total from the total to the areas that change it. Each one shakes once when it arrives; the total stands still.</summary>
    private void OutlineSources(Panel figure)
    {
        if (!_figureColors.TryGetValue(figure == TokensFigure ? TokensNumber : OutputFilesNumber, out var number)) return;
        var color = ((SolidColorBrush)FindResource($"FigureBrush{number}")).Color;
        var middle = new Point(figure.ActualWidth / 2, figure.ActualHeight / 2);
        var areas = OutlinesOf(figure).Select(area => (Area: area, Center: figure.TranslatePoint(middle, area))).ToList();
        // One wave for all areas, so the ones nearby get their outline first.
        var reach = areas.Max(x => Distance(x.Center, x.Area, farthest: true)) / WaveEdge;

        foreach (var (area, center) in areas)
        {
            var wave = new RadialGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute, Center = center, GradientOrigin = center, RadiusX = reach, RadiusY = reach,
                GradientStops = { new GradientStop(color, WaveEdge), new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1) }
            };
            area.BorderBrush = wave;
            if (!SystemParameters.ClientAreaAnimation) continue;

            var spread = new DoubleAnimation(0, reach, WaveTime);
            wave.BeginAnimation(RadialGradientBrush.RadiusXProperty, spread);
            wave.BeginAnimation(RadialGradientBrush.RadiusYProperty, spread);
            if (area != figure.Parent) Shake(area, WaveTime * (Distance(center, area, farthest: false) / reach));
        }
    }

    private void OnFigureLeave(object sender, MouseEventArgs e)
    {
        foreach (var area in OutlinesOf(sender))
        {
            (area.RenderTransform as TranslateTransform)?.BeginAnimation(TranslateTransform.XProperty, null);
            if (area.BorderBrush is RadialGradientBrush { IsFrozen: false } wave) wave.BeginAnimation(Brush.OpacityProperty, new DoubleAnimation(0, FadeTime));
        }
    }

    /// <summary>Distance from a point to the farthest or the nearest place of an area.</summary>
    private static double Distance(Point from, FrameworkElement area, bool farthest)
    {
        static double Along(double at, double length, bool farthest) =>
            farthest ? Math.Max(Math.Abs(at), Math.Abs(length - at)) : Math.Abs(at - Math.Clamp(at, 0, length));
        return new Vector(Along(from.X, area.ActualWidth, farthest), Along(from.Y, area.ActualHeight, farthest)).Length;
    }

    /// <summary>Shakes an area once. It ends where it began, and nothing around it moves.</summary>
    private static void Shake(Border area, TimeSpan delay)
    {
        if (area.RenderTransform is not TranslateTransform { IsFrozen: false } shift) area.RenderTransform = shift = new TranslateTransform();
        var shake = new DoubleAnimationUsingKeyFrames { BeginTime = delay, Duration = TimeSpan.FromMilliseconds(400), FillBehavior = FillBehavior.Stop };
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
