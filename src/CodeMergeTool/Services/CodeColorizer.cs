using System.IO;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace CodeMergeTool.Services;

/// <summary>A stretch of a text that is the content of one file. The file name tells its language.</summary>
public readonly record struct CodeSpan(int Start, int End, string FileName);

/// <summary>How far a span has been colored. Each line depends on the ones before it in the span.</summary>
public sealed class SpanProgress(CodeSpan span)
{
    public CodeSpan Span { get; } = span;
    public int Position { get; internal set; } = span.Start;
    internal IStateStack? State { get; set; }
}

/// <param name="Start">Position within the line. Small numbers do, because longer lines are not colored, and a long text has very many runs.</param>
/// <param name="Color">As #RRGGBB, or null for the usual text color.</param>
public readonly record struct ColorRun(ushort Start, ushort Length, string? Color, bool IsBold, bool IsItalic);

/// <summary>Colors code with the grammars and the default light and dark themes of VS Code.</summary>
public static class CodeColorizer
{
    /// <summary>Longer lines are mostly generated code. They stay plain, because coloring and drawing them is slow.</summary>
    private const int MaxLineLength = 5000;
    /// <summary>Generous, because the first line of a language also waits for its grammar to compile.</summary>
    private static readonly TimeSpan MaxLineTime = TimeSpan.FromSeconds(5);

    /// <summary>Extensions that the grammars do not list, with one that stands for a close language.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        [".resx"] = ".xml", [".config"] = ".xml", [".slnx"] = ".xml", [".uxml"] = ".xml", [".vue"] = ".html", [".svelte"] = ".html",
        [".uss"] = ".css", [".asmdef"] = ".json", [".meta"] = ".yaml", [".unity"] = ".yaml", [".prefab"] = ".yaml", [".asset"] = ".yaml", [".env"] = ".ini"
    };

    // Grammars keep state while they load and run, so one text is colored at a time.
    private static readonly Lock Gate = new();
    // The grammars in use take tens of megabytes, so only those of the current theme are kept.
    private static (bool Dark, RegistryOptions Options, Registry Registry)? _loaded;

    /// <summary>Lets go of the grammars. The next text to color loads them again.</summary>
    public static void Unload()
    {
        lock (Gate) _loaded = null;
    }

    /// <summary>
    /// Colors the next lines of a span and moves its progress past them. The result holds the lines that have colors, by where they start in the whole text.
    /// </summary>
    /// <param name="text">Whole lines of the span, from its progress on.</param>
    public static Dictionary<int, ColorRun[]> Colorize(string text, SpanProgress span, bool dark, CancellationToken token = default)
    {
        lock (Gate)
        {
            if (_loaded is not { } themed || themed.Dark != dark)
            {
                var options = new RegistryOptions(dark ? ThemeName.DarkPlus : ThemeName.LightPlus);
                _loaded = themed = (dark, options, new Registry(options));
            }
            var lines = new Dictionary<int, ColorRun[]>();
            if (LoadGrammar(themed.Options, themed.Registry, span.Span.FileName) is not { } grammar)
            {
                span.Position = span.Span.End;
                return lines;
            }

            var theme = themed.Registry.GetTheme();
            var origin = span.Position;
            var position = 0;
            while (position < text.Length)
            {
                token.ThrowIfCancellationRequested();
                var end = text.IndexOf('\n', position);
                var next = end < 0 ? text.Length : end + 1;
                var length = (end < 0 ? text.Length : end) - position;
                if (length > 0 && text[position + length - 1] == '\r') length--;
                if (length <= MaxLineLength)
                {
                    var result = grammar.TokenizeLine(new LineText(text.AsMemory(position, length)), span.State, MaxLineTime);
                    span.State = result.RuleStack;
                    var runs = JoinRuns(result.Tokens.Select(x => ToRun(theme, x, length)));
                    if (runs.Length > 0) lines[origin + position] = runs;
                }
                position = next;
                span.Position = origin + position;
            }
            return lines;
        }
    }

    /// <summary>Leaves out what looks like usual text, and makes one run of neighbors that look the same.</summary>
    private static ColorRun[] JoinRuns(IEnumerable<ColorRun> runs)
    {
        var joined = new List<ColorRun>();
        foreach (var run in runs)
        {
            if (run.Length == 0 || run is { Color: null, IsBold: false, IsItalic: false }) continue;
            if (joined.Count > 0 && joined[^1] is var last && last.Start + last.Length == run.Start && last with { Start = run.Start, Length = run.Length } == run)
                joined[^1] = last with { Length = (ushort)(last.Length + run.Length) };
            else joined.Add(run);
        }
        return joined.ToArray();
    }

    private static IGrammar? LoadGrammar(RegistryOptions options, Registry registry, string fileName)
    {
        var extension = Path.GetFileName(fileName).Equals("Dockerfile", StringComparison.OrdinalIgnoreCase) ? ".dockerfile" : Path.GetExtension(fileName).ToLowerInvariant();
        extension = Aliases.GetValueOrDefault(extension, extension);
        return options.GetLanguageByExtension(extension) is { } language ? registry.LoadGrammar(options.GetScopeByLanguageId(language.Id)) : null;
    }

    private static ColorRun ToRun(Theme theme, IToken token, int lineLength)
    {
        var start = Math.Min(token.StartIndex, lineLength);
        var length = Math.Min(token.EndIndex, lineLength) - start;
        var color = 0;
        var style = FontStyle.NotSet;
        foreach (var rule in theme.Match(token.Scopes))
        {
            if (color == 0 && rule.foreground > 0) color = rule.foreground;
            if (style == FontStyle.NotSet && rule.fontStyle > 0) style = rule.fontStyle;
        }
        return new ColorRun((ushort)start, (ushort)length, color == 0 ? null : theme.GetColor(color),
            style > 0 && style.HasFlag(FontStyle.Bold), style > 0 && style.HasFlag(FontStyle.Italic));
    }
}
