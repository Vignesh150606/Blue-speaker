using System.ComponentModel;
using BlueSpeaker.Core;

namespace BlueSpeaker.App;

/// <summary>One of several phones in the window, with its own volume.</summary>
public sealed class PhoneRow(PlayingPhone phone, Action<uint, int> setVolume) : INotifyPropertyChanged
{
    int _volume = phone.Volume ?? 0;

    public event PropertyChangedEventHandler? PropertyChanged;
    public uint Id => phone.Id;
    public string Name => phone.Name;
    public string Label => $"Volume of {phone.Name}";
    public string Percent => $"{_volume} %";

    public double Volume
    {
        get => _volume;
        set
        {
            int percent = (int)Math.Round(value);
            if (Math.Abs(percent - 100) < 5) percent = 100; // easy to stop exactly at 100
            if (percent == _volume) return;
            Show(percent);
            setVolume(Id, percent);
        }
    }

    /// <summary>The phone itself, or the large dial, changed it.</summary>
    public void Show(int percent)
    {
        if (percent == _volume) return;
        _volume = percent;
        PropertyChanged?.Invoke(this, new(nameof(Volume)));
        PropertyChanged?.Invoke(this, new(nameof(Percent)));
    }
}
