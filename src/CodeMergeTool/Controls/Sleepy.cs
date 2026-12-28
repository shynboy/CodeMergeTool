using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace CodeMergeTool.Controls;

/// <summary>
/// Puts a drowsy face on the corner of a button that nobody uses for a while, and later one that is fast asleep.
/// Pressing the button, running its command in another way, or pointing at it wakes it up.
/// </summary>
public static class Sleepy
{
    /// <summary>Seconds without use until the button gets drowsy.</summary>
    public static readonly DependencyProperty DrowsyAfterProperty = DependencyProperty.RegisterAttached("DrowsyAfter", typeof(double), typeof(Sleepy));

    /// <summary>Seconds without use until the button falls asleep. A value here turns the faces on.</summary>
    public static readonly DependencyProperty AsleepAfterProperty = DependencyProperty.RegisterAttached("AsleepAfter", typeof(double), typeof(Sleepy),
        new PropertyMetadata((button, _) => GetSleeper((ButtonBase)button)));

    private static readonly DependencyProperty SleeperProperty = DependencyProperty.RegisterAttached("Sleeper", typeof(Sleeper), typeof(Sleepy));

    public static double GetDrowsyAfter(DependencyObject button) => (double)button.GetValue(DrowsyAfterProperty);
    public static void SetDrowsyAfter(DependencyObject button, double value) => button.SetValue(DrowsyAfterProperty, value);
    public static double GetAsleepAfter(DependencyObject button) => (double)button.GetValue(AsleepAfterProperty);
    public static void SetAsleepAfter(DependencyObject button, double value) => button.SetValue(AsleepAfterProperty, value);

    public static void Wake(ButtonBase button) => GetSleeper(button).Wake();

    private static Sleeper GetSleeper(ButtonBase button)
    {
        if (button.GetValue(SleeperProperty) is Sleeper sleeper) return sleeper;
        button.SetValue(SleeperProperty, sleeper = new Sleeper(button));
        return sleeper;
    }

    private sealed class Sleeper
    {
        private readonly ButtonBase _button;
        private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
        private int _idleSeconds;
        private string? _shown;
        private FaceAdorner? _face;

        public Sleeper(ButtonBase button)
        {
            _button = button;
            _timer.Tick += (_, _) => PassSecond();
            button.Loaded += (_, _) => _timer.Start();
            button.Unloaded += (_, _) => { _timer.Stop(); Wake(); };
            button.Click += (_, _) => Wake();
            button.MouseEnter += (_, _) => Wake();
            button.IsEnabledChanged += (_, _) => Wake();
            // Shortcuts, and other buttons with the same command, count as use too.
            var command = DependencyPropertyDescriptor.FromProperty(ButtonBase.CommandProperty, typeof(ButtonBase));
            INotifyPropertyChanged? watched = null;
            void Watch()
            {
                if (watched is not null) watched.PropertyChanged -= OnCommandChanged;
                watched = button.Command as INotifyPropertyChanged;
                if (watched is not null) watched.PropertyChanged += OnCommandChanged;
            }
            command.AddValueChanged(button, (_, _) => Watch());
            Watch();
        }

        public void Wake()
        {
            _idleSeconds = 0;
            Show(null);
        }

        private void OnCommandChanged(object? sender, PropertyChangedEventArgs e) => Wake();

        private void PassSecond()
        {
            // Time only counts while the button could be used.
            if (!_button.IsEnabled || !_button.IsVisible || _button.IsMouseOver || Window.GetWindow(_button) is not { IsActive: true }) return;
            _idleSeconds++;
            Show(_idleSeconds >= GetAsleepAfter(_button) ? "AsleepFace" : _idleSeconds >= GetDrowsyAfter(_button) ? "DrowsyFace" : null);
        }

        private void Show(string? face)
        {
            if (face == _shown || AdornerLayer.GetAdornerLayer(_button) is not { } layer) return;
            _shown = face;
            if (_face is not null) layer.Remove(_face);
            _face = face is null ? null : new FaceAdorner(_button, (DataTemplate)_button.FindResource(face));
            if (_face is not null) layer.Add(_face);
        }
    }

    /// <summary>Draws the face over the top right corner, so the button itself stays as it is.</summary>
    private sealed class FaceAdorner : Adorner
    {
        private readonly ContentPresenter _face;

        public FaceAdorner(UIElement button, DataTemplate face) : base(button)
        {
            IsHitTestVisible = false;
            _face = new ContentPresenter { ContentTemplate = face, Content = "" };
            AddVisualChild(_face);
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _face;

        protected override Size MeasureOverride(Size constraint)
        {
            _face.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return AdornedElement.RenderSize;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            // Farther out on a small button, to leave its icon free.
            var outside = finalSize.Width < 60 ? 10 : 6;
            _face.Arrange(new Rect(new Point(finalSize.Width - _face.DesiredSize.Width + outside, -outside), _face.DesiredSize));
            return finalSize;
        }
    }
}
