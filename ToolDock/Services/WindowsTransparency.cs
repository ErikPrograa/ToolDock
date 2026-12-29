using Microsoft.Win32;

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
}
