using System.Text.Json;
using Xunit;

namespace BlueSpeaker.Core.Tests;

/// <summary>Checks our packets against ones made by shared/make_vectors.py.</summary>
public class VectorTests
{
    static readonly JsonElement V = JsonDocument.Parse(File.ReadAllText("protocol-vectors.json")).RootElement;
    static byte[] Hex(string name) => Convert.FromHexString(V.GetProperty(name).GetString()!);
    static readonly byte[] Salt = [.. Hex("phoneNonce"), .. Hex("laptopNonce")];
    static uint Session => V.GetProperty("session").GetUInt32();

    [Fact]
    public void Keys()
    {
        Assert.Equal(Hex("keyId"), Protocol.KeyId(Hex("secret")));
        Assert.Equal(Hex("helloKey"), Protocol.Derive(Hex("secret"), [], "hello"));
        Assert.Equal(Hex("toPhoneKey"), Protocol.Derive(Hex("secret"), Salt, "laptop to phone"));
        Assert.Equal(Hex("toLaptopKey"), Protocol.Derive(Hex("secret"), Salt, "phone to laptop"));
    }

    [Fact]
    public void SetupPackets()
    {
        Assert.Equal(Hex("beacon"), Protocol.SetupPacket(Protocol.Beacon, Hex("laptopId")));
        Protocol.HelloBody hello = Protocol.ReadHello(Protocol.OpenSetup(Hex("hello"), Hex("helloKey"))!)!;
        Assert.Equal(Hex("phoneNonce"), hello.PhoneNonce);
        Assert.Equal(Hex("phoneId"), hello.PhoneId);
        Assert.Equal(V.GetProperty("phoneName").GetString(), hello.Name);
        Assert.Equal(Hex("welcome"), Protocol.SealSetup(Protocol.Welcome, Hex("keyId"), Hex("welcomeKey"), Hex("welcomeNonce"),
            Protocol.WelcomeBody(Hex("phoneNonce"), Hex("laptopNonce"), Session, V.GetProperty("laptopName").GetString()!)));
    }

    [Fact]
    public void PairingCode() => Assert.Equal(V.GetProperty("pairingCode").GetString(),
        Protocol.PairingCode(Hex("laptopId"), Hex("secret"), 47801, [[192, 168, 1, 5], [10, 0, 0, 2]]));

    [Fact]
    public void SessionPackets()
    {
        using var toPhone = new PacketCipher(Session, Hex("toPhoneKey"));
        using var toLaptop = new PacketCipher(Session, Hex("toLaptopKey"));
        Assert.Equal(Hex("audio"), toPhone.Seal(Protocol.Audio, 7, Hex("pcm")));
        Assert.Equal(Hex("silence"), toPhone.Seal(Protocol.Audio, 8, []));
        Assert.NotNull(toLaptop.Open(Hex("ping"), out byte type, out ulong counter));
        Assert.Equal((Protocol.Ping, 1ul), (type, counter));
    }

    [Fact]
    public void ChangedPacketsAreRejected()
    {
        using var toLaptop = new PacketCipher(Session, Hex("toLaptopKey"));
        byte[] good = Hex("ping");
        for (int i = 0; i < good.Length; i++)
        {
            byte[] bad = [.. good];
            bad[i] ^= 1;
            Assert.Null(toLaptop.Open(bad, out _, out _));
        }
    }

    [Fact]
    public void AudioFitsInOneNetworkPacket() =>
        Assert.InRange(Protocol.SessionHeaderSize + Protocol.AudioBytes + Protocol.TagSize, 1, 1200);
}
