using System.IO;
using CodeMergeTool.Models;

namespace CodeMergeTool.Services;

/// <summary>Names of the files an export writes, and how to recognise them later.</summary>
public static class OutputNaming
{
    public const string DefaultFolderName = "CodeMergeOutput";

    public static string FileName(string baseName, ExportMode mode, OutputFormat format, int part) =>
        baseName + (mode == ExportMode.SingleFile ? "" : $"_{part:000}") + Extension(format);

    private static string Extension(OutputFormat format) => format == OutputFormat.Markdown ? ".md" : ".txt";

    public static bool IsGenerated(string path, string rootFolder, string outputFolder, string baseName)
    {
        if (SamePath(path, Path.Combine(rootFolder, DefaultFolderName))) return true;
        if (string.IsNullOrWhiteSpace(outputFolder) || !SamePath(Path.GetDirectoryName(path) ?? "", outputFolder)) return false;

        if (!Enum.GetValues<OutputFormat>().Any(x => Extension(x).Equals(Path.GetExtension(path), StringComparison.OrdinalIgnoreCase)))
            return false;
        var name = Path.GetFileNameWithoutExtension(path);
        if (name.Equals(baseName, StringComparison.OrdinalIgnoreCase)) return true;
        if (!name.StartsWith(baseName + "_", StringComparison.OrdinalIgnoreCase)) return false;
        var part = name[(baseName.Length + 1)..];
        return part.Length >= 3 && part.All(char.IsAsciiDigit);
    }

    private static bool SamePath(string first, string second) =>
        Path.TrimEndingDirectorySeparator(first).Equals(Path.TrimEndingDirectorySeparator(second), StringComparison.OrdinalIgnoreCase);
}
