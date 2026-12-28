using System.Windows;
using CodeMergeTool.Platform;
using CodeMergeTool.Services;
using CodeMergeTool.Themes;
using CodeMergeTool.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CodeMergeTool;

public partial class App : Application
{
    public static IServiceProvider Services { get; private set; } = null!;

    public App()
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddDebug());
        services.AddSingleton<IDirectoryScannerService, DirectoryScannerService>();
        services.AddSingleton<IExportService, ExportService>();
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<ExportHistory>();
        services.AddTransient<MainViewModel>();
        Services = services.BuildServiceProvider();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeManager.Apply(Services.GetRequiredService<SettingsStore>().Current.DarkTheme ?? ThemeManager.SystemUsesDark());
        base.OnStartup(e);
    }
}
