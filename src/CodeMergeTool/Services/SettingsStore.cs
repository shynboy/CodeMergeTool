using System.IO;
using System.Text.Json;
using CodeMergeTool.Models;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool.Services;

/// <summary>Keeps settings in one JSON file. Problems with the file are logged and never stop the app.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _path;
    private readonly ILogger<SettingsStore> _logger;

    public AppSettings Current { get; }

    public SettingsStore(ILogger<SettingsStore> logger) : this(logger, Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CodeMergeTool", "settings.json")) { }

    public SettingsStore(ILogger<SettingsStore> logger, string path)
    {
        _logger = logger;
        _path = path;
        Current = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_path)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        { _logger.LogWarning(ex, "Cannot read settings, using defaults"); }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temporary = _path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Current, Json));
            File.Move(temporary, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { _logger.LogWarning(ex, "Cannot save settings"); }
    }
}
