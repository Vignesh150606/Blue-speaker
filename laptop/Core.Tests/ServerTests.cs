using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace BlueSpeaker.Core.Tests;

public sealed class ServerTests : IDisposable
{
    sealed class FakeSource : IAudioSource
    {
        public event Action<ReadOnlyMemory<byte>>? Data;
#pragma warning disable CS0067
        public event Action<string?>? ProblemChanged;
#pragma warning restore CS0067
        public void Start() { }
        public void Dispose() { }
        public void Play(byte[] data) => Data?.Invoke(data);
        public void Play(byte fill, int packets) => Data?.Invoke(Enumerable.Repeat(fill, packets * Protocol.AudioBytes).ToArray());
    }

    /// <summary>A minimal phone that speaks the protocol by hand.</summary>
    sealed class FakePhone : IDisposable
    {
        readonly Socket _socket = new(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveTimeout = 1500 };
        readonly EndPoint _laptop;
        readonly byte[] _secret, _id;
        ulong _pings, _resends, _wants;
        PacketCipher? _in, _out;
        public byte[] HelloPacket { get; }

        public FakePhone(int port, byte[] secret, byte idByte = 1, string name = "Pixel")
        {
            _laptop = new IPEndPoint(IPAddress.Loopback, port);
            _socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            _secret = secret;
            _id = [.. Enumerable.Repeat(idByte, 16)];
            byte[] text = Encoding.UTF8.GetBytes(name);
            HelloPacket = Protocol.SealSetup(Protocol.Hello, Protocol.KeyId(secret), Protocol.Derive(secret, [], "hello"),
                RandomNumberGenerator.GetBytes(12), [.. RandomNumberGenerator.GetBytes(16), .. _id, (byte)text.Length, .. text]);
        }

        public void Send(byte[] packet) => _socket.SendTo(packet, _laptop);

        public byte[]? Next(int timeoutMs = 1500)
        {
            _socket.ReceiveTimeout = timeoutMs;
            byte[] buffer = new byte[2048];
            try { return buffer[.._socket.Receive(buffer)]; }
            catch (SocketException) { return null; }
        }

        public void Hello()
        {
            Send(HelloPacket);
            byte[] welcome = Next()!;
            Assert.Equal(Protocol.Welcome, Protocol.SetupType(welcome, out _));
            byte[] body = Protocol.OpenSetup(welcome, Protocol.Derive(_secret, [], "welcome"))!;
            byte[] salt = body[..32];
            uint session = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(32));
            _in = new(session, Protocol.Derive(_secret, salt, "laptop to phone"));
            _out = new(session, Protocol.Derive(_secret, salt, "phone to laptop"));
        }

        /// <param name="volume">Percent, and the last request followed. Older phone apps send neither.</param>
        public byte[] Ping(bool send = true, byte[]? volume = null)
        {
            byte[] packet = _out!.Seal(Protocol.Ping, _pings++, [.. new byte[10], .. volume ?? []]);
            if (send) Send(packet);
            return packet;
        }

        public void Resend(ulong first, byte count)
        {
            byte[] body = new byte[9];
            BinaryPrimitives.WriteUInt64BigEndian(body, first);
            body[8] = count;
            Send(_out!.Seal(Protocol.Resend, _resends++, body));
        }

        public void WantSong(params byte[] songAndPieces) => Send(_out!.Seal(Protocol.WantSong, _wants++, songAndPieces));

        /// <summary>Collects one kind of packet until it is quiet.</summary>
        public List<byte[]> All(byte wanted)
        {
            var bodies = new List<byte[]>();
            while (Next(150) is { } packet)
                if (_in!.Open(packet, out byte type, out _) is { } body && type == wanted) bodies.Add(body);
            return bodies;
        }

        public void Bye() => Send(_out!.Seal(Protocol.PhoneBye, 0, []));

        /// <summary>Waits for the next packet of one type, skipping others. Or for the <paramref name="last"/> one, until it is quiet.</summary>
        public (ulong Counter, byte[] Body)? Wait(byte wanted, int timeoutMs = 1500, bool last = false)
        {
            if (last)
            {
                (ulong, byte[])? latest = null;
                while (Next(150) is { } packet)
                    if (_in!.Open(packet, out byte type, out ulong counter) is { } body && type == wanted) latest = (counter, body);
                return latest;
            }
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < timeoutMs && Next(timeoutMs) is { } packet)
                if (_in!.Open(packet, out byte type, out ulong counter) is { } body && type == wanted) return (counter, body);
            return null;
        }

        public void Dispose() => _socket.Dispose();
    }

    readonly FakeSource _source = new();
    readonly SpeakerServer _server;

    public ServerTests()
    {
        _server = new SpeakerServer(new(new byte[16], "LAPTOP", Port: 0), _source, []);
        _server.Start();
    }

    public void Dispose() => _server.Dispose();

    FakePhone Connected(byte id = 1)
    {
        var phone = new FakePhone(_server.Port, _server.PairingSecret, id);
        phone.Hello();
        phone.Ping();
        Assert.NotNull(phone.Wait(Protocol.Status));
        return phone;
    }

    [Fact]
    public void PairingSendsAudioInOrderAndSavesThePhone()
    {
        byte[] code = _server.PairingSecret;
        using FakePhone phone = Connected();
        _source.Play(7, 3);
        for (ulong i = 0; i < 3; i++)
        {
            var packet = phone.Wait(Protocol.Audio)!.Value;
            Assert.Equal(i, packet.Counter);
            Assert.Equal(Protocol.AudioBytes, packet.Body.Length);
            Assert.All(packet.Body, b => Assert.Equal(7, b));
        }
        PairedPhone saved = Assert.Single(_server.Phones());
        Assert.Equal("Pixel", saved.Name);
        Assert.Equal(code, saved.Secret);
        Assert.NotEqual(code, _server.PairingSecret);
    }

    [Fact]
    public void NoAudioBeforeThePhoneProvesItself()
    {
        // Someone who recorded a real HELLO and replays it gets WELCOME, but nothing more.
        using var phone = new FakePhone(_server.Port, _server.PairingSecret);
        phone.Hello();
        _source.Play(7, 3);
        Assert.Null(phone.Next(400));
        Assert.Empty(_server.Phones());
    }

    [Fact]
    public void ReplayedPingDoesNotKeepOrMoveTheSession()
    {
        using FakePhone phone = Connected();
        byte[] old = phone.Ping();
        phone.Ping();
        using var attacker = new FakePhone(_server.Port, new byte[32], 9);
        attacker.Send(old);
        Thread.Sleep(100);
        _source.Play(7, 1);
        Assert.NotNull(phone.Wait(Protocol.Audio));
        Assert.Null(attacker.Next(200));
    }

    [Fact]
    public void UnknownKeyIsReported()
    {
        using var phone = new FakePhone(_server.Port, new byte[32]);
        phone.Send(phone.HelloPacket);
        Assert.Equal(Protocol.UnknownKey, Protocol.SetupType(phone.Next()!, out _));
    }

    [Fact]
    public void NewerPhoneVersionIsToldTheLaptopVersion()
    {
        using var phone = new FakePhone(_server.Port, _server.PairingSecret);
        byte[] packet = phone.HelloPacket;
        packet[4] = 2;
        phone.Send(packet);
        Assert.Equal(Protocol.WrongVersion, Protocol.SetupType(phone.Next()!, out byte version));
        Assert.Equal(Protocol.Version, version);
    }

    [Fact]
    public void LostAudioCanBeResent()
    {
        using FakePhone phone = Connected();
        _source.Play(9, 6);
        for (int i = 0; i < 6; i++) phone.Wait(Protocol.Audio);
        phone.Resend(2, 2);
        Assert.Equal(2ul, phone.Wait(Protocol.Audio)!.Value.Counter);
        var again = phone.Wait(Protocol.Audio)!.Value;
        Assert.Equal(3ul, again.Counter);
        Assert.All(again.Body, b => Assert.Equal(9, b));
        phone.Resend(100, 5); // never sent: ignored
        Assert.Null(phone.Wait(Protocol.Audio, 300));
    }

    [Fact]
    public void StoppingSoundIsAnnouncedQuickly()
    {
        using FakePhone phone = Connected();
        _source.Play(9, 2);
        phone.Wait(Protocol.Audio);
        phone.Wait(Protocol.Audio);
        var clock = Stopwatch.StartNew();
        byte[] status;
        do status = phone.Wait(Protocol.Status)!.Value.Body; while (status[8] == 0);
        Assert.InRange(clock.ElapsedMilliseconds, 0, 200);
        Assert.Equal(2ul, BinaryPrimitives.ReadUInt64BigEndian(status));
    }

    [Fact]
    public void LongSilenceStopsBeingSent()
    {
        using FakePhone phone = Connected();
        _source.Play(0, 500);
        int received = 0;
        while (phone.Wait(Protocol.Audio, 300) is { } packet)
        {
            Assert.Empty(packet.Body);
            received++;
        }
        Assert.Equal(400, received);
    }

    [Fact]
    public void SecondPhoneTakesOver()
    {
        using FakePhone first = Connected(1);
        using FakePhone second = Connected(2);
        Assert.Equal((byte)ByeReason.AnotherPhone, first.Wait(Protocol.Bye)!.Value.Body[0]);
        _source.Play(5, 1);
        Assert.NotNull(second.Wait(Protocol.Audio));
        Assert.Equal(2, _server.Phones().Count);
    }

    [Fact]
    public void ForgottenPhoneIsCutOffAndCannotReturn()
    {
        using FakePhone phone = Connected();
        _server.Forget(_server.Phones()[0]);
        Assert.Equal((byte)ByeReason.Removed, phone.Wait(Protocol.Bye)!.Value.Body[0]);
        phone.Send(phone.HelloPacket);
        byte[]? answer;
        do answer = phone.Next(); while (answer is not null && Protocol.SetupType(answer, out _) == 0);
        Assert.Equal(Protocol.UnknownKey, Protocol.SetupType(answer, out _));
    }

    [Fact]
    public void SilentPhoneTimesOut()
    {
        using FakePhone phone = Connected();
        using var gone = new ManualResetEventSlim();
        _server.PlayingChanged += () => { if (_server.Playing.Count == 0) gone.Set(); };
        Assert.True(gone.Wait(7000));
    }

    [Fact]
    public void PairingCodeStaysCompact()
    {
        // 122 characters is the most that fits in a 37 by 37 code.
        Assert.Matches("^BSPK1:[0-9A-Z $%*+./:-]+$", _server.PairingCode());
        Assert.InRange(_server.PairingCode().Length, 80, 122);
    }

    [Fact]
    public void LaptopAndPhoneButtonsBothSetTheVolume()
    {
        using FakePhone phone = Connected();
        var heard = new System.Collections.Concurrent.BlockingCollection<int>();
        _server.VolumeChanged += heard.Add;

        phone.Ping(volume: [47, 0]);
        Assert.True(heard.TryTake(out int volume, 1500));
        Assert.Equal(47, volume);
        phone.Wait(Protocol.Status);

        _server.SetVolume(80);
        Assert.Equal([1, 80], phone.Wait(Protocol.Status)!.Value.Body[17..19]);

        phone.Ping(volume: [47, 0]); // sent before the request arrived
        Assert.Equal([1, 80], phone.Wait(Protocol.Status)!.Value.Body[17..19]);
        Assert.Equal(80, _server.Volume);

        phone.Ping(volume: [27, 1]); // followed it, then someone pressed the phone's buttons
        Assert.True(heard.TryTake(out volume, 1500));
        Assert.Equal(27, volume);
    }

    [Fact]
    public void OlderPhoneAppHasNoVolume()
    {
        using FakePhone phone = Connected();
        Assert.Null(_server.Volume);
        _server.SetVolume(50);
        phone.Ping();
        Assert.Equal([0, 0], phone.Wait(Protocol.Status)!.Value.Body[17..19]);
    }

    [Fact]
    public void VolumeGoesUpToTwoHundred()
    {
        using FakePhone phone = Connected();
        phone.Ping(volume: [100, 0, 0, 0]);
        phone.Wait(Protocol.Status);
        Assert.Equal(100, _server.Volume);

        _server.SetVolume(170);
        phone.Ping(volume: [100, 0, 0, 0]);
        Assert.Equal([1, 170], phone.Wait(Protocol.Status)!.Value.Body[17..19]);
        phone.Ping(volume: [170, 1, 0, 0]);
        phone.Wait(Protocol.Status);
        Assert.Equal(170, _server.Volume);

        _server.SetVolume(999);
        Assert.Equal(200, _server.Volume);
    }

    [Fact]
    public void EveryButtonPressCountsOnce()
    {
        using FakePhone phone = Connected();
        var pressed = new System.Collections.Concurrent.ConcurrentQueue<MediaButton>();
        _server.ButtonPressed += pressed.Enqueue;

        foreach (byte[] press in new byte[][] { [0, 0], [1, 2], [1, 2], [1, 2], [2, 2], [3, 1], [4, 99] })
        {
            phone.Ping(volume: [50, 0, .. press]);
            Assert.Equal(press[0], phone.Wait(Protocol.Status)!.Value.Body[19]);
        }
        Assert.Equal([MediaButton.Next, MediaButton.Next, MediaButton.PlayPause], pressed);
    }

    [Fact]
    public void ThePhoneLearnsWhatThePlayerDoes()
    {
        using FakePhone phone = Connected();
        byte Player() { phone.Ping(); return phone.Wait(Protocol.Status, last: true)!.Value.Body[41]; }
        Assert.Equal(0, Player());
        _server.Player = new PlayerState(Playing: true, HasNext: false, HasPrevious: false);
        Assert.Equal(1 | 2, Player());
        _server.Player = new PlayerState(Playing: false, HasNext: true, HasPrevious: true);
        Assert.Equal(1 | 4 | 8, Player());
        _server.Player = null;
        Assert.Equal(0, Player());
    }

    [Fact]
    public void ThePhoneFetchesTheSongInPieces()
    {
        using FakePhone phone = Connected();
        byte Number() { phone.Ping(); return phone.Wait(Protocol.Status, last: true)!.Value.Body[42]; }
        Assert.Equal(0, Number());

        byte[] cover = RandomNumberGenerator.GetBytes(9500);
        _server.Song = new Song("Über den Wolken", "Reinhard", cover);
        // Nothing goes out unasked: an older phone app would not know what it is.
        Assert.Empty(phone.All(Protocol.SongPiece));
        byte song = Number();
        Assert.NotEqual(0, song);

        phone.WantSong(song, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
        List<byte[]> pieces = phone.All(Protocol.SongPiece);
        Assert.Equal(8, pieces.Count); // no more at a time, so the sound does not wait
        phone.WantSong(song, 8, 9, 200);
        pieces.AddRange(phone.All(Protocol.SongPiece));
        Assert.All(pieces, p => Assert.Equal((song, (byte)10), (p[0], p[2])));
        Assert.Equal(Enumerable.Range(0, 10), pieces.Select(p => (int)p[1]));
        byte[] whole = [.. pieces.SelectMany(p => p[3..])];
        Assert.Equal([0, 16, .. "Über den Wolken"u8, 0, 8, .. "Reinhard"u8, .. cover], whole);

        _server.Song = new Song("Next", "", null);
        phone.WantSong(song, 0); // the song that just ended
        Assert.Empty(phone.All(Protocol.SongPiece));
        Assert.NotEqual(song, Number());
        _server.Song = null;
        Assert.Equal(0, Number());
    }

    [Fact]
    public void ThePhoneSeesThePositionAndJumps()
    {
        using FakePhone phone = Connected();
        var jumps = new List<long>();
        _server.JumpAsked += jumps.Add;
        (byte Done, uint Position, uint Duration, ushort Speed) Ping(params byte[] jump)
        {
            phone.Ping(volume: [50, 0, 0, 0, 0, 90, .. jump]);
            byte[] body = phone.Wait(Protocol.Status, last: true)!.Value.Body;
            return (body[43], BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(44)), BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(48)), BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(52)));
        }
        Assert.Equal((0, 0u, 0u, (ushort)0), Ping());
        _server.Follow(new PlayerReading(false, 1, 7000, 200_000, 1, 0));
        _server.Player = new PlayerState(Playing: false, HasNext: false, HasPrevious: false, CanSeek: true);
        Assert.Equal((0, 7000u, 200_000u, (ushort)0), Ping());
        Assert.Equal((1, 0x0001_0000u, 200_000u, (ushort)0), Ping(1, 0, 1, 0, 0));
        Ping(1, 0, 1, 0, 0); // repeated, because the answer may have been lost
        Assert.Equal((2, 200_000u), (Ping(2, 255, 0, 0, 0).Done, Ping().Position));
        Assert.Equal([0x10000, 0xFF000000], jumps);
    }

    [Fact]
    public void LongSongTextIsCutBetweenCharacters()
    {
        byte[] piece = new Song(new string('அ', 200), "x", new byte[300_000]).ToPieces().Single(); // the cover is too big to send
        Assert.Equal(new string('அ', 100), Encoding.UTF8.GetString(piece, 2, BinaryPrimitives.ReadUInt16BigEndian(piece)));
    }

    /// <summary>What a current phone app adds to PING: volume, last request, press number, button, needed delay.</summary>
    static byte[] Current(byte needed) => [50, 0, 0, 0, 0, needed];

    static (byte Part, long Due) Timing(byte[] status) => (status[20], BinaryPrimitives.ReadInt64BigEndian(status.AsSpan(33)));

    [Fact]
    public void TwoPhonesPlayOneSideEachInStep()
    {
        _server.Sharing = Sharing.Sides;
        using FakePhone first = Connected();
        first.Ping(volume: Current(90));
        first.Wait(Protocol.Status);
        _source.Play(1, 3); // the first phone is three packets ahead when the second one joins

        using var second = new FakePhone(_server.Port, _server.PairingSecret, idByte: 2, name: "Galaxy");
        second.Hello();
        second.Ping(volume: Current(130));
        second.Wait(Protocol.Status);
        Assert.Equal([("Pixel", Part.Left, true), ("Galaxy", Part.Right, true)], _server.Playing.Select(p => (p.Name, p.Part, p.CanShare)));

        Thread.Sleep(100); // until the first sound has ended, so that the next one starts a new schedule
        // Left samples are 0x0101, right ones 0x0202.
        _source.Play([.. Enumerable.Range(0, Protocol.AudioBytes).Select(i => (byte)(i % 4 < 2 ? 1 : 2))]);
        long played = SpeakerServer.Clock();
        (ulong Counter, byte[] Body) a = first.Wait(Protocol.Audio, last: true)!.Value, b = second.Wait(Protocol.Audio, last: true)!.Value;
        Assert.All(a.Body, x => Assert.Equal(1, x));
        Assert.All(b.Body, x => Assert.Equal(2, x));

        first.Ping(volume: Current(90));
        second.Ping(volume: Current(130));
        (byte partA, long dueA) = Timing(first.Wait(Protocol.Status, last: true)!.Value.Body);
        (byte partB, long dueB) = Timing(second.Wait(Protocol.Status, last: true)!.Value.Body);
        Assert.Equal((1, 2), (partA, partB));
        // Counted from its own packet 0, each is told the same moment for the same sound.
        Assert.Equal(dueA + (long)a.Counter * 5000, dueB + (long)b.Counter * 5000, 100.0);
        // Late enough for the slower phone.
        Assert.InRange(dueB + (long)b.Counter * 5000 - played, 140_000, 151_000);

        second.Bye();
        SpinWait.SpinUntil(() => _server.Playing.Count == 1, 1000);
        Assert.Equal(Part.Both, _server.Playing.Single().Part);
        first.Ping(volume: Current(90));
        Assert.Equal(((byte)0, 0L), Timing(first.Wait(Protocol.Status, last: true)!.Value.Body));
    }

    [Fact]
    public void PhoneWithAnOlderAppTakesOverInstead()
    {
        _server.Sharing = Sharing.Sides;
        using FakePhone first = Connected();
        using var second = new FakePhone(_server.Port, _server.PairingSecret, idByte: 2, name: "Galaxy");
        second.Hello();
        second.Ping(volume: Current(90));
        Assert.Equal((byte)ByeReason.AnotherPhone, first.Wait(Protocol.Bye)!.Value.Body[0]);
        Assert.Equal("Galaxy", _server.Playing.Single().Name);
    }

    [Fact]
    public void ThirdPhoneReplacesTheFirst()
    {
        _server.Sharing = Sharing.Sides;
        var phones = new List<FakePhone>();
        for (byte i = 1; i <= 3; i++)
        {
            var phone = new FakePhone(_server.Port, _server.PairingSecret, idByte: i, name: $"Phone {i}");
            phones.Add(phone);
            phone.Hello();
            phone.Ping(volume: Current(90));
            phone.Wait(Protocol.Status);
        }
        Assert.Equal(["Phone 2", "Phone 3"], _server.Playing.Select(p => p.Name));
        Assert.Equal((byte)ByeReason.AnotherPhone, phones[0].Wait(Protocol.Bye)!.Value.Body[0]);
        phones.ForEach(p => p.Dispose());
    }

    FakePhone Join(byte id, byte needed = 90)
    {
        var phone = new FakePhone(_server.Port, _server.PairingSecret, idByte: id, name: $"Phone {id}");
        phone.Hello();
        phone.Ping(volume: Current(needed));
        phone.Wait(Protocol.Status);
        return phone;
    }

    [Fact]
    public void ARoomOfPhonesPlaysEverythingInStep()
    {
        _server.Sharing = Sharing.Room;
        var phones = new List<FakePhone>();
        for (byte i = 1; i <= 4; i++)
        {
            phones.Add(Join(i, (byte)(80 + i * 10)));
            _source.Play(1, 3); // so each has heard a different number of packets
        }
        Assert.Equal(4, _server.Playing.Count);
        Assert.All(_server.Playing, p => Assert.Equal(Part.Both, p.Part));

        Thread.Sleep(100);
        byte[] sound = [.. Enumerable.Range(0, Protocol.AudioBytes).Select(i => (byte)(i % 4 < 2 ? 1 : 2))];
        _source.Play(sound);
        var heard = phones.Select(p => p.Wait(Protocol.Audio, last: true)!.Value).ToList();
        Assert.All(heard, h => Assert.Equal(sound, h.Body));
        var times = phones.Select((p, i) =>
        {
            p.Ping(volume: Current((byte)(90 + i * 10)));
            (byte part, long due) = Timing(p.Wait(Protocol.Status, last: true)!.Value.Body);
            Assert.Equal(0, part);
            Assert.NotEqual(0, due);
            return due + (long)heard[i].Counter * 5000;
        }).ToList();
        Assert.All(times, t => Assert.Equal(times[0], t, 100.0));

        // One leaves. The others keep playing, so they must not be told another time.
        phones[3].Bye();
        SpinWait.SpinUntil(() => _server.Playing.Count == 3, 1000);
        phones[0].Ping(volume: Current(90));
        (byte _, long after) = Timing(phones[0].Wait(Protocol.Status, last: true)!.Value.Body);
        Assert.Equal(times[0], after + (long)heard[0].Counter * 5000, 100.0);
        phones.ForEach(p => p.Dispose());
    }

    [Fact]
    public void AnOldPhoneCannotSilenceARoom()
    {
        _server.Sharing = Sharing.Room;
        using FakePhone a = Join(1), b = Join(2);
        using var old = new FakePhone(_server.Port, _server.PairingSecret, idByte: 3, name: "Old");
        old.Hello();
        old.Ping();
        Assert.Equal((byte)ByeReason.AnotherPhone, old.Wait(Protocol.Bye)!.Value.Body[0]);
        Assert.Equal(["Phone 1", "Phone 2"], _server.Playing.Select(p => p.Name));
    }

    [Fact]
    public void LeavingRoomModeKeepsTheFirstPhones()
    {
        _server.Sharing = Sharing.Room;
        using FakePhone a = Join(1), b = Join(2), c = Join(3);
        _server.Sharing = Sharing.Sides;
        Assert.Equal([("Phone 1", Part.Left), ("Phone 2", Part.Right)], _server.Playing.Select(p => (p.Name, p.Part)));
        Assert.Equal((byte)ByeReason.AnotherPhone, c.Wait(Protocol.Bye)!.Value.Body[0]);
        _server.Sharing = Sharing.One;
        Assert.Equal([("Phone 1", Part.Both)], _server.Playing.Select(p => (p.Name, p.Part)));
    }

    [Fact]
    public void TurningTheVolumeKeepsTheBalanceBetweenPhones()
    {
        _server.Sharing = Sharing.Room;
        using FakePhone a = Join(1), b = Join(2);
        _server.SetVolume(_server.Playing[0].Id, 80);
        _server.SetVolume(_server.Playing[1].Id, 40);
        Assert.Equal(80, _server.Volume);
        foreach (int percent in (int[])[100, 7, 0, 3, 60]) _server.SetVolume(percent);
        Assert.Equal([60, 30], _server.Playing.Select(p => p.Volume));
    }
}
