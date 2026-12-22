using System.Runtime.InteropServices;
using BlueSpeaker.Core;

namespace BlueSpeaker.App;

/// <summary>Presses the laptop's own media keys, which nearly every player and browser listens to.</summary>
static class MediaKeys
{
    const uint ExtendedKey = 1, KeyUp = 2;

    public static void Press(MediaButton button)
    {
        byte key = button switch { MediaButton.Next => 0xB0, MediaButton.Previous => 0xB1, _ => 0xB3 };
        keybd_event(key, 0, ExtendedKey, 0);
        keybd_event(key, 0, ExtendedKey | KeyUp, 0);
    }

    [DllImport("user32.dll")]
    static extern void keybd_event(byte key, byte scan, uint flags, nuint extra);
}
