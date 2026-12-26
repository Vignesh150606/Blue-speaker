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
        SharingChoice.SelectedIndex = (int)settings.Sharing;
        RoomList.ItemsSource = _rows;
        AutostartSwitch.IsChecked = Autostart.IsOn;
        _keys = new VolumeKeys(this);
        _keys.StepPressed += direction => ChangeVolume(volume => StepVolume(volume, direction));
        _keys.MutePressed += () => ChangeVolume(ToggleMute);
        Grille.Level = () => (_left, _right);

        var source = _source = new LoopbackSource { Program = settings.SoundFrom?.Program };
        ListApps([]);
        source.ProblemChanged += problem => OnUi(() => { _captureProblem = problem; Refresh(); });
        _server = new SpeakerServer(new ServerOptions(settings.LaptopId, Environment.MachineName), source, settings.Phones) { Sharing = settings.Sharing };
        _server.Level += (left, right) => { _left = left; _right = right; };
        _server.PlayingChanged += () => OnUi(() => { NoticeNewPhones(); Refresh(); });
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
        OnSwitch(AutostartSwitch, Autostart.Set);
    }

    readonly System.Collections.ObjectModel.ObservableCollection<PhoneRow> _rows = [];
    int _phonesBefore;

    /// <summary>Whether the code is on show for another phone, while the first ones play.</summary>
    bool _adding;

    /// <summary>Known phones connect without the code, so it need not hide the speaker for them.</summary>
    bool NeedsNewPhone => _settings.Sharing != Sharing.One && _settings.Phones.Count < 2;

    void NoticeNewPhones()
    {
        int now = _server.Playing.Count;
        if (now > _phonesBefore || now == 0) _adding = _phonesBefore == 0 && now == 1 && NeedsNewPhone; // the next one has to scan the code
        _phonesBefore = now;
    }

    void OnSharing(object sender, SelectionChangedEventArgs e)
    {
        if (_server is null || SharingChoice.SelectedIndex < 0) return; // still starting
        _settings.Sharing = (Sharing)SharingChoice.SelectedIndex;
        _settings.Save();
        _server.Sharing = _settings.Sharing;
        _adding = _server.Playing.Count == 1 && NeedsNewPhone;
        Refresh();
    }

    void OnAddPhone(object sender, RoutedEventArgs e)
    {
        _adding = !_adding;
        Refresh();
    }

    void OnUi(Action action) => Dispatcher.BeginInvoke(action);
    void OnNetworkChanged(object? sender, EventArgs e) => OnUi(Refresh);

    void Refresh()
    {
        IReadOnlyList<PlayingPhone> phonesPlaying = [.. _server.Playing.OrderBy(p => p.Part)];
        bool playing = phonesPlaying.Count > 0, both = phonesPlaying.Count == 2 && _settings.Sharing == Sharing.Sides;
        int places = _settings.Sharing switch { Sharing.Room => SpeakerServer.MaxRoom, Sharing.Sides => 2, _ => 1 };
        bool hasRoom = playing && phonesPlaying.Count < places, adding = hasRoom && _adding;
        WaitingPanel.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PlayingPanel.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        CodePlate.Visibility = playing && !adding ? Visibility.Collapsed : Visibility.Visible;
        Speaker.Visibility = playing && !adding ? Visibility.Visible : Visibility.Collapsed;
        Sides.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        Grille.Split = both;
        bool quiet = _playerState is { Playing: false };
        Grille.Asleep = quiet;
        Lamp.Fill = (Brush)FindResource(quiet ? "HoleBrush" : "LampBrush");
        PlayingOn.Text = quiet ? "Ready to play on" : "Playing on";
        LeftName.Text = both ? phonesPlaying[0].Name : "";
        RightName.Text = both ? phonesPlaying[1].Name : "";
        AddPhone.Visibility = hasRoom ? Visibility.Visible : Visibility.Collapsed;
        AddPhone.Content = adding ? "Back to the speaker" : "Add a phone";
        PlayingText.Text = !adding ? "You can minimise this window, but keep it open."
            : phonesPlaying.All(p => p.CanShare) ? "Open Blue Speaker on the next phone and choose this laptop. If it is new here, scan the code with it. Connect one phone at a time."
            : "Its Blue Speaker app is too old to play together with other phones. Get the update from " + Website + ".";
        AutostartSwitch.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        PhoneName.Text = phonesPlaying.Count > 1 ? $"{phonesPlaying.Count} phones" : playing ? phonesPlaying[0].Name : "";
        SharingHint.Text = _settings.Sharing switch
        {
            Sharing.Sides => "Two phones make one large speaker, with a side each.",
            Sharing.Room => $"Up to {SpeakerServer.MaxRoom} phones play the same sound at the same time.",
            _ => "Another phone that connects takes over.",
        };
        // A room needs the space for its phones.
        bool many = phonesPlaying.Count > 2 && !adding;
        PlayingText.Visibility = many ? Visibility.Collapsed : Visibility.Visible;
        SharingHint.Visibility = many ? Visibility.Collapsed : Visibility.Visible;
        ShowRows(phonesPlaying);
        _mute.Set(playing && _settings.MuteLaptop);
        ShowVolume();

        IReadOnlyList<PairedPhone> phones = _server.Phones();
        PhonesPanel.Visibility = phones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneList.ItemsSource = phones;
        WaitingTitle.Text = phones.Count > 0 ? "Ready for your phone" : "Scan this with your phone";
        WaitingText.Text = phones.Count > 0
            ? "Open Blue Speaker on the phone and choose this laptop, or scan the code to add another phone."
            : $"Open the Blue Speaker app on your phone and scan the code. Get the app at {Website}.";

        string? wifi = NetworkName.Wifi();
        NetworkText.Text = wifi is null ? "" : $"This laptop is on the Wi-Fi \u201C{wifi}\u201D. The phone has to be on it too, or be its hotspot.";
        NetworkText.Visibility = wifi is null ? Visibility.Collapsed : Visibility.Visible;

        bool offline = NetworkAddresses.Find().All(a => a.Rank == 2);
        Problem.Text = _captureProblem ??
            (playing && _source.ProgramIsMissing ? $"{_settings.SoundFrom?.Name} is not open on this laptop, so there is nothing to hear yet." : null) ??
            (offline && !playing ? "This laptop is not on a network. Join the same Wi-Fi as the phone, or the phone\u2019s hotspot." : "");
        Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!playing || adding) Code.Text = _server.PairingCode();
    }

    void ShowRows(IReadOnlyList<PlayingPhone> phones)
    {
        // Kept while the phones stay the same, so that a slider can be held.
        if (phones.Count < 2) _rows.Clear();
        else if (!_rows.Select(r => r.Id).SequenceEqual(phones.Select(p => p.Id)))
        {
            _rows.Clear();
            foreach (PlayingPhone phone in phones) _rows.Add(new PhoneRow(phone, (id, percent) => { _server.SetVolume(id, percent); ShowVolume(); }));
        }
        RoomList.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (PlayingPhone phone in phones)
            if (phone.Volume is { } volume) _rows.FirstOrDefault(r => r.Id == phone.Id)?.Show(volume);
    }

    void ShowVolume()
    {
        ShowRows([.. _server.Playing.OrderBy(p => p.Part)]);
        int? volume = _server.Volume;
        bool keys = volume is not null && _settings.MuteLaptop;
        _keys.Set(keys);
        Dial.Visibility = Readout.Visibility = volume is null ? Visibility.Collapsed : Visibility.Visible;
        VolumeHint.Text = volume is null ? "Set the volume on the phone. To set it here, update the phone app."
            : volume > 100 ? "Extra loud. Quiet videos gain the most. If it sounds rough, turn it down a little."
            : volume == 100 && Dial.Value > 100 ? "The phone gets extra loud only on its own speaker, not on headphones."
            : keys && _server.Playing.Count == 1 ? "The volume keys on this laptop now control the phone." : "";
        VolumeHint.Visibility = VolumeHint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (volume is null) return;
        _showingVolume = true;
        Dial.Value = volume.Value;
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

    /// <summary>The keys stop at 100 %. Going beyond is a choice made with the dial.</summary>
    static int StepVolume(int volume, int direction) =>
        direction > 0 ? Math.Max(volume, Math.Min(volume + VolumeStep, 100)) : volume - VolumeStep;

    int ToggleMute(int volume)
    {
        if (volume == 0) return _volumeBeforeMute > 0 ? _volumeBeforeMute : 30;
        _volumeBeforeMute = volume;
        return 0;
    }

    void OnQuieter(object sender, RoutedEventArgs e) => Dial.Step(-VolumeStep);
    void OnLouder(object sender, RoutedEventArgs e) => Dial.Step(VolumeStep);

    void OnDial(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_showingVolume) return;
        int percent = (int)Math.Round(e.NewValue);
        ChangeVolume(_ => percent);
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
