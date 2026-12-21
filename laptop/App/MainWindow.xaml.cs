using System.ComponentModel;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using BlueSpeaker.Core;

namespace BlueSpeaker.App;

public partial class MainWindow : Window
{
    const string Website = "blue-speaker.vercel.app";

    readonly Settings _settings;
    readonly SpeakerServer _server;
    readonly LaptopMute _mute;
    PairedPhone? _phone;
    string? _captureProblem;
    volatile float _level;

    public MainWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _mute = new LaptopMute(settings);
        MuteSwitch.IsChecked = settings.MuteLaptop;
        Grille.Level = () => _level;

        var source = new LoopbackSource();
        source.ProblemChanged += problem => OnUi(() => { _captureProblem = problem; Refresh(); });
        _server = new SpeakerServer(new ServerOptions(settings.LaptopId, Environment.MachineName), source, settings.Phones);
        _server.Level += level => _level = level;
        _server.PhoneChanged += phone => OnUi(() => { _phone = phone; Refresh(); });
        _server.PairingCodeChanged += () => OnUi(Refresh);
        _server.PhonesChanged += phones => OnUi(() => { settings.Phones = phones; settings.Save(); Refresh(); });
        // The code contains this laptop's addresses, which change with the network.
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;

        settings.Save(); // keeps the laptop's id from the very first start
        _server.Start();
        Refresh();
    }

    void OnUi(Action action) => Dispatcher.BeginInvoke(action);
    void OnNetworkChanged(object? sender, EventArgs e) => OnUi(Refresh);

    void Refresh()
    {
        bool playing = _phone is not null;
        CodePlate.Visibility = WaitingPanel.Visibility = playing ? Visibility.Collapsed : Visibility.Visible;
        Grille.Visibility = PlayingPanel.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        PhoneName.Text = _phone?.Name ?? "";
        _mute.Set(playing && _settings.MuteLaptop);

        IReadOnlyList<PairedPhone> phones = _server.Phones();
        PhonesPanel.Visibility = phones.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PhoneList.ItemsSource = phones;
        WaitingTitle.Text = phones.Count > 0 ? "Ready for your phone" : "Scan this with your phone";
        WaitingText.Text = phones.Count > 0
            ? "Open Blue Speaker on the phone and choose this laptop, or scan the code to add another phone."
            : $"Open the Blue Speaker app on your phone and scan the code. Get the app at {Website}.";

        bool offline = NetworkAddresses.Find().All(a => a.Rank == 2);
        Problem.Text = _captureProblem ??
            (offline && !playing ? "This laptop is not on a network. Join the same Wi-Fi as the phone, or the phone\u2019s hotspot." : "");
        Problem.Visibility = Problem.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!playing) Code.Text = _server.PairingCode();
    }

    void OnDisconnect(object sender, RoutedEventArgs e) => _server.Disconnect();

    void OnForget(object sender, RoutedEventArgs e) => _server.Forget((PairedPhone)((Button)sender).DataContext);

    void OnMuteSwitch(object sender, RoutedEventArgs e)
    {
        _settings.MuteLaptop = MuteSwitch.IsChecked == true;
        _settings.Save();
        Refresh();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        NetworkChange.NetworkAddressChanged -= OnNetworkChanged;
        _server.Dispose();
        _mute.Dispose();
    }
}
