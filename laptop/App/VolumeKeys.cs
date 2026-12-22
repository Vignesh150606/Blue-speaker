using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace BlueSpeaker.App;

/// <summary>
/// Takes over the laptop's volume keys while a phone plays and the laptop is muted.
/// Otherwise Windows would unmute the laptop at the first press.
/// </summary>
public sealed class VolumeKeys(Window window)
{
    const int HotKeyMessage = 0x0312;
    const int Mute = 0xAD, Down = 0xAE, Up = 0xAF;

    HwndSource? _source;

    public event Action? MutePressed;
    /// <summary>-1 for quieter, 1 for louder.</summary>
    public event Action<int>? StepPressed;

    public void Set(bool on)
    {
        if (on == _source is not null) return;
        if (on)
        {
            _source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
            _source!.AddHook(OnMessage);
            // Fails if another program has claimed the key. The slider still works then.
            foreach (int key in new[] { Mute, Down, Up }) RegisterHotKey(_source.Handle, key, 0, (uint)key);
        }
        else
        {
            foreach (int key in new[] { Mute, Down, Up }) UnregisterHotKey(_source!.Handle, key);
            _source!.RemoveHook(OnMessage);
            _source = null;
        }
    }

    nint OnMessage(nint handle, int message, nint id, nint data, ref bool handled)
    {
        if (message != HotKeyMessage) return 0;
        handled = true;
        if (id == Mute) MutePressed?.Invoke();
        else StepPressed?.Invoke(id == Up ? 1 : -1);
        return 0;
    }

    [DllImport("user32.dll")]
    static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(nint window, int id);
}
