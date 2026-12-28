using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CodeMergeTool.Controls;

/// <summary>Draws the eye to an element with a short random effect every 4 to 5 seconds. It stands still while someone points at it.</summary>
public sealed class PlayfulEffects
{
    private static readonly TimeSpan Length = TimeSpan.FromMilliseconds(700);

    /// <summary>Each effect moves one value away from its rest and back.</summary>
    private static readonly (string Property, double[] Values)[][] Effects =
    [
        [("RenderTransform.Children[2].Y", [0, -7, 0, -3, 0])],
        [("RenderTransform.Children[0].ScaleX", [1, 1.15, 0.97, 1]), ("RenderTransform.Children[0].ScaleY", [1, 1.15, 0.97, 1])],
        [("RenderTransform.Children[1].Angle", [0, -6, 5, -3, 1, 0])],
        [("RenderTransform.Children[2].X", [0, -4, 4, -3, 2, 0])],
        [("RenderTransform.Children[0].ScaleX", [1, 0, 1])],
        [("Opacity", [1, 0.25, 1, 0.4, 1])]
    ];

    private readonly FrameworkElement _element;
    private readonly Func<bool> _canPlay;
    private readonly DispatcherTimer _timer = new();
    private Storyboard? _playing;
    private int _last = -1;

    public PlayfulEffects(FrameworkElement element, Func<bool> canPlay)
    {
        (_element, _canPlay) = (element, canPlay);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new RotateTransform(), new TranslateTransform() } };
        _timer.Interval = NextPause();
        _timer.Tick += (_, _) =>
        {
            _timer.Interval = NextPause();
            if (SystemParameters.ClientAreaAnimation && _canPlay()) Play();
        };
        _timer.Start();
    }

    /// <summary>Puts the element back at rest at once.</summary>
    public void Stop()
    {
        // Removing it also frees its clocks. Stopping alone would keep those of every effect ever played.
        _playing?.Remove(_element);
        _playing = null;
    }

    private static TimeSpan NextPause() => TimeSpan.FromSeconds(4 + Random.Shared.NextDouble());

    private void Play()
    {
        Stop();
        // Never the same one twice in a row.
        _last = (_last + Random.Shared.Next(1, Effects.Length)) % Effects.Length;
        _playing = new Storyboard { FillBehavior = FillBehavior.Stop };
        foreach (var (property, values) in Effects[_last])
        {
            var move = new DoubleAnimationUsingKeyFrames { Duration = Length };
            foreach (var value in values) move.KeyFrames.Add(new EasingDoubleKeyFrame(value) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
            Storyboard.SetTargetProperty(move, new PropertyPath(property));
            _playing.Children.Add(move);
        }
        _playing.Begin(_element, isControllable: true);
    }
}
