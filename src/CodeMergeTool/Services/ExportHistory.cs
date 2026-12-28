using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

/// <param name="Tokens">An estimate, like every token count in the app.</param>
public sealed record ExportTotals(long Exports = 0, long Tokens = 0);

/// <summary>
/// Counts all exports ever made, in a file of its own. The settings file would not do: each window writes it as a whole when it closes,
/// and would undo what another one counted. Problems with the file are logged and never stop an export.
/// </summary>
public sealed class ExportHistory
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly ILogger<ExportHistory> _logger;

    public ExportTotals Totals { get; private set; } = new();

    public ExportHistory(ILogger<ExportHistory> logger) : this(logger, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodeMergeTool", "export-totals.json")) { }

    public ExportHistory(ILogger<ExportHistory> logger, string path)
    {
        _logger = logger;
        _path = path;
        Load();
    }

    public void Add(long tokens)
    {
        // Another window may have counted since.
        Load();
        Totals = new ExportTotals(Totals.Exports + 1, Totals.Tokens + tokens);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Totals, Json));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _logger.LogWarning(ex, "Cannot save the export totals"); }
    }

    /// <summary>Keeps the totals known so far when the file cannot be read.</summary>
    private void Load()
    {
        try
        {
            if (File.Exists(_path)) Totals = JsonSerializer.Deserialize<ExportTotals>(File.ReadAllText(_path)) ?? Totals;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { _logger.LogWarning(ex, "Cannot read the export totals"); }
    }
}
