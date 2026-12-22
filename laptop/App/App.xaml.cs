using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace BlueSpeaker.App;

public partial class App : Application
{
    Mutex? _single;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Two copies would fight over muting the laptop, so show the one already open instead.
        _single = new Mutex(true, "BlueSpeaker.SingleInstance", out bool first);
        if (!first)
        {
            ShowOther();
            Shutdown();
            return;
        }
        Autostart.FollowMove();
        var window = new MainWindow(new Settings());
        if (e.Args.Contains(Autostart.Argument)) window.WindowState = WindowState.Minimized;
        window.Show();
    }

    static void ShowOther()
    {
        using Process me = Process.GetCurrentProcess();
        foreach (Process other in Process.GetProcessesByName(me.ProcessName))
        {
            if (other.Id == me.Id || other.MainWindowHandle == 0) continue;
            ShowWindow(other.MainWindowHandle, 9 /* restore */);
            SetForegroundWindow(other.MainWindowHandle);
        }
    }

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")]
    static extern bool ShowWindow(nint window, int command);
}
