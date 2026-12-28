using System.IO;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace CodeMergeTool.Services;

/// <summary>A stretch of a text that is the content of one file. The file name tells its language.</summary>
public readonly record struct CodeSpan(int Start, int End, string FileName);

/// <param name="Start">Position within the line.</param>
/// <param name="Color">As #RRGGBB, or null for the usual text color.</param>
public readonly record struct ColorRun(int Start, int Length, string? Color, bool IsBold, bool IsItalic);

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
    private static readonly Dictionary<bool, (RegistryOptions Options, Registry Registry)> Registries = [];

    /// <summary>Colors every span in a text. Lines are counted from 1; lines without colors are left out.</summary>
    public static Dictionary<int, List<ColorRun>> Colorize(string text, IReadOnlyList<CodeSpan> spans, bool dark, CancellationToken token)
    {
        lock (Gate)
        {
            if (!Registries.TryGetValue(dark, out var themed))
            {
                var options = new RegistryOptions(dark ? ThemeName.DarkPlus : ThemeName.LightPlus);
                Registries[dark] = themed = (options, new Registry(options));
            }
            var theme = themed.Registry.GetTheme();
            var lines = new Dictionary<int, List<ColorRun>>();
            int position = 0, number = 1;
            foreach (var span in spans)
            {
                number += text.AsSpan(position, span.Start - position).Count('\n');
                position = span.Start;
                if (LoadGrammar(themed.Options, themed.Registry, span.FileName) is not { } grammar) continue;

                IStateStack? state = null;
                while (position < span.End)
                {
                    token.ThrowIfCancellationRequested();
                    var end = text.IndexOf('\n', position, span.End - position);
                    var next = end < 0 ? span.End : end + 1;
                    var length = (end < 0 ? span.End : end) - position;
                    if (length > 0 && text[position + length - 1] == '\r') length--;
                    if (length <= MaxLineLength)
                    {
                        var result = grammar.TokenizeLine(new LineText(text.AsMemory(position, length)), state, MaxLineTime);
                        state = result.RuleStack;
                        var runs = result.Tokens.Select(x => ToRun(theme, x, length)).Where(x => x.Length > 0 && (x.Color is not null || x.IsBold || x.IsItalic)).ToList();
                        if (runs.Count > 0) lines[number] = runs;
                    }
                    if (end >= 0) number++;
                    position = next;
                }
            }
            return lines;
        }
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
        return new ColorRun(start, length, color == 0 ? null : theme.GetColor(color),
            style > 0 && style.HasFlag(FontStyle.Bold), style > 0 && style.HasFlag(FontStyle.Italic));
    }
}
