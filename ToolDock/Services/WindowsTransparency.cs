using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using ToolDock.Interop;
using ToolDock.Models;

namespace ToolDock.Services;

/// <summary>Windows 11 transparency materials for ToolDock windows.</summary>
internal static class WindowsTransparency
{
    /// <summary>Follows Settings > Personalization > Colors > Transparency effects.</summary>
    public static bool IsEnabledInWindows
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                return key?.GetValue("EnableTransparency") is not 0;
            }
            catch
            {
                return true;
            }
        }
    }

    /// <summary>Whether ToolDock windows and menus must be translucent now.</summary>
    public static bool IsActive(DockConfig config) => config.TransparencyEffects && IsEnabledInWindows;

    /// <summary>Themes the title bar and, when requested, puts acrylic behind a regular window.</summary>
    public static void ApplyToWindow(Window window, bool dark, bool acrylic)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target })
        {
            target.BackgroundColor = acrylic ? Colors.Transparent : dark ? Colors.Black : Colors.White;
        }

        User32.ApplyWindowTheme(hwnd, dark, acrylic);
    }
}
