// Windows: light or dark native parts of the app – the tray menu and the file dialogs. Windows has no documented
// function for the menus; like other programs this uses two functions of uxtheme.dll that only have a number (since
// Windows 10 1903). If they are missing, the native parts stay light.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ProjectManager.Services;

[SupportedOSPlatform("windows")]
public static class WindowsTheme
{
    private const int ForceDark = 2, ForceLight = 3;

    public static void Apply(bool dark)
    {
        // before 1903 number 135 is another function
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362)) return;
        try
        {
            SetPreferredAppMode(dark ? ForceDark : ForceLight);
            FlushMenuThemes();
        }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException)
        {
        }
    }

    [DllImport("uxtheme", EntryPoint = "#135")]
    private static extern int SetPreferredAppMode(int mode);

    [DllImport("uxtheme", EntryPoint = "#136")]
    private static extern void FlushMenuThemes();
}
