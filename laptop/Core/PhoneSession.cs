using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace BlueSpeaker.Core;

public sealed record PairedPhone(byte[] PhoneId, string Name, byte[] Secret);

/// <summary>One connection to one phone: its keys, counters and recently sent audio.</summary>
sealed class PhoneSession : IDisposable
{
    /// <summary>About 2.5 s of audio kept for resending. Older than that is useless to the phone.</summary>
    const int KeptPackets = 512;
    const int MaxPiecesAtOnce = 8;

    readonly Socket _socket;
    readonly PacketCipher _toPhone, _fromPhone;
    readonly byte[]?[] _sentAudio = new byte[KeptPackets][];
    ulong _nextAudio, _nextStatus, _nextBye, _nextPiece;
    ulong? _lastPing, _lastResend, _lastWant;
    long _lastPhoneClock, _lastPingCame;
    /// <summary>Numbers each volume the laptop asks for. 0 means it has not asked yet.</summary>
    byte _volumeRequest, _wantedVolume;
    byte _lastPress, _lastJump;
    uint? _jumpTo;
    MediaButton? _pressed;
    /// <summary>A song number, then the pieces of it that the phone still needs.</summary>
    byte[] _wanted = [];

    public PairedPhone Phone { get; }
    public uint Id { get; }
    public byte[] PhoneNonce { get; }
    public byte[] WelcomePacket { get; }
    public EndPoint Address { get; private set; }
    public bool Active { get; private set; }
    public long LastHeard { get; private set; } = Environment.TickCount64;
    public long Resent { get; private set; }
    /// <summary>The phone's volume in percent, up to <see cref="SpeakerServer.MaxVolume"/>, or null if its app is too old to say.</summary>
    public int? Volume { get; private set; }
    /// <summary>How long this phone needs between capture and hearing it, or null if its app is too old to play together with another.</summary>
    public int? NeededDelayMs { get; private set; }
    /// <summary>The number of the block that this session sent as its packet 0.</summary>
    public long FirstBlock { get; set; }
    /// <summary>Which side this phone plays.</summary>
    public Part Part { get; set; }

    public PhoneSession(Socket socket, PairedPhone phone, byte[] phoneNonce, EndPoint address, string laptopName)
    {
        _socket = socket;
        Phone = phone;
        PhoneNonce = phoneNonce;
        Address = address;
        Id = BinaryPrimitives.ReadUInt32BigEndian(RandomNumberGenerator.GetBytes(4));

        byte[] laptopNonce = RandomNumberGenerator.GetBytes(16);
        byte[] salt = [.. phoneNonce, .. laptopNonce];
        _toPhone = new PacketCipher(Id, Protocol.Derive(phone.Secret, salt, "laptop to phone"));
        _fromPhone = new PacketCipher(Id, Protocol.Derive(phone.Secret, salt, "phone to laptop"));
        WelcomePacket = Protocol.SealSetup(Protocol.Welcome, Protocol.KeyId(phone.Secret),
            Protocol.Derive(phone.Secret, [], "welcome"), RandomNumberGenerator.GetBytes(Protocol.NonceSize),
            Protocol.WelcomeBody(phoneNonce, laptopNonce, Id, laptopName));
    }

    /// <summary>Handles a packet that carries this session's id. Returns its type, or 0 if it was rejected.</summary>
    public byte Receive(ReadOnlySpan<byte> packet, EndPoint from)
    {
        byte[]? body = _fromPhone.Open(packet, out byte type, out ulong counter);
        if (body is null) return 0;

        switch (type)
        {
            case Protocol.Ping when body.Length >= 8 && IsNew(ref _lastPing, counter):
                _lastPhoneClock = BinaryPrimitives.ReadInt64BigEndian(body);
                _lastPingCame = SpeakerServer.Clock();
                Active = true;
                // Until the phone has followed the latest request, what it reports is out of date.
                if (body.Length >= 12 && body[11] == _volumeRequest) Volume = Math.Min(body[10], SpeakerServer.MaxVolume);
                if (body.Length >= 14 && body[12] != 0 && body[12] != _lastPress)
                {
                    // Repeated until the phone hears it was done, so do each number once.
                    _lastPress = body[12];
                    if (Enum.IsDefined((MediaButton)body[13])) _pressed = (MediaButton)body[13];
                }
                if (body.Length >= 16) NeededDelayMs = BinaryPrimitives.ReadUInt16BigEndian(body.AsSpan(14));
                if (body.Length >= 21 && body[16] != 0 && body[16] != _lastJump)
                {
                    _lastJump = body[16];
                    _jumpTo = BinaryPrimitives.ReadUInt32BigEndian(body.AsSpan(17));
                }
                break;
            case Protocol.Resend when Active && IsNew(ref _lastResend, counter):
                ResendAudio(body);
                break;
            case Protocol.WantSong when Active && body.Length >= 1 && IsNew(ref _lastWant, counter):
                _wanted = body;
                break;
            case Protocol.PhoneBye:
                return type;
            default:
                return 0;
        }

        // The phone may have moved to another address, for example from Wi-Fi to USB.
        Address = from;
        LastHeard = Environment.TickCount64;
        return type;
    }

    /// <summary>The button pressed on the phone since the last call, if any.</summary>
    public MediaButton? TakePress()
    {
        MediaButton? pressed = _pressed;
        _pressed = null;
        return pressed;
    }

    /// <summary>The position in the song, in ms, that the phone asked for since the last call, if any.</summary>
    public uint? TakeJump()
    {
        uint? to = _jumpTo;
        _jumpTo = null;
        return to;
    }

    static bool IsNew(ref ulong? last, ulong counter)
    {
        if (counter <= last) return false;
        last = counter;
        return true;
    }

    void ResendAudio(ReadOnlySpan<byte> body)
    {
        for (int entry = 0; entry < 32 && body.Length >= 9; entry++, body = body[9..])
        {
            ulong first = BinaryPrimitives.ReadUInt64BigEndian(body);
            for (ulong i = first; i < first + body[8]; i++)
            {
                if (i >= _nextAudio || _nextAudio - i > KeptPackets) continue;
                Send(_sentAudio[i % KeptPackets]!);
                Resent++;
            }
        }
    }

    /// <param name="block">240 frames of audio, or empty for silence.</param>
    public void SendAudio(ReadOnlySpan<byte> block)
    {
        byte[] packet = _toPhone.Seal(Protocol.Audio, _nextAudio, block);
        _sentAudio[_nextAudio % KeptPackets] = packet;
        _nextAudio++;
        Send(packet);
    }

    /// <summary>Goes out with the next STATUS, and with every one after it, so a lost packet does not matter.</summary>
    public void AskForVolume(int percent)
    {
        _wantedVolume = (byte)Math.Clamp(percent, 0, SpeakerServer.MaxVolume);
        _volumeRequest = _volumeRequest == 255 ? (byte)1 : (byte)(_volumeRequest + 1);
        Volume = _wantedVolume;
    }

    double _share = 1;
    int _sharedVolume = -1;

    /// <summary>
    /// Follows the loudest phone, which goes from one volume to another. The share is worked out
    /// anew only when something else set this volume, so that turning down to 0 and up again
    /// brings back the same balance.
    /// </summary>
    public void TurnWith(int before, int now)
    {
        if (Volume is not { } volume) return;
        if (volume != _sharedVolume && before > 0) _share = (double)volume / before;
        AskForVolume((int)Math.Round(_share * now));
        _sharedVolume = _wantedVolume;
    }

    /// <param name="due">When block 0 is due to be heard, by <see cref="SpeakerServer.Clock"/>. 0 while one phone plays alone.</param>
    public void SendStatus(bool idle, long due, NowPlaying playing)
    {
        Span<byte> body = stackalloc byte[54];
        BinaryPrimitives.WriteUInt64BigEndian(body, _nextAudio);
        body[8] = idle ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt64BigEndian(body[9..], _lastPhoneClock);
        body[17] = _volumeRequest;
        body[18] = _wantedVolume;
        body[19] = _lastPress;
        body[20] = (byte)Part;
        long now = SpeakerServer.Clock();
        BinaryPrimitives.WriteUInt32BigEndian(body[21..], (uint)Math.Min(now - _lastPingCame, uint.MaxValue));
        BinaryPrimitives.WriteInt64BigEndian(body[25..], now);
        BinaryPrimitives.WriteInt64BigEndian(body[33..], due == 0 ? 0 : due + FirstBlock * SpeakerServer.BlockUs);
        body[41] = playing.Player is not { } p ? (byte)0 : (byte)(1 | (p.Playing ? 2 : 0) | (p.HasNext ? 4 : 0) | (p.HasPrevious ? 8 : 0) | (p.CanSeek ? 16 : 0));
        body[42] = playing.Song;
        body[43] = _lastJump;
        BinaryPrimitives.WriteUInt32BigEndian(body[44..], playing.Timeline.PositionMs);
        BinaryPrimitives.WriteUInt32BigEndian(body[48..], playing.Timeline.DurationMs);
        BinaryPrimitives.WriteUInt16BigEndian(body[52..], playing.Timeline.SpeedPercent);
        Send(_toPhone.Seal(Protocol.Status, _nextStatus++, body));
    }

    /// <summary>Answers the phone's last WANT SONG. It asks for a few pieces at a time, so the sound never waits behind a cover.</summary>
    public void SendWantedPieces(byte song, byte[][] pieces)
    {
        byte[] wanted = _wanted;
        _wanted = [];
        if (wanted.Length == 0 || wanted[0] != song) return; // it will hear the new number
        foreach (byte index in wanted.Skip(1).Take(MaxPiecesAtOnce))
            if (index < pieces.Length)
                Send(_toPhone.Seal(Protocol.SongPiece, _nextPiece++, [song, index, (byte)pieces.Length, .. pieces[index]]));
    }

    public void SendBye(ByeReason reason)
    {
        // Nothing confirms a goodbye, so send a few in case one is lost.
        for (int i = 0; i < 3; i++) Send(_toPhone.Seal(Protocol.Bye, _nextBye++, [(byte)reason]));
    }

    void Send(byte[] packet)
    {
        try
        {
            _socket.SendTo(packet, Address);
        }
        catch (SocketException)
        {
            // The network dropped for a moment. The phone will ask again, or time out.
        }
    }

    public void Dispose()
    {
        _toPhone.Dispose();
        _fromPhone.Dispose();
    }
}

/// <summary>What a phone plays: everything, or one side of two.</summary>
public enum Part : byte { Both, Left, Right }

/// <summary>What the laptop's player is doing, and which buttons it follows right now.</summary>
public readonly record struct PlayerState(bool Playing, bool HasNext, bool HasPrevious, bool CanSeek = false);

/// <param name="Song">The current song's number, or 0 for none. The phone asks for what it has not got.</param>
readonly record struct NowPlaying(PlayerState? Player, byte Song, Timeline Timeline);

/// <summary>Buttons on the phone that control what the laptop plays.</summary>
public enum MediaButton : byte { PlayPause = 1, Next = 2, Previous = 3 }

public enum ByeReason : byte { Quit = 1, AnotherPhone = 2, Removed = 3, Disconnected = 4 }
