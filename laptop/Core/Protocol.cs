using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace BlueSpeaker.Core;

/// <summary>The packet formats and keys from docs/protocol.md.</summary>
public static class Protocol
{
    public const byte Version = 1;
    public const int BeaconPort = 47800;
    public const int DefaultLaptopPort = 47801;

    public const int SampleRate = 48000;
    public const int Channels = 2;
    /// <summary>5 ms. A 10 ms packet would not fit in one network packet and would be split in two.</summary>
    public const int FramesPerPacket = 240;
    public const int AudioBytes = FramesPerPacket * Channels * 2;

    public const int SecretSize = 32, KeyIdSize = 8, IdSize = 16, NonceSize = 12, TagSize = 16;
    public const int SetupHeaderSize = 6, SessionHeaderSize = 13;
    const int MaxNameBytes = 64;

    public const byte Beacon = 1, Hello = 2, Welcome = 3, UnknownKey = 4, WrongVersion = 5;
    public const byte Audio = 0x10, Status = 0x11, Bye = 0x12, SongPiece = 0x13, Ping = 0x20, Resend = 0x21, PhoneBye = 0x22, WantSong = 0x23;

    static ReadOnlySpan<byte> Magic => "BSPK"u8;

    public static byte[] Derive(byte[] secret, byte[] salt, string info, int length = 32) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, length, salt, Encoding.UTF8.GetBytes("blue-speaker v1 " + info));

    public static byte[] KeyId(byte[] secret) => Derive(secret, [], "key id", KeyIdSize);

    public static byte[] SetupPacket(byte type, ReadOnlySpan<byte> rest = default) =>
        [.. Magic, Version, type, .. rest];

    /// <summary>
    /// The text for the QR code. Base45 uses only characters that QR codes store compactly,
    /// which keeps the code coarse enough to scan from a distance.
    /// </summary>
    public static string PairingCode(byte[] laptopId, byte[] secret, int port, IEnumerable<byte[]> addresses) =>
        $"BSPK{Version}:" + Base45([.. laptopId, .. secret, (byte)(port >> 8), (byte)port, .. addresses.SelectMany(a => a)]);

    /// <summary>RFC 9285: every two bytes become three characters.</summary>
    static string Base45(byte[] data)
    {
        const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        var text = new StringBuilder();
        for (int i = 0; i < data.Length; i += 2)
        {
            bool pair = i + 1 < data.Length;
            int value = pair ? data[i] * 256 + data[i + 1] : data[i];
            text.Append(alphabet[value % 45]).Append(alphabet[value / 45 % 45]);
            if (pair) text.Append(alphabet[value / 2025]);
        }
        return text.ToString();
    }

    /// <summary>Returns the packet type, or 0 if this is not a setup packet.</summary>
    public static byte SetupType(ReadOnlySpan<byte> packet, out byte version)
    {
        version = 0;
        if (packet.Length < SetupHeaderSize || !packet[..4].SequenceEqual(Magic)) return 0;
        version = packet[4];
        return packet[5];
    }

    /// <summary>Encrypts a HELLO or WELCOME.</summary>
    public static byte[] SealSetup(byte type, byte[] keyId, byte[] key, byte[] nonce, byte[] body)
    {
        byte[] head = SetupPacket(type, keyId);
        byte[] packet = new byte[head.Length + NonceSize + body.Length + TagSize];
        head.CopyTo(packet, 0);
        nonce.CopyTo(packet, head.Length);
        int start = head.Length + NonceSize;
        using var gcm = new AesGcm(key, TagSize);
        gcm.Encrypt(nonce, body, packet.AsSpan(start, body.Length), packet.AsSpan(start + body.Length), head);
        return packet;
    }

    /// <summary>Decrypts a HELLO or WELCOME. Returns null if it was not made with this key.</summary>
    public static byte[]? OpenSetup(ReadOnlySpan<byte> packet, byte[] key)
    {
        int head = SetupHeaderSize + KeyIdSize, start = head + NonceSize;
        int length = packet.Length - start - TagSize;
        if (length < 0) return null;
        byte[] body = new byte[length];
        using var gcm = new AesGcm(key, TagSize);
        try
        {
            gcm.Decrypt(packet.Slice(head, NonceSize), packet.Slice(start, length), packet[^TagSize..], body, packet[..head]);
            return body;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    public sealed record HelloBody(byte[] PhoneNonce, byte[] PhoneId, string Name);

    public static HelloBody? ReadHello(byte[] body)
    {
        if (body.Length < 33) return null;
        return ReadName(body, 32) is { } name ? new(body[..16], body[16..32], name) : null;
    }

    public static byte[] WelcomeBody(byte[] phoneNonce, byte[] laptopNonce, uint sessionId, string name)
    {
        byte[] id = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(id, sessionId);
        return [.. phoneNonce, .. laptopNonce, .. id, .. NameBytes(name)];
    }

    static string? ReadName(byte[] body, int at)
    {
        int length = body[at];
        if (body.Length < at + 1 + length) return null;
        // Shown in the window, so drop anything that is not printable text.
        string name = Encoding.UTF8.GetString(body, at + 1, length);
        name = string.Concat(name.Where(c => !char.IsControl(c))).Trim();
        return name.Length == 0 ? "Phone" : name;
    }

    static byte[] NameBytes(string name)
    {
        while (Encoding.UTF8.GetByteCount(name) > MaxNameBytes) name = name[..^1];
        byte[] text = Encoding.UTF8.GetBytes(name);
        return [(byte)text.Length, .. text];
    }
}

/// <summary>Encrypts or decrypts session packets in one direction. Not thread-safe.</summary>
public sealed class PacketCipher(uint sessionId, byte[] key) : IDisposable
{
    readonly AesGcm _gcm = new(key, Protocol.TagSize);

    public byte[] Seal(byte type, ulong counter, ReadOnlySpan<byte> body)
    {
        byte[] packet = new byte[Protocol.SessionHeaderSize + body.Length + Protocol.TagSize];
        packet[0] = type;
        BinaryPrimitives.WriteUInt32BigEndian(packet.AsSpan(1), sessionId);
        BinaryPrimitives.WriteUInt64BigEndian(packet.AsSpan(5), counter);
        Span<byte> nonce = stackalloc byte[Protocol.NonceSize];
        Nonce(type, counter, nonce);
        _gcm.Encrypt(nonce, body, packet.AsSpan(Protocol.SessionHeaderSize, body.Length),
            packet.AsSpan(Protocol.SessionHeaderSize + body.Length), packet.AsSpan(0, Protocol.SessionHeaderSize));
        return packet;
    }

    public byte[]? Open(ReadOnlySpan<byte> packet, out byte type, out ulong counter)
    {
        type = 0;
        counter = 0;
        int length = packet.Length - Protocol.SessionHeaderSize - Protocol.TagSize;
        if (length < 0) return null;
        type = packet[0];
        counter = BinaryPrimitives.ReadUInt64BigEndian(packet[5..]);
        Span<byte> nonce = stackalloc byte[Protocol.NonceSize];
        Nonce(type, counter, nonce);
        byte[] body = new byte[length];
        try
        {
            _gcm.Decrypt(nonce, packet.Slice(Protocol.SessionHeaderSize, length), packet[^Protocol.TagSize..], body,
                packet[..Protocol.SessionHeaderSize]);
            return body;
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
    }

    static void Nonce(byte type, ulong counter, Span<byte> nonce)
    {
        nonce.Clear();
        nonce[0] = type;
        BinaryPrimitives.WriteUInt64BigEndian(nonce[4..], counter);
    }

    public void Dispose() => _gcm.Dispose();
}
