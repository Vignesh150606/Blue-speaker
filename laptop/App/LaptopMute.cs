using System.Runtime.InteropServices;
using System.Windows.Threading;
using NAudio.CoreAudioApi;

namespace BlueSpeaker.App;

/// <summary>
/// Silences the laptop's own speakers while a phone plays, then puts them back.
/// The capture is taken before the mute, so the phone still gets full volume.
/// </summary>
public sealed class LaptopMute : IDisposable
{
    readonly Settings _settings;
    readonly MMDeviceEnumerator _devices = new();
    readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromSeconds(1) };
    /// <summary>Outputs already dealt with. If the user unmutes one by hand, it stays that way.</summary>
    readonly HashSet<string> _seen = [];

    public LaptopMute(Settings settings)
    {
        _settings = settings;
        _watch.Tick += (_, _) => MuteCurrent();
        Restore(); // in case the last run ended without cleaning up
    }

    public void Set(bool muted)
    {
        if (muted == _watch.IsEnabled) return;
        _watch.IsEnabled = muted;
        if (muted) MuteCurrent();
        else Restore();
    }

    /// <summary>Runs every second, because plugging in headphones switches to another output.</summary>
    void MuteCurrent()
    {
        try
        {
            if (!_devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return;
            using MMDevice device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (!_seen.Add(device.ID) || device.AudioEndpointVolume.Mute) return;
            _settings.MutedDevices.Add(device.ID);
            _settings.Save();
            device.AudioEndpointVolume.Mute = true;
        }
        catch (COMException)
        {
            // The output disappeared just now. The next tick looks again.
        }
    }

    void Restore()
    {
        _seen.Clear();
        if (_settings.MutedDevices.Count == 0) return;
        foreach (string id in _settings.MutedDevices)
        {
            try
            {
                using MMDevice device = _devices.GetDevice(id);
                device.AudioEndpointVolume.Mute = false;
            }
            catch (COMException)
            {
                // Unplugged since. Nothing to restore.
            }
        }
        _settings.MutedDevices = [];
        _settings.Save();
    }

    public void Dispose()
    {
        Set(false);
        _devices.Dispose();
    }
}
