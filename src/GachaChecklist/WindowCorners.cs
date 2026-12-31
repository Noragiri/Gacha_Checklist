using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GachaChecklist;

/// <summary>Gives a borderless window the rounded corners of Windows 11; does nothing on older versions.</summary>
internal static class WindowCorners
{
    public static void Round(Window window)
    {
        const int cornerPreference = 33;
        var round = 2;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, cornerPreference, ref round, sizeof(int));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
