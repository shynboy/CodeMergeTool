namespace CodeMergeTool.Models;

public sealed class AppSettings
{
    /// <summary>Null follows the Windows setting.</summary>
    public bool? DarkTheme { get; set; }

    /// <summary>Most recently opened first.</summary>
    public List<ProjectSettings> Projects { get; set; } = [];
}

public sealed class ProjectSettings
{
    public string Folder { get; set; } = "";
    public string OutputFolder { get; set; } = "";
    public string OutputBaseName { get; set; } = "MergedCode";
    public string ExcludeExtensions { get; set; } = ".dll; .exe; .pdb; .obj; .cache; .png; .jpg; .zip; .7z";
    public string ExcludeFolders { get; set; } = "bin; obj; .git; .vs; .idea; node_modules; TestResults";
    public bool IsMultipleFiles { get; set; }
    public int MaxCharactersPerFile { get; set; } = 20000;
    public bool IsMarkdown { get; set; }
    public bool IncludeStructure { get; set; } = true;
    public bool UseGitIgnore { get; set; } = true;

    /// <summary>Files whose selection differs from the default, by path relative to <see cref="Folder"/>.</summary>
    public Dictionary<string, bool> Selection { get; set; } = [];
}
