using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using BlueSpeaker.Core;

namespace BlueSpeaker.App;

/// <summary>What the app remembers. Kept in the user's own profile, with phone keys encrypted by Windows.</summary>
public sealed class Settings
{
    sealed record SavedPhone(byte[] Id, string Name, byte[] ProtectedSecret);
    sealed record Saved(byte[] LaptopId, bool MuteLaptop, List<SavedPhone> Phones, List<string>? MutedDevices, SoundApp? SoundFrom = null, bool TwoPhones = false, Sharing? Sharing = null);

    static readonly string DefaultFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BlueSpeaker", "settings.json");

    readonly string _file;
    readonly object _gate = new();

    public byte[] LaptopId { get; private set; } = RandomNumberGenerator.GetBytes(Protocol.IdSize);
    public bool MuteLaptop { get; set; } = true;
    /// <summary>The one app to send to the phone, or null for all.</summary>
    public SoundApp? SoundFrom { get; set; }
    /// <summary>What to do with more than one phone.</summary>
    public Sharing Sharing { get; set; }
    public IReadOnlyList<PairedPhone> Phones { get; set; } = [];
    /// <summary>Outputs this app has muted and not yet restored. Not empty at start means the last run crashed.</summary>
    public List<string> MutedDevices { get; set; } = [];

    public Settings(string? file = null)
    {
        _file = file ?? DefaultFile;
        try
        {
            if (JsonSerializer.Deserialize<Saved>(File.ReadAllText(_file)) is not { } saved) return;
            LaptopId = saved.LaptopId;
            MuteLaptop = saved.MuteLaptop;
            MutedDevices = saved.MutedDevices ?? [];
            SoundFrom = saved.SoundFrom;
            Sharing = saved.Sharing ?? (saved.TwoPhones ? Sharing.Sides : Sharing.One); // before 0.6 there was only a switch for two
            Phones = [.. saved.Phones.Select(p => new PairedPhone(p.Id, p.Name,
                ProtectedData.Unprotect(p.ProtectedSecret, null, DataProtectionScope.CurrentUser)))];
        }
        catch (Exception ex) when (ex is IOException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            // First start, or a file from another computer. Phones will simply pair again.
        }
    }

    public void Save()
    {
        lock (_gate)
        {
            var saved = new Saved(LaptopId, MuteLaptop,
                [.. Phones.Select(p => new SavedPhone(p.PhoneId, p.Name,
                    ProtectedData.Protect(p.Secret, null, DataProtectionScope.CurrentUser)))],
                [.. MutedDevices], SoundFrom, Sharing == Sharing.Sides, Sharing);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
                // Write next to it and swap, so a crash halfway cannot destroy the old file.
                File.WriteAllText(_file + ".new", JsonSerializer.Serialize(saved));
                File.Move(_file + ".new", _file, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still works for now, but phones will have to pair again next time.
            }
        }
    }
}
