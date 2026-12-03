using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using QueryDesk.Core.Storage;
using QueryDesk.Editor;
using ThemeMode = QueryDesk.Core.Storage.ThemeMode;

namespace QueryDesk.Services;

/// <summary>
/// Dark/light theming by swapping one palette ResourceDictionary (all control styles use
/// DynamicResource brushes). Only the active palette is ever parsed. Also switches the
/// native title bar to dark mode so the window chrome matches.
/// </summary>
public sealed class ThemeService
{
    private static readonly Uri DarkUri = new("pack://application:,,,/QueryDesk;component/Themes/Dark.xaml");
    private static readonly Uri LightUri = new("pack://application:,,,/QueryDesk;component/Themes/Light.xaml");

    private ResourceDictionary? _dark;
    private ResourceDictionary? _light;

    public bool IsDark { get; private set; } = true;

    public event EventHandler? ThemeChanged;

    public void Apply(ThemeMode mode)
    {
        bool dark = mode switch
        {
            ThemeMode.Light => false,
            ThemeMode.System => !SystemUsesLightTheme(),
            _ => true,
        };

        var merged = Application.Current.Resources.MergedDictionaries;
        var palette = dark
            ? (_dark ??= Load(DarkUri, merged[0], isDark: true))
            : (_light ??= Load(LightUri, merged[0], isDark: false));

        if (!ReferenceEquals(merged[0], palette))
        {
            merged[0] = palette;
        }

        IsDark = dark;
        SqlHighlighting.SetTheme(dark);

        foreach (Window window in Application.Current.Windows)
        {
            ApplyTitleBar(window);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ApplyTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        int value = IsDark ? 1 : 0;
        // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 10 20H1+ / Windows 11). Ignored on older builds.
        _ = DwmSetWindowAttribute(handle, 20, ref value, sizeof(int));
    }

    private static ResourceDictionary Load(Uri uri, ResourceDictionary current, bool isDark)
    {
        // App.xaml already loaded Dark.xaml as the startup palette; reuse it instead of parsing twice.
        if (isDark && current.Source is { } source && source.OriginalString.EndsWith("Dark.xaml", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return new ResourceDictionary { Source = uri };
    }

    private static bool SystemUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
