using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CodeMergeTool.Services;
using CodeMergeTool.Themes;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CodeMergeTool.Controls;

/// <summary>Shows text read-only and colors the code in it. The text appears at once; its colors follow when they are ready.</summary>
public sealed class CodeViewer : TextEditor
{
    public static readonly DependencyProperty CodeProperty = DependencyProperty.Register(nameof(Code), typeof(string), typeof(CodeViewer),
        new PropertyMetadata("", (viewer, _) => ((CodeViewer)viewer).ShowCode()));

    /// <summary>Set this before <see cref="Code"/>. Spans may lie beyond the text that is there so far.</summary>
    public static readonly DependencyProperty SpansProperty = DependencyProperty.Register(nameof(Spans), typeof(IReadOnlyList<CodeSpan>), typeof(CodeViewer),
        new PropertyMetadata(Array.Empty<CodeSpan>()));

    private const int ColorStep = 20_000;
    private const int ColorAhead = 10_000;
    private readonly LineColorizer _colorizer = new();
    private List<SpanProgress> _progress = [];
    private bool _isColoring;
    private bool _isCheckPlanned;

    /// <summary>Asks for the text that follows, when the view comes near the end of what is there.</summary>
    public event Action? MoreNeeded;

    public CodeViewer()
    {
        IsReadOnly = true;
        Options.EnableHyperlinks = Options.EnableEmailHyperlinks = Options.EnableTextDragDrop = false;
        Options.AllowScrollBelowDocument = false;
        TextArea.Caret.CaretBrush = Brushes.Transparent;
        TextArea.SelectionForeground = null;
        TextArea.SelectionBorder = null;
        TextArea.SelectionCornerRadius = 2;
        TextArea.TextView.LineTransformers.Add(_colorizer);
        Loaded += (_, _) => ThemeManager.Changed += ColorAfresh;
        Unloaded += (_, _) => ThemeManager.Changed -= ColorAfresh;
        TextArea.TextView.VisualLinesChanged += (_, _) => CheckViewLater();
        TextArea.TextView.ScrollOffsetChanged += (_, _) => CheckViewLater();
    }

    public string Code { get => (string)GetValue(CodeProperty); set => SetValue(CodeProperty, value); }
    public IReadOnlyList<CodeSpan> Spans { get => (IReadOnlyList<CodeSpan>)GetValue(SpansProperty); set => SetValue(SpansProperty, value); }

    /// <summary>Position in the text at a point of this control, or -1 where there is no text.</summary>
    public int PositionAt(Point point) => GetPositionFromPoint(point) is { } place ? Document.GetOffset(place.Location) : -1;

    /// <summary>Scrolls the line that holds a position to the top.</summary>
    public void ShowAtTop(int position)
    {
        UpdateLayout();
        ScrollToVerticalOffset(TextArea.TextView.GetVisualTopByDocumentLine(Document.GetLineByOffset(position).LineNumber));
    }

    /// <summary>Adds text at the end and leaves the view where it is.</summary>
    public void Append(string text)
    {
        Document.Insert(Document.TextLength, text);
        CheckViewLater();
    }

    private void ShowCode()
    {
        // A new document also drops the undo history and the selection of the old one.
        Document = new TextDocument(Code) { UndoStack = { SizeLimit = 0 } };
        ScrollToHome();
        ColorAfresh();
    }

    private void ColorAfresh()
    {
        _progress = Spans.Select(x => new SpanProgress(x)).ToList();
        _colorizer.Lines = [];
        CheckViewLater();
    }

    /// <summary>Waits until the layout is done, because the text must not change during it.</summary>
    private void CheckViewLater()
    {
        if (_isCheckPlanned) return;
        _isCheckPlanned = true;
        Dispatcher.InvokeAsync(() =>
        {
            _isCheckPlanned = false;
            var view = TextArea.TextView;
            if (Document.TextLength == 0 || !view.VisualLinesValid || view.VisualLines.Count == 0) return;
            if (IsNearEnd(view)) MoreNeeded?.Invoke();
            ColorView();
        }, DispatcherPriority.Background);
    }

    private bool IsNearEnd(TextView view)
    {
        // The text can end within a very long line. Its height, which counts the rows it is drawn in, is only known once it is in view.
        if (Document.GetCharAt(Document.TextLength - 1) != '\n')
            return view.VisualLines[^1].LastDocumentLine.LineNumber == Document.LineCount && VerticalOffset + 1.5 * ViewportHeight >= ExtentHeight;
        return VerticalOffset + 3 * ViewportHeight >= ExtentHeight;
    }

    /// <summary>Colors what is in view and a little after it, in short steps, so that a long text costs no more than what is read.</summary>
    private async void ColorView()
    {
        if (_isColoring) return;
        _isColoring = true;
        try
        {
            while (NextToColor() is var (span, text))
            {
                var (lines, dark) = (_colorizer.Lines, ThemeManager.IsDark);
                foreach (var (start, runs) in await Task.Run(() => CodeColorizer.Colorize(text, span, dark))) lines[start] = runs;
                TextArea.TextView.Redraw();
            }
        }
        // Colors are an extra: a grammar that fails leaves the text plain.
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); _progress = []; }
        finally { _isColoring = false; }
    }

    private (SpanProgress Span, string Text)? NextToColor()
    {
        var view = TextArea.TextView;
        if (!view.VisualLinesValid || view.VisualLines.Count == 0) return null;
        var first = view.VisualLines[0].FirstDocumentLine.Offset;
        var last = Math.Min(Document.TextLength, view.VisualLines[^1].LastDocumentLine.EndOffset + ColorAhead);
        // The nearest to done goes first: far into a large file, the colors take a while, and the small files beside it should not wait.
        var waiting = _progress.TakeWhile(x => x.Span.Start < last).Where(x => x.Span.End > first && x.Position < Math.Min(last, x.Span.End));
        foreach (var span in waiting.OrderBy(x => Math.Min(last, x.Span.End) - x.Position))
        {
            var line = Document.GetLineByOffset(Math.Min(last, span.Position + ColorStep));
            var end = Math.Min(span.Span.End, line.EndOffset + line.DelimiterLength);
            // The rest of this line is still to come. It is too long to color, but the lines after it are not.
            if (end == Document.TextLength && end < span.Span.End && line.DelimiterLength == 0) end = line.Offset;
            if (end > span.Position) return (span, Document.GetText(span.Position, end - span.Position));
        }
        return null;
    }

    private sealed class LineColorizer : DocumentColorizingTransformer
    {
        private readonly Dictionary<string, Brush> _brushes = [];

        /// <summary>By where each line starts in the text.</summary>
        public Dictionary<int, List<ColorRun>> Lines { get; set; } = [];

        protected override void ColorizeLine(DocumentLine line)
        {
            if (!Lines.TryGetValue(line.Offset, out var runs)) return;
            foreach (var run in runs)
                ChangeLinePart(line.Offset + run.Start, Math.Min(line.EndOffset, line.Offset + run.Start + run.Length), element =>
                {
                    if (run.Color is not null) element.TextRunProperties.SetForegroundBrush(BrushFor(run.Color));
                    if (!run.IsBold && !run.IsItalic) return;
                    var face = element.TextRunProperties.Typeface;
                    element.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, run.IsItalic ? FontStyles.Italic : face.Style,
                        run.IsBold ? FontWeights.Bold : face.Weight, face.Stretch));
                });
        }

        private Brush BrushFor(string color)
        {
            if (_brushes.TryGetValue(color, out var brush)) return brush;
            brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return _brushes[color] = brush;
        }
    }
}
