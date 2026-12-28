using System.Windows;
using System.Windows.Media;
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

    /// <summary>Set this before <see cref="Code"/>.</summary>
    public static readonly DependencyProperty SpansProperty = DependencyProperty.Register(nameof(Spans), typeof(IReadOnlyList<CodeSpan>), typeof(CodeViewer),
        new PropertyMetadata(Array.Empty<CodeSpan>()));

    private readonly LineColorizer _colorizer = new();
    private CancellationTokenSource? _coloring;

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
        Loaded += (_, _) => ThemeManager.Changed += ColorCode;
        Unloaded += (_, _) => ThemeManager.Changed -= ColorCode;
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

    private void ShowCode()
    {
        _colorizer.Lines = [];
        // A new document also drops the undo history and the selection of the old one.
        Document = new TextDocument(Code) { UndoStack = { SizeLimit = 0 } };
        ScrollToHome();
        ColorCode();
    }

    private async void ColorCode()
    {
        _coloring?.Cancel();
        var (code, spans, dark) = (Code, Spans, ThemeManager.IsDark);
        if (code.Length == 0 || spans.Count == 0) { _coloring = null; return; }
        var coloring = _coloring = new CancellationTokenSource();
        try
        {
            var lines = await Task.Run(() => CodeColorizer.Colorize(code, spans, dark, coloring.Token), coloring.Token);
            if (_coloring != coloring) return;
            _colorizer.Lines = lines;
            TextArea.TextView.Redraw();
        }
        catch (OperationCanceledException) { }
        // Colors are an extra: a grammar that fails leaves the text plain.
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }

    private sealed class LineColorizer : DocumentColorizingTransformer
    {
        private readonly Dictionary<string, Brush> _brushes = [];

        public Dictionary<int, List<ColorRun>> Lines { get; set; } = [];

        protected override void ColorizeLine(DocumentLine line)
        {
            if (!Lines.TryGetValue(line.LineNumber, out var runs)) return;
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
