using System.Windows;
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
        services.AddTransient<MainViewModel>();
        Services = services.BuildServiceProvider();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        ThemeManager.ApplySystemTheme();
        base.OnStartup(e);
    }
}
