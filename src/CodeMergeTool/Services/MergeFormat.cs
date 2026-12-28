using System.IO;
using System.Text;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>Text around one piece of content. The continued opening is used when a piece carries on in the next part.</summary>
public sealed record MergeBlock(string Open, string ContinuedOpen, string Close);

public sealed record MergeEstimate(long Characters, long Tokens, int Parts);

/// <summary>Decides how merged output looks and how it is divided into parts.</summary>
public static class MergeFormat
{
    private const string Rule = "==================================================";

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp", [".js"] = "javascript", [".mjs"] = "javascript", [".cjs"] = "javascript", [".ts"] = "typescript",
        [".py"] = "python", [".rb"] = "ruby", [".rs"] = "rust", [".kt"] = "kotlin", [".md"] = "markdown", [".yml"] = "yaml",
        [".sh"] = "bash", [".ps1"] = "powershell", [".xaml"] = "xml", [".csproj"] = "xml", [".props"] = "xml", [".targets"] = "xml",
        [".resx"] = "xml", [".config"] = "xml", [".h"] = "c", [".hpp"] = "cpp", [".cc"] = "cpp", [".cshtml"] = "html", [".razor"] = "razor"
    };

    public static MergeBlock File(FileTreeNode file, ExportSettings settings)
    {
        var path = RelativePath(file, settings.Sources);
        if (settings.Format == OutputFormat.Text)
        {
            var close = $"\n{Rule}\nEND FILE\n{Rule}\n";
            return new MergeBlock($"\n{Rule}\nFILE: {path}\n{Rule}\n", $"\n{Rule}\nFILE: {path} (continued)\n{Rule}\n", close);
        }
        var fence = new string('`', Math.Max(3, file.BacktickRun + 1));
        var opening = $"{fence}{Language(file.Name)}\n";
        return new MergeBlock($"\n## {path}\n\n{opening}", $"\n## {path} (continued)\n\n{opening}", $"\n{fence}\n");
    }

    public static MergeBlock Structure(ExportSettings settings)
    {
        var name = string.Join(", ", settings.Sources.Select(x => x.Label));
        return settings.Format == OutputFormat.Text
            ? new MergeBlock($"PROJECT: {name}\n\n", "PROJECT STRUCTURE (continued)\n\n", "\n")
            : new MergeBlock($"# {name}\n\n```text\n", "```text\n", "\n```\n");
    }

    /// <summary>Draws the selected files as a folder tree.</summary>
    public static string DrawTree(IReadOnlyList<FileTreeNode> files, IReadOnlyList<SourceFolder> sources)
    {
        var root = new Folder();
        foreach (var file in files)
        {
            var folder = root;
            var parts = RelativePath(file, sources).Split('/');
            foreach (var part in parts[..^1])
            {
                if (!folder.Folders.TryGetValue(part, out var next)) folder.Folders[part] = next = new Folder();
                folder = next;
            }
            folder.Files.Add(parts[^1]);
        }
        var lines = new List<string>();
        Draw(root, "", lines);
        return string.Join('\n', lines);
    }

    private sealed class Folder
    {
        public SortedDictionary<string, Folder> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Files { get; } = [];
    }

    private static void Draw(Folder folder, string indent, List<string> lines)
    {
        var count = folder.Folders.Count + folder.Files.Count;
        foreach (var (name, child) in folder.Folders)
        {
            var last = --count == 0;
            lines.Add($"{indent}{(last ? "└── " : "├── ")}{name}/");
            Draw(child, indent + (last ? "    " : "│   "), lines);
        }
        foreach (var name in folder.Files) lines.Add($"{indent}{(--count == 0 ? "└── " : "├── ")}{name}");
    }

    /// <summary>
    /// Predicts what an export writes by following the same steps as <see cref="PartWriter"/> without reading files.
    /// </summary>
    public static MergeEstimate Estimate(IReadOnlyList<FileTreeNode> files, ExportSettings settings)
    {
        if (files.Count == 0) return new MergeEstimate(0, 0, 0);
        var tree = settings.IncludeStructure ? DrawTree(files, settings.Sources).Length : 0;
        var planner = new PartPlanner(settings, UndividedLength(files, settings, tree));
        long total = 0;

        void Add(MergeBlock block, long content)
        {
            if (planner.StartsNewPart(block, content)) planner.NextPart();
            var open = block.Open;
            while (true)
            {
                planner.Written(open.Length);
                var take = Math.Min(content, planner.Room(block, content));
                planner.Written(take + block.Close.Length);
                total += open.Length + take + block.Close.Length;
                content -= take;
                if (content == 0) return;
                planner.NextPart(block);
                open = block.ContinuedOpen;
            }
        }

        if (settings.IncludeStructure) Add(Structure(settings), tree);
        foreach (var file in files) Add(File(file, settings), file.CharacterCount);

        // Rough averages: tokenizers differ, code runs at 3 to 4 characters a token and accented text is denser.
        var nonAscii = files.Sum(x => x.NonAsciiCount);
        return new MergeEstimate(total, (long)Math.Ceiling((total - nonAscii) / 3.5 + nonAscii / 1.5), planner.Part);
    }

    /// <summary>Characters in the output if it were one part.</summary>
    public static long UndividedLength(IReadOnlyList<FileTreeNode> files, ExportSettings settings, int treeLength)
    {
        var total = files.Sum(x => Length(File(x, settings), x.CharacterCount));
        return settings.IncludeStructure ? total + Length(Structure(settings), treeLength) : total;

        static long Length(MergeBlock block, long content) => block.Open.Length + content + block.Close.Length;
    }

    private static string RelativePath(FileTreeNode file, IReadOnlyList<SourceFolder> sources)
    {
        var source = sources.Count == 1 ? sources[0] : sources.First(x => FolderPaths.Contains(x.Path, file.FullPath));
        var path = Path.GetRelativePath(source.Path, file.FullPath).Replace(Path.DirectorySeparatorChar, '/');
        return sources.Count == 1 ? path : $"{source.Label}/{path}";
    }

    private static string Language(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (Languages.TryGetValue(extension, out var language)) return language;
        return extension.Length > 1 && extension.Skip(1).All(char.IsAsciiLetterOrDigit) ? extension[1..].ToLowerInvariant() : "";
    }
}
