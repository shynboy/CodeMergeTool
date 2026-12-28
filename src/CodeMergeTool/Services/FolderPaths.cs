using System.IO;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

public static class FolderPaths
{
    public static bool Same(string first, string second) =>
        Path.TrimEndingDirectorySeparator(first).Equals(Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);

    public static bool Contains(string folder, string path)
    {
        var prefix = Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar;
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Removes repeats and folders inside another one, whose files would otherwise be merged twice.</summary>
    public static List<string> WithoutOverlaps(IEnumerable<string> folders)
    {
        var distinct = new List<string>();
        foreach (var folder in folders.Select(Path.GetFullPath))
            if (!distinct.Any(x => Same(x, folder))) distinct.Add(folder);
        return distinct.Where(x => !distinct.Any(other => Contains(other, x))).ToList();
    }

    /// <summary>Names each folder after itself, with a number added when a name repeats.</summary>
    public static List<SourceFolder> Label(IEnumerable<string> folders)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return folders.Select(folder =>
        {
            var name = new DirectoryInfo(folder).Name;
            var label = name;
            for (var number = 2; !used.Add(label); number++) label = $"{name} ({number})";
            return new SourceFolder(folder, label);
        }).ToList();
    }
}
