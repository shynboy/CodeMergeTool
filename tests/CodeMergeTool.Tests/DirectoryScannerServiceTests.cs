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
            var tree = await scanner.ScanAsync(
                root,
                new ScanOptions(
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    new HashSet<string>(["bin", "obj"], StringComparer.OrdinalIgnoreCase)),
                CancellationToken.None);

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
}
