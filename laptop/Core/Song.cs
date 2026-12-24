using System.Buffers.Binary;
using System.Text;

namespace BlueSpeaker.Core;

/// <summary>What the laptop's player says it plays.</summary>
/// <param name="Cover">A JPEG, or null.</param>
public sealed record Song(string Title, string Artist, byte[]? Cover)
{
    public const int PieceBytes = 1000;
    /// <summary>Piece numbers are one byte.</summary>
    const int MaxPieces = 255;
    const int MaxTextBytes = 300;

    /// <summary>
    /// Cuts the song into parts that fit one packet each. The text comes first, so the first
    /// piece is enough to show it while the cover is still on its way.
    /// </summary>
    public byte[][] ToPieces()
    {
        byte[] text = [.. Text(Title), .. Text(Artist)];
        byte[] cover = Cover is { } c && text.Length + c.Length <= MaxPieces * PieceBytes ? c : [];
        return [.. text.Concat(cover).Chunk(PieceBytes)];
    }

    static byte[] Text(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        int length = Math.Min(bytes.Length, MaxTextBytes);
        // Never cut a character in half: its later bytes all start with the bits 10.
        while (length < bytes.Length && (bytes[length] & 0xC0) == 0x80) length--;
        byte[] result = new byte[2 + length];
        BinaryPrimitives.WriteUInt16BigEndian(result, (ushort)length);
        bytes.AsSpan(0, length).CopyTo(result.AsSpan(2));
        return result;
    }
}
