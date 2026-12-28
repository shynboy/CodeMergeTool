using System.IO;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>Names of the files an export writes, and how to recognise them later.</summary>
public static class OutputNaming
{
    public const string DefaultFolderName = "CodeMergeOutput";

    public static string FileName(string baseName, ExportMode mode, int part) =>
        mode == ExportMode.SingleFile ? $"{baseName}.txt" : $"{baseName}_{part:000}.txt";

    public static bool IsGenerated(string path, string rootFolder, string outputFolder, string baseName)
    {
        if (SamePath(path, Path.Combine(rootFolder, DefaultFolderName))) return true;
        if (string.IsNullOrWhiteSpace(outputFolder) || !SamePath(Path.GetDirectoryName(path) ?? "", outputFolder)) return false;

        var name = Path.GetFileName(path);
        if (name.Equals($"{baseName}.txt", StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(baseName + "_", StringComparison.OrdinalIgnoreCase) ||
            !name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)) return false;
        var part = name[(baseName.Length + 1)..^4];
        return part.Length >= 3 && part.All(char.IsAsciiDigit);
    }

    private static bool SamePath(string first, string second) =>
        Path.TrimEndingDirectorySeparator(first).Equals(Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);
}
