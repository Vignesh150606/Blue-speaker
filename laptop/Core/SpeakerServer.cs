using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace BlueSpeaker.Core;

/// <param name="CanShare">Whether its app is new enough to play together with another phone.</param>
/// <param name="Volume">In percent, or null if its app is too old to say.</param>
/// <param name="Id">Tells phones with the same name apart. A phone that reconnects gets a new one.</param>
public sealed record PlayingPhone(string Name, Part Part, bool CanShare, int? Volume, uint Id);

/// <summary>What several phones do: the newest one plays alone, two play one side each, or all play everything.</summary>
public enum Sharing { One, Sides, Room }

public sealed record ServerOptions(byte[] LaptopId, string LaptopName, int Port = Protocol.DefaultLaptopPort);

/// <summary>
/// Announces this laptop, pairs phones and streams audio to one phone, to two as left and right, or to a room full.
/// Events can arrive on any thread.
/// </summary>
public sealed class SpeakerServer : IDisposable
{
    const int BeaconEveryMs = 1000, PhoneTimeoutMs = 5000;
    /// <summary>Windows delivers sound every 10 ms while anything plays, so this long without any means it stopped.</summary>
    const int StoppedAfterMs = 50;
    /// <summary>Some apps play silence forever. Stop sending after this much of it, to save the phone's battery.</summary>
    const int MaxSilentPackets = 400;
    const int MaxPending = 8;
    /// <summary>Each phone gets its own copy of the sound over Wi-Fi, about 1.7 Mbit a second.</summary>
    public const int MaxRoom = 6;

    readonly ServerOptions _options;
    readonly IAudioSource _source;
    readonly Socket _socket;
    readonly object _gate = new();
    readonly List<PairedPhone> _phones;
    readonly List<PhoneSession> _pending = [];
    readonly byte[] _block = new byte[Protocol.AudioBytes];
    readonly Thread _receiver;
    readonly System.Threading.Timer _timer;
    /// <summary>The phones now playing, oldest first. With two sides, the first plays the left one unless swapped.</summary>
    readonly List<PhoneSession> _playing = [];
    readonly byte[] _side = new byte[Protocol.AudioBytes];
    bool _swapped;
    Sharing _sharing;
    int _blockFill, _silentPackets;
    long _lastSound, _nextBeacon;
    /// <summary>Counts every block sent. With <see cref="_start"/> it gives each block its time.</summary>
    long _blocks;
    /// <summary>When block 0 was captured, or would have been, by <see cref="Clock"/>.</summary>
    double _start;
    int _sharedDelayMs;
    bool _idle = true, _closing;

    public byte[] PairingSecret { get; private set; } = RandomNumberGenerator.GetBytes(Protocol.SecretSize);
    public int Port { get; }

    /// <summary>Phones started or stopped playing, or changed sides. See <see cref="Playing"/>.</summary>
    public event Action? PlayingChanged;
    /// <summary>The list of paired phones changed and should be saved.</summary>
    public event Action<IReadOnlyList<PairedPhone>>? PhonesChanged;
    /// <summary>The pairing code was used up. Show a new one.</summary>
    public event Action? PairingCodeChanged;
    /// <summary>Loudness of the left and right side of each block sent, from 0 to 1.</summary>
    public event Action<float, float>? Level;
    /// <summary>Someone used the volume buttons on the phone.</summary>
    public event Action<int>? VolumeChanged;
    /// <summary>Someone pressed play, next or previous on the phone.</summary>
    public event Action<MediaButton>? ButtonPressed;
    /// <summary>A phone asked to go on from this position in the song, in ms.</summary>
    public event Action<long>? JumpAsked;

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

    /// <summary>The loudest phone's volume in percent. Null without a phone, or if its app is too old to say.</summary>
    public int? Volume { get { lock (_gate) return _playing.Max(s => s.Volume); } }

    /// <summary>100 is the most Android offers. Above that the phone makes the sound itself louder.</summary>
    public const byte MaxVolume = 200;

    /// <summary>Sets the loudest phone's volume and turns the others with it, so the balance between them stays.</summary>
    public void SetVolume(int percent)
    {
        lock (_gate)
        {
            if (Volume is not { } before) return;
            int now = Math.Clamp(percent, 0, MaxVolume);
            foreach (PhoneSession session in _playing) session.TurnWith(before, now);
            SendStatuses();
        }
    }

    /// <summary>Sets the volume of one of several phones.</summary>
    public void SetVolume(uint id, int percent)
    {
        lock (_gate)
        {
            if (_playing.Find(s => s.Id == id) is not { Volume: not null } session) return;
            session.AskForVolume(percent);
            session.SendStatus(_idle, Due(), Now());
        }
    }

    PlayerState? _player;
    readonly PlayerClock _clock = new();

    NowPlaying Now() => new(_player, _songNumber, _clock.At(Environment.TickCount64));

    /// <summary>
    /// Tells where the player is in the song. The phones hear it with their next STATUS, and count
    /// on by themselves until then.
    /// </summary>
    public void Follow(PlayerReading? reading)
    {
        lock (_gate) _clock.Read(reading, Environment.TickCount64);
    }


    /// <summary>Tells the phones what the laptop's player does. Null if that is not known.</summary>
    public PlayerState? Player
    {
        set
        {
            lock (_gate)
            {
                if (_closing || _player == value) return;
                _player = value;
                SendStatuses();
            }
        }
    }

    /// <summary>Changes with every song, so the phone notices. 0 means there is none.</summary>
    byte _songNumber, _lastSongNumber;
    byte[][] _songPieces = [];

    /// <summary>What the player says it plays, for the phones to show. Null for nothing.</summary>
    public Song? Song
    {
        set
        {
            byte[][] pieces = value?.ToPieces() ?? [];
            lock (_gate)
            {
                if (_closing) return;
                _songPieces = pieces;
                if (value is not null) _lastSongNumber = _lastSongNumber == 255 ? (byte)1 : (byte)(_lastSongNumber + 1);
                _songNumber = value is null ? (byte)0 : _lastSongNumber;
                SendStatuses();
            }
        }
    }

    public IReadOnlyList<PlayingPhone> Playing
    {
        get { lock (_gate) return [.. _playing.Select(s => new PlayingPhone(s.Phone.Name, s.Part, s.NeededDelayMs is not null, s.Volume, s.Id))]; }
    }

    static int PlacesFor(Sharing sharing) => sharing switch { Sharing.Room => MaxRoom, Sharing.Sides => 2, _ => 1 };

    /// <summary>Whether another phone joins the ones that play, instead of taking over.</summary>
    public Sharing Sharing
    {
        get => _sharing;
        set
        {
            lock (_gate)
            {
                if (_sharing == value) return;
                // First send away those without a place, so that they do not change sides on their way out.
                while (_playing.Count > PlacesFor(value)) Remove(_playing[^1], ByeReason.AnotherPhone);
                _sharing = value;
                AssignParts();
            }
            PlayingChanged?.Invoke();
        }
    }

    public void SwapSides()
    {
        lock (_gate)
        {
            _swapped = !_swapped;
            AssignParts();
        }
        PlayingChanged?.Invoke();
    }

    public void Disconnect() => End(ByeReason.Disconnected);

    public void Forget(PairedPhone phone)
    {
        lock (_gate)
        {
            _phones.RemoveAll(p => p.PhoneId.AsSpan().SequenceEqual(phone.PhoneId));
            _pending.RemoveAll(s => s.Phone.PhoneId.AsSpan().SequenceEqual(phone.PhoneId));
            if (_playing.Find(s => s.Phone.PhoneId.AsSpan().SequenceEqual(phone.PhoneId)) is { } session) Remove(session, ByeReason.Removed);
        }
        PlayingChanged?.Invoke();
        PhonesChanged?.Invoke(Phones());
    }

    public IReadOnlyList<PairedPhone> Phones()
    {
        lock (_gate) return [.. _phones];
    }

    void End(ByeReason reason)
    {
        lock (_gate)
        {
            if (_playing.Count == 0) return;
            foreach (PhoneSession session in _playing.ToArray()) Remove(session, reason);
        }
        PlayingChanged?.Invoke();
    }

    /// <summary>Call with the lock held, and raise <see cref="PlayingChanged"/> after letting go of it.</summary>
    void Remove(PhoneSession session, ByeReason? reason)
    {
        if (reason is { } r) session.SendBye(r);
        session.Dispose();
        _playing.Remove(session);
        AssignParts();
    }

    /// <summary>Call with the lock held.</summary>
    void AssignParts()
    {
        for (int i = 0; i < _playing.Count; i++)
            _playing[i].Part = _playing.Count == 1 || _sharing != Sharing.Sides ? Part.Both : i == 0 == !_swapped ? Part.Left : Part.Right;
        // Others that keep playing must not jump because one phone came or went.
        if (_playing.Count < 2) _sharedDelayMs = 0;
        SendStatuses();
    }

    void SendStatuses()
    {
        long due = Due();
        foreach (PhoneSession session in _playing) session.SendStatus(_idle, due, Now());
    }

    // ---- Playing in step ----

    public const int BlockUs = 5000;

    /// <summary>The clock that all phones agree on, in microseconds.</summary>
    public static long Clock() => (long)(System.Diagnostics.Stopwatch.GetTimestamp() / (System.Diagnostics.Stopwatch.Frequency / 1e6));

    /// <summary>
    /// When block 0 is due to be heard, or 0 with fewer than two phones. All phones get the same
    /// answer, and each works out for itself when to play a block to be heard on time.
    /// </summary>
    long Due()
    {
        if (_playing.Count < 2) return 0;
        int needed = _playing.Max(s => s.NeededDelayMs ?? 0);
        // A change makes all phones jump, so leave some room, and shorten it only while nothing plays.
        if (needed > _sharedDelayMs) _sharedDelayMs = needed + 20;
        return (long)_start + _sharedDelayMs * 1000L;
    }

    /// <summary>Keeps <see cref="_start"/> in step with the sound card, whose clock differs from <see cref="Clock"/>.</summary>
    void FollowSoundCard(bool resumed)
    {
        double start = Clock() - _blocks * (double)BlockUs;
        if (!resumed && Math.Abs(start - _start) < 100_000)
        {
            _start += (start - _start) * 0.002; // slowly, because Windows hands over sound unevenly
            return;
        }
        _start = start;
        _sharedDelayMs = 0;
        SendStatuses(); // the phones need the new times before the sound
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
            SetIdle();
            return;
        }
        bool resumed = _idle;
        _idle = false;
        FollowSoundCard(resumed);
        foreach (PhoneSession session in _playing) session.SendAudio(silent ? [] : Side(session.Part));
        _blocks++;
        if (_playing.Count > 0) Level?.Invoke(silent ? 0 : Loudness(_block, 0), silent ? 0 : Loudness(_block, 1));
    }

    /// <summary>The block as it is, or one of its two sides on both channels.</summary>
    ReadOnlySpan<byte> Side(Part part)
    {
        if (part == Part.Both) return _block;
        ReadOnlySpan<short> from = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(_block);
        Span<short> to = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(_side.AsSpan());
        for (int i = 0; i < from.Length; i += 2) to[i] = to[i + 1] = from[part == Part.Left ? i : i + 1];
        return _side;
    }

    void SetIdle()
    {
        if (_idle) return;
        _idle = true;
        SendStatuses(); // at once, so the phone knows the sound ended and packets were not lost
        Level?.Invoke(0, 0);
    }

    static float Loudness(byte[] block, int side)
    {
        double sum = 0;
        ReadOnlySpan<short> samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(block);
        for (int i = side; i < samples.Length; i += 2) sum += (double)samples[i] * samples[i];
        return (float)(Math.Sqrt(sum / (samples.Length / 2)) / 32768);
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
                SetIdle();
            }
            foreach (PhoneSession session in _playing.Where(s => now - s.LastHeard > PhoneTimeoutMs).ToArray())
            {
                Remove(session, null);
                timedOut = true;
            }
            _pending.RemoveAll(s =>
            {
                if (now - s.LastHeard <= PhoneTimeoutMs) return false;
                s.Dispose();
                return true;
            });
        }
        if (timedOut) PlayingChanged?.Invoke();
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
            PhoneSession? session = _pending.Concat(_playing)
                .FirstOrDefault(s => s.PhoneNonce.AsSpan().SequenceEqual(hello.PhoneNonce));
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
        bool newPhone = false, changed = false;
        int? volume = null;
        MediaButton? button = null;
        uint? jump = null;

        lock (_gate)
        {
            if (_playing.Find(s => s.Id == id) is { } session)
            {
                int? before = session.Volume;
                byte type = session.Receive(packet, from);
                if (session.Volume != before) volume = session.Volume;
                button = session.TakePress();
                jump = session.TakeJump();
                if (jump is { } to)
                {
                    _clock.Jump(to, Environment.TickCount64);
                    SendStatuses();
                }
                if (type == Protocol.Ping) session.SendStatus(_idle, Due(), Now());
                if (type == Protocol.WantSong) session.SendWantedPieces(_songNumber, _songPieces);
                if (type == Protocol.PhoneBye)
                {
                    Remove(session, null);
                    changed = true;
                }
            }
            else if (_pending.Find(s => s.Id == id) is { } pending && pending.Receive(packet, from) == Protocol.Ping)
            {
                _pending.Remove(pending);
                newPhone = Remember(pending.Phone);
                Admit(pending);
                changed = true;
            }
        }

        if (button is { } pressed) ButtonPressed?.Invoke(pressed);
        if (jump is { } position) JumpAsked?.Invoke(position);
        if (volume is { } percent) VolumeChanged?.Invoke(percent);
        if (newPhone)
        {
            PhonesChanged?.Invoke(Phones());
            PairingCodeChanged?.Invoke();
        }
        if (changed) PlayingChanged?.Invoke();
    }

    /// <summary>Starts playing on a phone: again if it was cut off, next to another if allowed, or instead of it.</summary>
    void Admit(PhoneSession session)
    {
        int place = _playing.FindIndex(s => s.Phone.PhoneId.AsSpan().SequenceEqual(session.Phone.PhoneId));
        bool share = _playing.All(s => s.NeededDelayMs is not null) && session.NeededDelayMs is not null;
        if (place < 0 && !share && _playing.Count > 1)
        {
            // Its app is too old to play in step. One old phone must not silence the others.
            session.SendBye(ByeReason.AnotherPhone);
            session.Dispose();
            return;
        }
        if (place >= 0)
        {
            _playing[place].Dispose();
            _playing[place] = session;
        }
        else
        {
            while (_playing.Count > (share ? PlacesFor(_sharing) - 1 : 0)) Remove(_playing[0], ByeReason.AnotherPhone);
            _playing.Add(session);
        }
        session.FirstBlock = _blocks;
        AssignParts();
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
