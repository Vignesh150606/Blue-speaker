using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BlueSpeaker.Core;

namespace BlueSpeaker.App;

public partial class MainWindow : Window
{
    const string Website = "blue-speaker.vercel.app";

    readonly Settings _settings;
    readonly SpeakerServer _server;
    readonly LoopbackSource _source;
    /// <summary>One press of a volume key, in percent. Phones usually have 15 steps.</summary>
    const int VolumeStep = 7;

    readonly LaptopMute _mute;
    readonly PlayerWatch _player;
    readonly SongWatch _song;
    readonly VolumeKeys _keys;
    int _volumeBeforeMute;
    static readonly SoundApp AllApps = new("", "All apps");
    bool _listingApps;
    bool _showingVolume;
    string? _captureProblem;
    volatile float _left, _right;
    /// <summary>What the laptop's player does, or null if it does not say.</summary>
    PlayerState? _playerState;

    public MainWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _mute = new LaptopMute(settings);
        MuteSwitch.IsChecked = settings.MuteLaptop;
        TwoPhonesSwitch.IsChecked = settings.TwoPhones;
        AutostartSwitch.IsChecked = Autostart.IsOn;
        _keys = new VolumeKeys(this);
        _keys.StepPressed += direction => ChangeVolume(volume => StepVolume(volume, direction));
        _keys.MutePressed += () => ChangeVolume(ToggleMute);
        Grille.Level = () => (_left, _right);

        var source = _source = new LoopbackSource { Program = settings.SoundFrom?.Program };
        ListApps([]);
        source.ProblemChanged += problem => OnUi(() => { _captureProblem = problem; Refresh(); });
        _server = new SpeakerServer(new ServerOptions(settings.LaptopId, Environment.MachineName), source, settings.Phones) { TwoPhones = settings.TwoPhones };
        _server.Level += (left, right) => { _left = left; _right = right; };
        _server.PlayingChanged += () => OnUi(Refresh);
        _server.VolumeChanged += _ => OnUi(ShowVolume);
        _server.ButtonPressed += MediaKeys.Press;
        _server.PairingCodeChanged += () => OnUi(Refresh);
        _server.PhonesChanged += phones => OnUi(() => { settings.Phones = phones; settings.Save(); Refresh(); });
        // The code contains this laptop's addresses, which change with the network.
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;

        settings.Save(); // keeps the laptop's id from the very first start
        _server.Start();
        _player = new PlayerWatch((state, reading) =>
        {
            _server.Follow(reading); // first, so that a pause goes out with the position it stopped at
            _server.Player = state;
            OnUi(() =>
            {
                if (state == _playerState) return;
                _playerState = state;
                Refresh();
            });
        });
        _server.JumpAsked += _player.Jump;
        _song = new SongWatch(song => _server.Song = song);
        Refresh();

        OnSwitch(MuteSwitch, on => { settings.MuteLaptop = on; settings.Save(); Refresh(); });
        OnSwitch(TwoPhonesSwitch, on => { settings.TwoPhones = on; settings.Save(); _server.TwoPhones = on; });
        OnSwitch(AutostartSwitch, Autostart.Set);
    }

    void OnUi(Action action) => Dispatcher.BeginInvoke(action);
    void OnNetworkChanged(object? sender, EventArgs e) => OnUi(Refresh);

    void Refresh()
    {
        IReadOnlyList<PlayingPhone> phonesPlaying = [.. _server.Playing.OrderBy(p => p.Part)];
        bool playing = phonesPlaying.Count > 0, both = phonesPlaying.Count == 2;
        bool wantsSecond = phonesPlaying.Count == 1 && _settings.TwoPhones; // so keep showing the code
        WaitingPanel.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PlayingPanel.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        CodePlate.Visibility = playing && !wantsSecond ? Visibility.Collapsed : Visibility.Visible;
        Speaker.Visibility = playing && !wantsSecond ? Visibility.Visible : Visibility.Collapsed;
        Sides.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        Grille.Split = both;
        bool quiet = _playerState is { Playing: false };
        Grille.Asleep = quiet;
        Lamp.Fill = (Brush)FindResource(quiet ? "HoleBrush" : "LampBrush");
        PlayingOn.Text = quiet ? "Ready to play on" : "Playing on";
        LeftName.Text = both ? phonesPlaying[0].Name : "";
        RightName.Text = both ? phonesPlaying[1].Name : "";
        PlayingText.Text = !wantsSecond ? "You can minimise this window, but keep it open."
            : phonesPlaying[0].CanShare ? "Now connect the second phone. If it is new here, scan the code with it. Until then this one plays both sides."
            : "Its Blue Speaker app is too old to play together with a second phone. Get the update from " + Website + ".";
        AutostartSwitch.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PhoneName.Text = both ? "Two phones" : playing ? phonesPlaying[0].Name : "";
        _mute.Set(playing && _settings.MuteLaptop);
        ShowVolume();

        IReadOnlyList<PairedPhone> phones = _server.Phones();
        PhonesPanel.Visibility = phones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneList.ItemsSource = phones;
        WaitingTitle.Text = phones.Count > 0 ? "Ready for your phone" : "Scan this with your phone";
        WaitingText.Text = phones.Count > 0
            ? "Open Blue Speaker on the phone and choose this laptop, or scan the code to add another phone."
            : $"Open the Blue Speaker app on your phone and scan the code. Get the app at {Website}.";

        bool offline = NetworkAddresses.Find().All(a => a.Rank == 2);
        Problem.Text = _captureProblem ??
            (playing && _source.ProgramIsMissing ? $"{_settings.SoundFrom?.Name} is not open on this laptop, so there is nothing to hear yet." : null) ??
            (offline && !playing ? "This laptop is not on a network. Join the same Wi-Fi as the phone, or the phone\u2019s hotspot." : "");
        Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!playing || wantsSecond) Code.Text = _server.PairingCode();
    }

    void ShowVolume()
    {
        int? volume = _server.Volume;
        bool keys = volume is not null && _settings.MuteLaptop;
        _keys.Set(keys);
        VolumeRow.Visibility = volume is null ? Visibility.Collapsed : Visibility.Visible;
        VolumeHint.Text = volume is null ? "Set the volume on the phone. To set it here, update the phone app."
            : volume > 100 ? "Extra loud. Quiet videos gain the most. If it sounds rough, turn it down a little."
            : volume == 100 && VolumeSlider.Value > 100 ? "The phone gets extra loud only on its own speaker, not on headphones."
            : keys ? "The volume keys on this laptop now control the phone." : "";
        VolumeHint.Visibility = VolumeHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (volume is null) return;
        _showingVolume = true;
        VolumeSlider.Value = volume.Value;
        _showingVolume = false;
        VolumeText.Text = $"{volume} %";
    }

    /// <summary>Shows the apps to choose from, and always the chosen one, even while it is closed.</summary>
    void ListApps(IReadOnlyList<SoundApp> apps)
    {
        SoundApp chosen = _settings.SoundFrom is { } saved
            ? apps.FirstOrDefault(a => a.Program.Equals(saved.Program, StringComparison.OrdinalIgnoreCase)) ?? saved : AllApps;
        _listingApps = true;
        SoundFrom.ItemsSource = new[] { AllApps, chosen }.Concat(apps).Distinct().ToList();
        SoundFrom.SelectedItem = chosen;
        _listingApps = false;
    }

    void OnSoundFromOpened(object sender, EventArgs e) => ListApps(SoundApps.List());

    void OnSoundFrom(object sender, SelectionChangedEventArgs e)
    {
        if (_listingApps || SoundFrom.SelectedItem is not SoundApp app) return;
        _settings.SoundFrom = app == AllApps ? null : app;
        _settings.Save();
        _source.Program = _settings.SoundFrom?.Program;
    }

    void ChangeVolume(Func<int, int> change)
    {
        if (_server.Volume is not { } now) return;
        _server.SetVolume(Math.Clamp(change(now), 0, SpeakerServer.MaxVolume));
        ShowVolume();
    }

    /// <summary>The keys stop at 100 %. Going beyond is a choice made with the slider.</summary>
    static int StepVolume(int volume, int direction) =>
        direction > 0 ? Math.Max(volume, Math.Min(volume + VolumeStep, 100)) : volume - VolumeStep;

    int ToggleMute(int volume)
    {
        if (volume == 0) return _volumeBeforeMute > 0 ? _volumeBeforeMute : 30;
        _volumeBeforeMute = volume;
        return 0;
    }

    void OnVolumeSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showingVolume) return;
        int percent = (int)Math.Round(e.NewValue);
        ChangeVolume(_ => Math.Abs(percent - 100) < 5 ? 100 : percent); // easy to stop exactly at 100
    }

    void OnDisconnect(object sender, RoutedEventArgs e) => _server.Disconnect();

    void OnSwap(object sender, RoutedEventArgs e) => _server.SwapSides();

    void OnForget(object sender, RoutedEventArgs e) => _server.Forget((PairedPhone)((Button)sender).DataContext);

    /// <summary>Unlike Click, this also hears screen readers and other tools that flip a switch.</summary>
    static void OnSwitch(CheckBox box, Action<bool> changed)
    {
        box.Checked += (_, _) => changed(true);
        box.Unchecked += (_, _) => changed(false);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _keys.Set(false);
        _player.Dispose();
        _song.Dispose();
        _server.Dispose();
        _mute.Dispose();
    }
}
