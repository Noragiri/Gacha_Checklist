using Microsoft.Win32;

namespace GachaChecklist;

/// <summary>Starts the app at sign-in through the current user's Run key (no admin rights needed).</summary>
public static class Autostart
{
    public const string TrayArgument = "--tray";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "GachaChecklist";

    public static void Apply(bool enabled)
    {
        // A separate data folder means a test run; leave the real startup entry alone.
        if (Environment.GetEnvironmentVariable(Store.FolderOverride) is not null)
            return;

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" {TrayArgument}");
        else
            key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
