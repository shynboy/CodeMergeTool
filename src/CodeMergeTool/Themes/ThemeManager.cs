using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace CodeMergeTool.Themes;

/// <summary>Swaps the colour dictionary, which App.xaml keeps first in its merged dictionaries.</summary>
public static class ThemeManager
{
    private const int UseImmersiveDarkMode = 20;

    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    public static bool SystemUsesDark()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 0;
    }

    public static void Apply(bool dark)
    {
        IsDark = dark;
        Application.Current.Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/CodeMergeTool;component/Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative)
        };
        foreach (Window window in Application.Current.Windows) ApplyTitleBar(window);
        Changed?.Invoke();
    }

    public static void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        var value = IsDark ? 1 : 0;
        // Windows versions without this attribute return an error code and keep the default title bar.
        _ = DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref value, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
