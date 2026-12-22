using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace BlueSpeaker.Core;

/// <summary>An app that plays sound. Known by its program's file name, so that it is found again after a restart.</summary>
public sealed record SoundApp(string Program, string Name);

/// <summary>Finds the apps that play sound on this laptop.</summary>
public static class SoundApps
{
    /// <summary>Many apps are a web page inside this helper, which plays the sound for them.</summary>
    const string WebHelper = "msedgewebview2";

    /// <summary>Apps that have played something since they were opened, by name.</summary>
    public static IReadOnlyList<SoundApp> List()
    {
        var found = new Dictionary<string, SoundApp>(StringComparer.OrdinalIgnoreCase);
        foreach ((int id, _) in Sessions())
        {
            using Process? app = Open(Root(id));
            // Everything started from the desktop belongs to Explorer, so choosing it would choose them all.
            if (app is null || app.Id == Environment.ProcessId || app.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) continue;
            found.TryAdd(app.ProcessName, new SoundApp(app.ProcessName, Describe(app)));
        }
        return [.. found.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The process to capture for an app, or null if it is not open. Stays with <paramref name="current"/> unless another copy plays instead.</summary>
    public static int? Find(string program, int? current)
    {
        List<int> open = [];
        foreach (Process process in Process.GetProcessesByName(program))
        {
            open.Add(process.Id);
            process.Dispose();
        }
        if (open.Count == 0) return null;

        List<int> playing = [.. Sessions().Where(s => s.Playing).Select(s => Root(s.Process)).Where(open.Contains)];
        if (current is { } now && open.Contains(now) && (playing.Count == 0 || playing.Contains(now))) return now;
        return playing.Count > 0 ? playing[0] : Root(open[0]);
    }

    /// <summary>The first process of the app that <paramref name="id"/> belongs to. Browsers play sound from a helper process.</summary>
    public static int Root(int id)
    {
        using Process? start = Open(id);
        string? name = start?.ProcessName;
        for (int depth = 0; name is not null && depth < 20; depth++)
        {
            using Process? parent = ParentOf(id) is { } up ? Open(up) : null;
            if (parent is null || (parent.ProcessName != name && name != WebHelper)) break;
            id = parent.Id;
            name = parent.ProcessName;
        }
        return id;
    }

    static List<(int Process, bool Playing)> Sessions()
    {
        List<(int, bool)> result = [];
        try
        {
            using var devices = new MMDeviceEnumerator();
            if (!devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return result;
            using MMDevice device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            using SessionCollection sessions = device.AudioSessionManager.Sessions;
            for (int i = 0; i < sessions.Count; i++)
            {
                using AudioSessionControl session = sessions[i];
                if (!session.IsSystemSoundsSession && session.GetProcessID != 0)
                    result.Add(((int)session.GetProcessID, session.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateActive));
            }
        }
        catch (COMException)
        {
            // The output is being changed. The next look will see the new one.
        }
        return result;
    }

    static string Describe(Process process)
    {
        try
        {
            string? name = process.MainModule?.FileVersionInfo.FileDescription?.Trim();
            if (!string.IsNullOrEmpty(name)) return name;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            // Windows keeps the details of some processes to itself.
        }
        return process.ProcessName;
    }

    static Process? Open(int id)
    {
        try { return Process.GetProcessById(id); }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return null; }
    }

    static int? ParentOf(int id)
    {
        nint process = OpenProcess(0x1000 /* limited information */, false, id);
        if (process == 0) return null;
        try
        {
            var info = new nint[6];
            if (NtQueryInformationProcess(process, 0, info, info.Length * nint.Size, out _) != 0) return null;
            int parent = (int)info[5];
            // Windows reuses numbers. A real parent started first.
            return StartOf(parent) is { } parentStart && StartOf(id) is { } start && parentStart <= start ? parent : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    static long? StartOf(int id)
    {
        nint process = OpenProcess(0x1000, false, id);
        if (process == 0) return null;
        try { return GetProcessTimes(process, out long start, out _, out _, out _) ? start : null; }
        finally { CloseHandle(process); }
    }

    [DllImport("kernel32.dll")]
    static extern nint OpenProcess(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll")]
    static extern bool GetProcessTimes(nint process, out long start, out long exit, out long kernel, out long user);
    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(nint process, int what, [Out] nint[] info, int size, out int written);
}
