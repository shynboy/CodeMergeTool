using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodeMergeTool.Controls;

/// <summary>A pair of eyes for inside a button. They open when nobody has pointed at the button for a while, and follow the mouse until someone does.</summary>
public sealed class WatchingEyes : FrameworkElement
{
    private static readonly DependencyPropertyKey IsWatchingKey = DependencyProperty.RegisterReadOnly(nameof(IsWatching), typeof(bool), typeof(WatchingEyes),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty IsWatchingProperty = IsWatchingKey.DependencyProperty;

    private static readonly TimeSpan OpenAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LookEvery = TimeSpan.FromMilliseconds(40);
    private static readonly Size Eye = new(5.5, 7);
    private const double Pupil = 2.7;
    private const double Outline = 1;
    /// <summary>At this distance the pupils reach the edge of the eyes.</summary>
    private const double FullTurnAt = 60;
    private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x21)));
    private static readonly Pen Edge = new(Dark, Outline);

    private readonly DispatcherTimer _timer = new();
    private ButtonBase? _button;
    private Point _mouse;

    public WatchingEyes()
    {
        Width = 4 * Eye.Width + 2;
        Height = 2 * Eye.Height + Outline;
        IsHitTestVisible = false;
        _timer.Tick += (_, _) => Look();
        Loaded += (_, _) => Watch(FindButton());
        Unloaded += (_, _) => Watch(null);
    }

    /// <summary>True while the eyes are open.</summary>
    public bool IsWatching { get => (bool)GetValue(IsWatchingProperty); private set => SetValue(IsWatchingKey, value); }

    private ButtonBase? FindButton()
    {
        DependencyObject? parent = this;
        while (parent is not null and not ButtonBase) parent = VisualTreeHelper.GetParent(parent);
        return parent as ButtonBase;
    }

    private void Watch(ButtonBase? button)
    {
        if (_button is not null) { _button.MouseEnter -= OnMouse; _button.MouseLeave -= OnMouse; _button.IsEnabledChanged -= OnUse; }
        _button = button;
        if (button is not null) { button.MouseEnter += OnMouse; button.MouseLeave += OnMouse; button.IsEnabledChanged += OnUse; }
        Close();
    }

    private void OnMouse(object sender, RoutedEventArgs e) => Close();
    private void OnUse(object sender, DependencyPropertyChangedEventArgs e) => Close();

    /// <summary>Closes the eyes. The wait starts over, unless the mouse is still on the button or the button cannot be used.</summary>
    private void Close()
    {
        IsWatching = false;
        _timer.Stop();
        if (_button is not { IsEnabled: true, IsMouseOver: false }) return;
        _timer.Interval = OpenAfter;
        _timer.Start();
    }

    private void Look()
    {
        if (!SystemParameters.ClientAreaAnimation || !IsVisible || Window.GetWindow(this) is not { } window || window.WindowState == WindowState.Minimized) return;
        // Asks Windows, because the window itself only hears of the mouse while it is inside.
        if (!GetCursorPos(out var place)) return;
        var mouse = PointFromScreen(new Point(place.X, place.Y));
        if (IsWatching && mouse == _mouse) return;
        _mouse = mouse;
        _timer.Interval = LookEvery;
        IsWatching = true;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (!IsWatching) return;
        foreach (var side in new[] { -1, 1 })
        {
            var center = new Point(ActualWidth / 2 + side * (Eye.Width + 0.5), ActualHeight / 2);
            drawing.DrawEllipse(Brushes.White, Edge, center, Eye.Width, Eye.Height);
            var gaze = _mouse - center;
            var turn = Math.Min(1, gaze.Length / FullTurnAt);
            if (gaze.Length > 0) gaze.Normalize();
            var pupil = center + new Vector(gaze.X * (Eye.Width - Pupil - Outline), gaze.Y * (Eye.Height - Pupil - Outline)) * turn;
            drawing.DrawEllipse(Dark, null, pupil, Pupil, Pupil);
        }
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint { public int X, Y; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out ScreenPoint place);
}
