namespace CodeMergeTool.Models;

public sealed class AppSettings
{
    /// <summary>Null follows the Windows setting.</summary>
    public bool? DarkTheme { get; set; }

    public bool ShowPreview { get; set; } = true;

    /// <summary>Part of the left column that the import files take; the output files get the rest.</summary>
    public double ImportFilesShare { get; set; } = DefaultImportFilesShare;

    public const double DefaultImportFilesShare = 0.7;

    /// <summary>Most recently opened first.</summary>
    public List<ProjectSettings> Projects { get; set; } = [];
}

public sealed class ProjectSettings
{
    public List<string> Folders { get; set; } = [];
    public string OutputFolder { get; set; } = "";
    public string OutputBaseName { get; set; } = "MergedCode";
    public string ExcludeExtensions { get; set; } = "dll; exe; pdb; obj; cache; png; jpg; zip; 7z";
    public string ExcludeFolders { get; set; } = "bin; obj; .git; .vs; .idea; node_modules; TestResults";
    public ExportMode Mode { get; set; }
    public int MaxCharactersPerFile { get; set; } = 20000;
    public int PartCount { get; set; } = 5;
    public bool IsMarkdown { get; set; }
    public bool IncludeStructure { get; set; } = true;
    public bool UseGitIgnore { get; set; } = true;

    /// <summary>Files whose selection differs from the default, by full path.</summary>
    public Dictionary<string, bool> Selection { get; set; } = [];
}
