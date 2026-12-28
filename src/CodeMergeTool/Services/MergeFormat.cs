using System.IO;
using System.Text;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>Text around one piece of content. The continued opening is used when a piece carries on in the next part.</summary>
public sealed record MergeBlock(string Open, string ContinuedOpen, string Close);

/// <summary>Size of a piece of text, or of a whole part.</summary>
public readonly record struct TextSize(long Characters, long NonAscii, long ExtraBytes)
{
    public long Tokens => TokenEstimate.From(Characters, NonAscii);
    public long Bytes => Characters + ExtraBytes;

    public static TextSize Of(string text) => new(text.Length, text.Count(c => c > 127), text.Sum(c => (long)FileInspector.ExtraBytes(c)));
    public static TextSize Of(FileTreeNode file) => new(file.CharacterCount, file.NonAsciiCount, file.ExtraBytes);

    /// <summary>The first characters of this text, assuming that non-ASCII characters are spread evenly.</summary>
    public TextSize Take(long characters) => characters == Characters ? this
        : new(characters, Share(NonAscii, characters), Share(ExtraBytes, characters));

    private long Share(long value, long characters) => (long)((double)value * characters / Characters);

    public static TextSize operator +(TextSize a, TextSize b) => new(a.Characters + b.Characters, a.NonAscii + b.NonAscii, a.ExtraBytes + b.ExtraBytes);
    public static TextSize operator -(TextSize a, TextSize b) => new(a.Characters - b.Characters, a.NonAscii - b.NonAscii, a.ExtraBytes - b.ExtraBytes);
}

/// <param name="Parts">Size of each part.</param>
/// <param name="FileParts">First and last part that hold each file, in the order of the files.</param>
public sealed record MergeEstimate(IReadOnlyList<TextSize> Parts, IReadOnlyList<(int First, int Last)> FileParts);

/// <summary>One line of the folder structure and the file or folder it stands for.</summary>
public sealed record TreeLine(string Text, string Path);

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
    public static List<TreeLine> DrawTree(IReadOnlyList<FileTreeNode> files, IReadOnlyList<SourceFolder> sources)
    {
        var root = new Folder("");
        foreach (var file in files)
        {
            var folder = root;
            var parts = RelativePath(file, sources).Split('/');
            var paths = new string[parts.Length];
            paths[^1] = file.FullPath;
            for (var i = parts.Length - 2; i >= 0; i--) paths[i] = Path.GetDirectoryName(paths[i + 1]) ?? "";
            for (var i = 0; i < parts.Length - 1; i++)
            {
                if (!folder.Folders.TryGetValue(parts[i], out var next)) folder.Folders[parts[i]] = next = new Folder(paths[i]);
                folder = next;
            }
            folder.Files.Add((parts[^1], file.FullPath));
        }
        var lines = new List<TreeLine>();
        Draw(root, "", lines);
        return lines;
    }

    /// <summary>Length of the lines joined by line breaks.</summary>
    public static int TreeLength(List<TreeLine> lines) => Math.Max(0, lines.Sum(x => x.Text.Length + 1) - 1);

    private sealed class Folder(string path)
    {
        public string Path { get; } = path;
        public SortedDictionary<string, Folder> Folders { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Name, string Path)> Files { get; } = [];
    }

    private static void Draw(Folder folder, string indent, List<TreeLine> lines)
    {
        var count = folder.Folders.Count + folder.Files.Count;
        foreach (var (name, child) in folder.Folders)
        {
            var last = --count == 0;
            lines.Add(new TreeLine($"{indent}{(last ? "└── " : "├── ")}{name}/", child.Path));
            Draw(child, indent + (last ? "    " : "│   "), lines);
        }
        foreach (var (name, path) in folder.Files) lines.Add(new TreeLine($"{indent}{(--count == 0 ? "└── " : "├── ")}{name}", path));
    }

    /// <summary>
    /// Predicts what an export writes by following the same steps as <see cref="PartWriter"/> without reading files.
    /// </summary>
    public static MergeEstimate Estimate(IReadOnlyList<FileTreeNode> files, ExportSettings settings)
    {
        if (files.Count == 0) return new MergeEstimate([], []);
        var tree = settings.IncludeStructure ? TextSize.Of(string.Join("\n", DrawTree(files, settings.Sources).Select(x => x.Text))) : default;
        var planner = new PartPlanner(settings, UndividedLength(files, settings, (int)tree.Characters));
        var parts = new List<TextSize>();

        (int First, int Last) Add(MergeBlock block, TextSize content)
        {
            if (planner.StartsNewPart(block, content.Characters)) planner.NextPart();
            var first = planner.Part;
            var open = block.Open;
            while (true)
            {
                planner.Written(open.Length);
                var take = content.Take(Math.Min(content.Characters, planner.Room(block, content.Characters)));
                planner.Written(take.Characters + block.Close.Length);
                if (parts.Count < planner.Part) parts.Add(default);
                parts[^1] += TextSize.Of(open) + take + TextSize.Of(block.Close);
                content -= take;
                if (content.Characters == 0) return (first, planner.Part);
                planner.NextPart(block);
                open = block.ContinuedOpen;
            }
        }

        if (settings.IncludeStructure) Add(Structure(settings), tree);
        var fileParts = files.Select(x => Add(File(x, settings), TextSize.Of(x))).ToList();

        return new MergeEstimate(parts, fileParts);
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
