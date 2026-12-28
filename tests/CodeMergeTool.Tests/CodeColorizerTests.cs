using CodeMergeTool.Services;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class CodeColorizerTests
{
    private static string? ColorOf(string text, string word, IReadOnlyList<CodeSpan> spans, bool dark = false)
    {
        var position = text.IndexOf(word, StringComparison.Ordinal);
        var start = position == 0 ? 0 : text.LastIndexOf('\n', position - 1) + 1;
        var lines = spans.SelectMany(x => CodeColorizer.Colorize(text[x.Start..x.End], new SpanProgress(x), dark)).ToDictionary(x => x.Key, x => x.Value);
        return lines.GetValueOrDefault(start)?
            .Where(x => x.Start <= position - start && x.Start + x.Length > position - start).Select(x => x.Color).FirstOrDefault();
    }

    [Theory]
    [InlineData("a.cs", "// note\r\npublic class A {}", "class")]
    [InlineData("a.ts", "const x: number = 1;", "const")]
    [InlineData("a.py", "def f():\n    pass", "def")]
    [InlineData("a.xaml", "<Grid Margin=\"1\"/>", "Grid")]
    [InlineData("a.yml", "name: x", "name")]
    [InlineData("App.vue", "<div>x</div>", "div")]
    public void CodeIsColoredByItsLanguage(string name, string text, string word)
    {
        var light = ColorOf(text, word, [new CodeSpan(0, text.Length, name)]);
        var dark = ColorOf(text, word, [new CodeSpan(0, text.Length, name)], dark: true);
        Assert.NotNull(light);
        Assert.NotEqual(light, dark);
    }

    [Fact]
    public void EachSpanStartsAfreshAndTextBetweenStaysPlain()
    {
        const string first = "/* never closed", heading = "\nclass heading\n", second = "class B {}";
        var text = first + heading + second + "\nclass after";
        var start = first.Length + heading.Length;
        CodeSpan[] spans = [new(0, first.Length, "a.cs"), new(start, start + second.Length, "b.cs")];
        Assert.NotNull(ColorOf(text, "never", spans));
        Assert.Null(ColorOf(text, "class heading", spans));
        Assert.Null(ColorOf(text, "class after", spans));
        Assert.Equal(ColorOf("class B {}", "class", [new CodeSpan(0, 10, "b.cs")]), ColorOf(text, "class B", spans));
    }

    [Fact]
    public void UnknownLanguagesAndVeryLongLinesStayPlain()
    {
        Assert.Empty(CodeColorizer.Colorize("class A", new SpanProgress(new CodeSpan(0, 7, "notes.unknown")), false));
        var text = "var a = 1;" + new string(' ', 6000) + "\nvar b;";
        Assert.Equal([text.IndexOf('\n') + 1], CodeColorizer.Colorize(text, new SpanProgress(new CodeSpan(0, text.Length, "a.js")), false).Keys);
    }

    [Fact]
    public void ColoringInStepsEqualsColoringAtOnce()
    {
        const string before = "plain\n", first = "class A {\n  /* a comment\n", second = "  goes on */\n  int x;\n}";
        var span = new CodeSpan(before.Length, before.Length + first.Length + second.Length, "a.cs");
        var whole = CodeColorizer.Colorize(first + second, new SpanProgress(span), false);

        var progress = new SpanProgress(span);
        var steps = CodeColorizer.Colorize(first, progress, false);
        Assert.Equal(span.Start + first.Length, progress.Position);
        foreach (var line in CodeColorizer.Colorize(second, progress, false)) steps.Add(line.Key, line.Value);
        Assert.Equal(span.End, progress.Position);

        Assert.Equal(whole.Keys, steps.Keys);
        Assert.All(whole, x => Assert.Equal(x.Value, steps[x.Key]));
    }
}
