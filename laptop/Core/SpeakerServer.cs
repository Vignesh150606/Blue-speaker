using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace BlueSpeaker.Core;

public sealed record ServerOptions(byte[] LaptopId, string LaptopName, int Port = Protocol.DefaultLaptopPort);

/// <summary>
/// Announces this laptop, pairs phones and streams audio to one phone at a time.
/// Events can arrive on any thread.
/// </summary>
public sealed class SpeakerServer : IDisposable
{
    const int BeaconEveryMs = 1000, PhoneTimeoutMs = 5000;
    /// <summary>Windows delivers sound every 10 ms while anything plays, so this long without any means it stopped.</summary>
    const int StoppedAfterMs = 50;
    /// <summary>Some apps play silence forever. Stop sending after this much of it, to save the phone's battery.</summary>
    const int MaxSilentPackets = 400;
    const int MaxPending = 4;

    readonly ServerOptions _options;
    readonly IAudioSource _source;
    readonly Socket _socket;
    readonly object _gate = new();
    readonly List<PairedPhone> _phones;
    readonly List<PhoneSession> _pending = [];
    readonly byte[] _block = new byte[Protocol.AudioBytes];
    readonly Thread _receiver;
    readonly System.Threading.Timer _timer;
    PhoneSession? _active;
    int _blockFill, _silentPackets;
    long _lastSound, _nextBeacon;
    bool _idle = true, _closing;

    public byte[] PairingSecret { get; private set; } = RandomNumberGenerator.GetBytes(Protocol.SecretSize);
    public int Port { get; }

    /// <summary>The phone now playing, or null.</summary>
    public event Action<PairedPhone?>? PhoneChanged;
    /// <summary>The list of paired phones changed and should be saved.</summary>
    public event Action<IReadOnlyList<PairedPhone>>? PhonesChanged;
    /// <summary>The pairing code was used up. Show a new one.</summary>
    public event Action? PairingCodeChanged;
    /// <summary>Loudness of each block sent, from 0 to 1.</summary>
    public event Action<float>? Level;
    /// <summary>Someone used the volume buttons on the phone.</summary>
    public event Action<int>? VolumeChanged;
    /// <summary>Someone pressed play, next or previous on the phone.</summary>
    public event Action<MediaButton>? ButtonPressed;

    public SpeakerServer(ServerOptions options, IAudioSource source, IEnumerable<PairedPhone> phones)
    {
        _options = options;
        _source = source;
        _phones = [.. phones];

        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
        // Without this, Windows reports a phone that went away as an error on the next receive.
        const int SIO_UDP_CONNRESET = unchecked((int)0x9800000C);
        _socket.IOControl(SIO_UDP_CONNRESET, [0, 0, 0, 0], null);
        try
        {
            _socket.Bind(new IPEndPoint(IPAddress.Any, options.Port));
        }
        catch (SocketException)
        {
            _socket.Bind(new IPEndPoint(IPAddress.Any, 0)); // taken: any port works, it is in the QR code
        }
        Port = ((IPEndPoint)_socket.LocalEndPoint!).Port;

        _receiver = new Thread(ReceiveLoop) { IsBackground = true, Name = "Network" };
        _timer = new System.Threading.Timer(_ => Tick());
    }

    public void Start()
    {
        _receiver.Start();
        _source.Data += OnSound;
        _source.Start();
        _timer.Change(0, 20);
    }

    /// <summary>What the QR code says.</summary>
    public string PairingCode() => Protocol.PairingCode(_options.LaptopId, PairingSecret, Port,
        NetworkAddresses.Find().Take(4).Select(a => a.Address.GetAddressBytes()));

    /// <summary>The phone's volume in percent. Null without a phone, or if its app is too old to say.</summary>
    public int? Volume { get { lock (_gate) return _active?.Volume; } }

    /// <summary>100 is the most Android offers. Above that the phone makes the sound itself louder.</summary>
    public const byte MaxVolume = 200;

    public void SetVolume(int percent)
    {
        lock (_gate)
        {
            if (_active?.Volume is null) return;
            _active.AskForVolume(percent);
            _active.SendStatus(_idle);
        }
    }

    public void Disconnect() => End(ByeReason.Disconnected);

    public void Forget(PairedPhone phone)
    {
        bool playing;
        lock (_gate)
        {
            _phones.RemoveAll(p => p.PhoneId.AsSpan().SequenceEqual(phone.PhoneId));
            _pending.RemoveAll(s => s.Phone.PhoneId.AsSpan().SequenceEqual(phone.PhoneId));
            playing = _active?.Phone.PhoneId.AsSpan().SequenceEqual(phone.PhoneId) == true;
        }
        if (playing) End(ByeReason.Removed);
        PhonesChanged?.Invoke(Phones());
    }

    public IReadOnlyList<PairedPhone> Phones()
    {
        lock (_gate) return [.. _phones];
    }

    void End(ByeReason? reason)
    {
        lock (_gate)
        {
            if (_active is null) return;
            if (reason is { } r) _active.SendBye(r);
            _active.Dispose();
            _active = null;
        }
        PhoneChanged?.Invoke(null);
    }

    // ---- Sound ----

    void OnSound(ReadOnlyMemory<byte> data)
    {
        ReadOnlySpan<byte> left = data.Span;
        lock (_gate)
        {
            _lastSound = Environment.TickCount64;
            while (left.Length > 0)
            {
                int take = Math.Min(left.Length, _block.Length - _blockFill);
                left[..take].CopyTo(_block.AsSpan(_blockFill));
                _blockFill += take;
                left = left[take..];
                if (_blockFill == _block.Length) SendBlock();
            }
        }
    }

    void SendBlock()
    {
        _blockFill = 0;
        bool silent = !_block.AsSpan().ContainsAnyExcept((byte)0);
        _silentPackets = silent ? _silentPackets + 1 : 0;
        if (_silentPackets > MaxSilentPackets)
        {
            SetIdle(true);
            return;
        }
        SetIdle(false);
        _active?.SendAudio(silent ? [] : _block);
        if (_active is not null) Level?.Invoke(silent ? 0 : Loudness(_block));
    }

    void SetIdle(bool idle)
    {
        if (idle == _idle) return;
        _idle = idle;
        // Tell the phone at once, so it knows the sound ended and packets were not lost.
        if (idle)
        {
            _active?.SendStatus(true);
            Level?.Invoke(0);
        }
    }

    static float Loudness(byte[] block)
    {
        double sum = 0;
        ReadOnlySpan<short> samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(block);
        foreach (short s in samples) sum += (double)s * s;
        return (float)(Math.Sqrt(sum / samples.Length) / 32768);
    }

    // ---- Timed work ----

    void Tick()
    {
        bool timedOut = false;
        long now = Environment.TickCount64;
        lock (_gate)
        {
            if (_closing) return;
            if (!_idle && now - _lastSound > StoppedAfterMs)
            {
                if (_blockFill > 0)
                {
                    _block.AsSpan(_blockFill).Clear();
                    SendBlock();
                }
                SetIdle(true);
            }
            timedOut = _active is not null && now - _active.LastHeard > PhoneTimeoutMs;
            _pending.RemoveAll(s =>
            {
                if (now - s.LastHeard <= PhoneTimeoutMs) return false;
                s.Dispose();
                return true;
            });
        }
        if (timedOut) End(null);
        if (now >= _nextBeacon)
        {
            _nextBeacon = now + BeaconEveryMs;
            SendBeacons();
        }
    }

    /// <summary>
    /// Besides announcing the laptop, this is what gets phones through Windows Firewall:
    /// Windows accepts replies to a broadcast even when it blocks every other incoming packet.
    /// </summary>
    void SendBeacons()
    {
        byte[] beacon = Protocol.SetupPacket(Protocol.Beacon, _options.LaptopId);
        foreach (NetworkAddresses.Local local in NetworkAddresses.Find())
        {
            try
            {
                _socket.SendTo(beacon, new IPEndPoint(local.Broadcast, Protocol.BeaconPort));
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                // This network went away. The next round looks again.
            }
        }
    }

    // ---- Network ----

    void ReceiveLoop()
    {
        byte[] buffer = new byte[2048];
        while (!_closing)
        {
            EndPoint from = new IPEndPoint(IPAddress.Any, 0);
            int length;
            try
            {
                length = _socket.ReceiveFrom(buffer, ref from);
            }
            catch (SocketException) when (!_closing)
            {
                continue;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                return;
            }

            ReadOnlySpan<byte> packet = buffer.AsSpan(0, length);
            byte type = Protocol.SetupType(packet, out byte version);
            if (type == Protocol.Hello) OnHello(packet, version, from);
            else if (type == 0) OnSessionPacket(packet, from);
        }
    }

    void OnHello(ReadOnlySpan<byte> packet, byte version, EndPoint from)
    {
        if (version != Protocol.Version)
        {
            Reply(Protocol.SetupPacket(Protocol.WrongVersion), from);
            return;
        }
        if (packet.Length < Protocol.SetupHeaderSize + Protocol.KeyIdSize) return;
        byte[] keyId = packet.Slice(Protocol.SetupHeaderSize, Protocol.KeyIdSize).ToArray();

        lock (_gate)
        {
            if (_closing) return;
            byte[]? secret = Protocol.KeyId(PairingSecret).AsSpan().SequenceEqual(keyId)
                ? PairingSecret
                : _phones.FirstOrDefault(p => Protocol.KeyId(p.Secret).AsSpan().SequenceEqual(keyId))?.Secret;
            if (secret is null)
            {
                Reply(Protocol.SetupPacket(Protocol.UnknownKey, keyId), from);
                return;
            }

            byte[]? body = Protocol.OpenSetup(packet, Protocol.Derive(secret, [], "hello"));
            if (body is null || Protocol.ReadHello(body) is not { } hello) return;

            // The phone repeats HELLO until it hears back, so answer repeats with the same session.
            PhoneSession? session = _pending.Append(_active)
                .FirstOrDefault(s => s is not null && s.PhoneNonce.AsSpan().SequenceEqual(hello.PhoneNonce));
            if (session is null)
            {
                if (_pending.Count >= MaxPending)
                {
                    _pending[0].Dispose();
                    _pending.RemoveAt(0);
                }
                session = new PhoneSession(_socket, new(hello.PhoneId, hello.Name, secret), hello.PhoneNonce, from, _options.LaptopName);
                _pending.Add(session);
            }
            Reply(session.WelcomePacket, from);
        }
    }

    void OnSessionPacket(ReadOnlySpan<byte> packet, EndPoint from)
    {
        if (packet.Length < Protocol.SessionHeaderSize) return;
        uint id = BinaryPrimitives.ReadUInt32BigEndian(packet[1..]);
        PhoneSession? started = null;
        bool newPhone = false, ended = false;
        int? volume = null;
        MediaButton? button = null;

        lock (_gate)
        {
            if (_active?.Id == id)
            {
                int? before = _active.Volume;
                byte type = _active.Receive(packet, from);
                if (_active.Volume != before) volume = _active.Volume;
                button = _active.TakePress();
                ended = type == Protocol.PhoneBye;
                if (type == Protocol.Ping) _active.SendStatus(_idle);
            }
            else if (_pending.FirstOrDefault(s => s.Id == id) is { } session &&
                session.Receive(packet, from) == Protocol.Ping)
            {
                started = session;
                _pending.Remove(session);
                if (_active is not null)
                {
                    bool samePhone = _active.Phone.PhoneId.AsSpan().SequenceEqual(session.Phone.PhoneId);
                    if (!samePhone) _active.SendBye(ByeReason.AnotherPhone);
                    _active.Dispose();
                }
                _active = session;
                session.SendStatus(_idle);
                newPhone = Remember(session.Phone);
            }
        }

        if (button is { } pressed) ButtonPressed?.Invoke(pressed);
        if (ended) End(null);
        else if (volume is { } percent) VolumeChanged?.Invoke(percent);
        if (started is null) return;
        if (newPhone)
        {
            PhonesChanged?.Invoke(Phones());
            PairingCodeChanged?.Invoke();
        }
        PhoneChanged?.Invoke(started.Phone);
    }

    /// <summary>Saves a phone that just paired and retires the code it used.</summary>
    bool Remember(PairedPhone phone)
    {
        if (!phone.Secret.AsSpan().SequenceEqual(PairingSecret)) return false;
        _phones.RemoveAll(p => p.PhoneId.AsSpan().SequenceEqual(phone.PhoneId));
        _phones.Add(phone);
        PairingSecret = RandomNumberGenerator.GetBytes(Protocol.SecretSize);
        return true;
    }

    void Reply(byte[] packet, EndPoint to)
    {
        try
        {
            _socket.SendTo(packet, to);
        }
        catch (SocketException)
        {
            // The phone repeats itself, so losing one answer is fine.
        }
    }

    public void Dispose()
    {
        lock (_gate) _closing = true; // first, or a phone that waits for this laptop would come straight back
        End(ByeReason.Quit);
        _source.Data -= OnSound;
        _timer.Dispose();
        _source.Dispose();
        _socket.Dispose();
        if (_receiver.IsAlive) _receiver.Join(1000);
    }
}
