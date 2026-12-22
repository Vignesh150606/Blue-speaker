using Microsoft.Win32;

namespace BlueSpeaker.App;

/// <summary>Starts the app, minimised, when the person signs in to Windows. Off unless they switch it on.</summary>
static class Autostart
{
    /// <summary>Tells the app that Windows started it, not the person.</summary>
    public const string Argument = "--minimized";

    const string Name = "BlueSpeaker";
    const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    /// <summary>Where Task Manager notes the entries that the person switched off there.</summary>
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    static string Command => $"\"{Environment.ProcessPath}\" {Argument}";

    public static bool IsOn
    {
        get
        {
            using RegistryKey? run = Registry.CurrentUser.OpenSubKey(Run);
            using RegistryKey? approved = Registry.CurrentUser.OpenSubKey(Approved);
            bool switchedOff = approved?.GetValue(Name) is byte[] { Length: > 0 } state && state[0] % 2 == 1;
            return run?.GetValue(Name) is not null && !switchedOff;
        }
    }

    public static void Set(bool on)
    {
        using RegistryKey run = Registry.CurrentUser.CreateSubKey(Run);
        using RegistryKey approved = Registry.CurrentUser.CreateSubKey(Approved);
        approved.DeleteValue(Name, throwOnMissingValue: false);
        if (on) run.SetValue(Name, Command);
        else run.DeleteValue(Name, throwOnMissingValue: false);
    }

    /// <summary>The app is a single file that people move around, so correct the path at every start.</summary>
    public static void FollowMove()
    {
        using RegistryKey? run = Registry.CurrentUser.OpenSubKey(Run, writable: true);
        if (run?.GetValue(Name) is string saved && saved != Command) run.SetValue(Name, Command);
    }
}
