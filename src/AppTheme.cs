using Microsoft.Win32;

namespace KnobMapper;

/// <summary>The user's appearance choice: "System", "Light" or "Dark".</summary>
public static class AppTheme
{
    public static string Mode = "System";

    public static bool SystemDark
    {
        get
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
    }

    public static bool Dark => Mode switch
    {
        "Dark" => true,
        "Light" => false,
        _ => SystemDark
    };
}
