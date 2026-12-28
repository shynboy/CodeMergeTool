using System.IO;
using CodeMergeTool.Models;
using CodeMergeTool.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CodeMergeTool.Tests;

public sealed class DirectoryScannerServiceTests
{
    [Fact]
    public async Task ScanAsync_SkipsExcludedFolderNamesAtEveryDepth_CaseInsensitively()
    {
        var root = Path.Combine(Path.GetTempPath(), $"CodeMergeTool-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "src", "bin"));
        Directory.CreateDirectory(Path.Combine(root, "OBJ"));
        Directory.CreateDirectory(Path.Combine(root, "assets"));
        await File.WriteAllTextAsync(Path.Combine(root, "src", "Program.cs"), "class Program {}");
        await File.WriteAllTextAsync(Path.Combine(root, "src", "bin", "Generated.cs"), "generated");
        await File.WriteAllTextAsync(Path.Combine(root, "OBJ", "Temp.cs"), "temporary");
        await File.WriteAllTextAsync(Path.Combine(root, "assets", "logo.cs"), "asset");

        try
        {
            var scanner = new DirectoryScannerService(NullLogger<DirectoryScannerService>.Instance);
            var trees = await scanner.ScanAsync(
                [root],
                new ScanOptions(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(["bin", "obj"], StringComparer.OrdinalIgnoreCase)),
                null,
                CancellationToken.None);
            var tree = Assert.Single(trees);

            var paths = tree.DescendantFiles().Select(file => file.FullPath).ToArray();
            Assert.Contains(Path.Combine(root, "src", "Program.cs"), paths);
            Assert.Contains(Path.Combine(root, "assets", "logo.cs"), paths);
            Assert.DoesNotContain(paths, path => path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(paths, path => path.Contains($"{Path.DirectorySeparatorChar}OBJ{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task ScanAsync_ReportsProgressAcrossAllFolders()
    {
        var root = Directory.CreateTempSubdirectory("CodeMergeTool-").FullName;
        try
        {
            foreach (var folder in new[] { "a", "b" })
            {
                Directory.CreateDirectory(Path.Combine(root, folder));
                for (var i = 0; i < 40; i++) await File.WriteAllTextAsync(Path.Combine(root, folder, $"{i}.cs"), "x");
            }
            var reports = new Reports();
            var none = new HashSet<string>();
            await new DirectoryScannerService(NullLogger<DirectoryScannerService>.Instance).ScanAsync(
                [Path.Combine(root, "a"), Path.Combine(root, "b")],
                new ScanOptions(none, none, _ => { Thread.Sleep(2); return false; }), reports, CancellationToken.None);

            Assert.Contains(reports.Items, x => x.IsListing);
            var reading = reports.Items.Where(x => !x.IsListing).ToList();
            Assert.NotEmpty(reading);
            Assert.All(reading, x => Assert.Equal(80, x.FilesFound));
            Assert.All(reports.Items, x => Assert.InRange(x.Percent, 0, 100));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class Reports : IProgress<ScanProgress>
    {
        public List<ScanProgress> Items { get; } = [];
        public void Report(ScanProgress value) { lock (Items) Items.Add(value); }
    }
}
