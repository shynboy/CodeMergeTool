using System.Text.RegularExpressions;
using System.IO;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class MergeFormatTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("CodeMergeTool-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ExportSettings Settings(OutputFormat format, int? limit = null, bool structure = false) => new(
        [new SourceFolder(_root, "Demo")], Path.Combine(_root, "out"), "Merged", limit is null ? ExportMode.SingleFile : ExportMode.SizeLimit,
        limit ?? 0, 1, format, structure);

    private FileTreeNode AddFile(string name, string content)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        var facts = FileInspector.Inspect(path, CancellationToken.None);
        return new FileTreeNode(Path.GetFileName(name), path, false)
        { CharacterCount = facts.Characters, NonAsciiCount = facts.NonAsciiCharacters, BacktickRun = facts.BacktickRun };
    }

    private static async Task<IReadOnlyList<string>> Build(IReadOnlyList<FileTreeNode> files, ExportSettings settings) =>
        (await new ExportService(NullLogger<ExportService>.Instance)
            .BuildAsync(files, settings, new Progress<ExportProgress>(), CancellationToken.None)).Parts;

    [Fact]
    public async Task MarkdownUsesRelativePathsAndAFenceLongerThanTheContent()
    {
        var code = AddFile("src/a.cs", "class A {}");
        var doc = AddFile("README.md", "```js\nx\n```");
        var text = Assert.Single(await Build([doc, code], Settings(OutputFormat.Markdown, structure: true)));

        Assert.DoesNotContain(_root, text);
        Assert.Contains("```text\n├── src/\n│   └── a.cs\n└── README.md\n```\n", text);
        Assert.Contains("\n## src/a.cs\n\n```csharp\nclass A {}\n```\n", text);
        Assert.Contains("\n````markdown\n```js\nx\n```\n````\n", text);
    }

    [Fact]
    public async Task WholeFilesStayTogetherWhenTheyFitInAPart()
    {
        var files = Enumerable.Range(0, 5).Select(i => AddFile($"f{i}.cs", new string((char)('p' + i), 400))).ToList();
        var parts = await Build(files, Settings(OutputFormat.Text, 1400));
        Assert.Equal(3, parts.Count);
        Assert.All(parts, x => Assert.DoesNotContain("(continued)", x));
    }

    [Fact]
    public async Task EstimateAgreesWithOutputAndPartsStayWithinTheLimit()
    {
        var random = new Random(7);
        for (var round = 0; round < 60; round++)
        {
            var files = Enumerable.Range(0, random.Next(1, 8))
                .Select(i => AddFile($"d{i % 3}/f{i}.cs", new string('§', random.Next(4) == 0 ? 0 : random.Next(4000)))).ToList();
            var settings = Settings(round % 2 == 0 ? OutputFormat.Text : OutputFormat.Markdown, random.Next(1000, 3000), round % 3 == 0);

            var parts = await Build(files, settings);
            var estimate = MergeFormat.Estimate(files, settings);

            Assert.Equal(parts.Select(x => (long)x.Length), estimate.Parts.Select(x => x.Characters));
            AssertPlaces(files, estimate, parts);
            Assert.All(parts, x => Assert.True(x.Length <= settings.MaxCharactersPerFile));
            Assert.Equal(files.Sum(x => x.CharacterCount), parts.Sum(x => x.Count(c => c == '§')));
        }
    }

    [Fact]
    public async Task SplittingKeepsSurrogatePairsTogether()
    {
        var file = AddFile("emoji.txt", "a" + string.Concat(Enumerable.Repeat("😀", 1500)));
        var parts = await Build([file], Settings(OutputFormat.Text, 1000));
        Assert.True(parts.Count > 1);
        Assert.All(parts, x => Assert.False(char.IsLowSurrogate(x.SkipWhile(c => c < 0xD800).First())));
        Assert.Equal(3000, parts.Sum(x => x.Count(char.IsSurrogate)));
    }

    [Fact]
    public async Task UnreadableFileIsSkippedWithoutLeavingAnOpenBlock()
    {
        var gone = AddFile("gone.cs", "x");
        var kept = AddFile("kept.cs", "y");
        File.Delete(gone.FullPath);
        var text = Assert.Single(await Build([gone, kept], Settings(OutputFormat.Markdown)));
        Assert.DoesNotContain("gone.cs", text);
        Assert.Contains("kept.cs", text);
    }

    [Fact]
    public async Task SetNumberOfPartsIsMetEvenlyAndMatchesTheEstimate()
    {
        var random = new Random(11);
        for (var round = 0; round < 80; round++)
        {
            var files = Enumerable.Range(0, random.Next(1, 12))
                .Select(i => AddFile($"f{i}.cs", new string('§', random.Next(5) == 0 ? 30000 : random.Next(6000)))).ToList();
            var count = random.Next(2, 9);
            var settings = Settings(round % 2 == 0 ? OutputFormat.Text : OutputFormat.Markdown, structure: round % 3 == 0)
                with { Mode = ExportMode.FixedCount, PartCount = count };
            if (files.Sum(x => x.CharacterCount) < count * 2000) continue;

            var parts = await Build(files, settings);
            var estimate = MergeFormat.Estimate(files, settings);

            Assert.Equal(count, parts.Count);
            Assert.Equal(parts.Select(x => (long)x.Length), estimate.Parts.Select(x => x.Characters));
            AssertPlaces(files, estimate, parts);
            Assert.Equal(files.Sum(x => x.CharacterCount), parts.Sum(x => x.Count(c => c == '§')));
            var average = parts.Average(x => x.Length);
            Assert.All(parts, x => Assert.InRange(x.Length, average * 0.6, average * 1.4));
        }
    }

    private static void AssertPlaces(List<FileTreeNode> files, MergeEstimate estimate, IReadOnlyList<string> parts)
    {
        foreach (var (file, place) in files.Zip(estimate.FileParts))
        {
            var heading = new Regex($@"^(FILE: |## )(\S+/)?{Regex.Escape(file.Name)}( \(continued\))?$", RegexOptions.Multiline);
            var expected = Enumerable.Range(1, parts.Count).Where(x => heading.IsMatch(parts[x - 1]));
            Assert.Equal(expected, Enumerable.Range(place.First, place.Last - place.First + 1));
        }
    }
}
