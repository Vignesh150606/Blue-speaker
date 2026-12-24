using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using BlueSpeaker.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace BlueSpeaker.App;

/// <summary>
/// Follows the title, artist and cover that the player gives to Windows. Apart from
/// <see cref="PlayerWatch"/>, so that a slow cover never holds up the play button.
/// </summary>
sealed class SongWatch : IDisposable
{
    const int EveryMs = 500;
    /// <summary>Players often give the title first and the right cover a moment later.</summary>
    const int CoverMayChangeMs = 6000;
    /// <summary>The longer side. Sharp on a lock screen, and about 50 KB.</summary>
    const uint CoverSize = 480;
    const ulong MaxCoverFile = 20_000_000;
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(3);

    readonly Action<Song?> _changed;
    readonly CancellationTokenSource _stop = new();

    /// <param name="changed">Called when something changed. Null if no player names a song.</param>
    public SongWatch(Action<Song?> changed)
    {
        _changed = changed;
        _ = Task.Run(Follow);
    }

    async Task Follow()
    {
        Song? told = null;
        byte[]? file = null;
        long coverUntil = 0;
        int missing = 0;
        GlobalSystemMediaTransportControlsSessionManager? manager = null;
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask().WaitAsync(Patience);
                var media = manager.GetCurrentSession() is { } session
                    ? await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(Patience) : null;
                string title = media?.Title?.Trim() ?? "", artist = media?.Artist?.Trim() ?? "";
                if (title == "")
                {
                    // Between two songs there may be none for a moment. Do not blink then.
                    if (++missing >= 3 && told is not null) Tell(told = null);
                }
                else
                {
                    missing = 0;
                    if (told?.Title != title || told.Artist != artist)
                    {
                        file = null;
                        coverUntil = Environment.TickCount64 + CoverMayChangeMs;
                        Tell(told = new Song(title, artist, null));
                    }
                    if (Environment.TickCount64 < coverUntil && await Read(media!.Thumbnail) is { } now
                        && (file is null || !now.AsSpan().SequenceEqual(file)))
                    {
                        file = now;
                        Tell(told = told with { Cover = await Shrink(now) });
                    }
                }
            }
            catch (Exception)
            {
                // The player closed just now, gave a broken picture, or this Windows cannot tell.
                manager = null;
                if (++missing >= 3 && told is not null) Tell(told = null);
            }
            try { await Task.Delay(EveryMs, _stop.Token); } catch (OperationCanceledException) { }
        }
    }

    void Tell(Song? song)
    {
        if (!_stop.IsCancellationRequested) _changed(song);
    }

    static async Task<byte[]?> Read(IRandomAccessStreamReference? picture)
    {
        if (picture is null) return null;
        using var stream = await picture.OpenReadAsync().AsTask().WaitAsync(Patience);
        if (stream.Size is 0 or > MaxCoverFile) return null;
        var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
        var read = await stream.ReadAsync(buffer, buffer.Capacity, InputStreamOptions.None).AsTask().WaitAsync(Patience);
        return read.ToArray();
    }

    /// <summary>Makes a small JPEG of any picture Windows can read. Null if it cannot.</summary>
    static async Task<byte[]?> Shrink(byte[] file)
    {
        try
        {
            using var input = new MemoryStream(file).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(input);
            double scale = Math.Min(1, (double)CoverSize / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
            uint width = Math.Max(1, (uint)(decoder.PixelWidth * scale)), height = Math.Max(1, (uint)(decoder.PixelHeight * scale));
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                new BitmapTransform { ScaledWidth = width, ScaledHeight = height, InterpolationMode = BitmapInterpolationMode.Fant },
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);

            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output,
                new Dictionary<string, BitmapTypedValue> { ["ImageQuality"] = new(0.85, Windows.Foundation.PropertyType.Single) });
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, width, height, 96, 96, pixels.DetachPixelData());
            await encoder.FlushAsync();
            var result = new MemoryStream();
            output.Seek(0);
            await output.AsStreamForRead().CopyToAsync(result);
            return result.ToArray();
        }
        catch (Exception)
        {
            return null; // the title alone is still useful
        }
    }

    public void Dispose() => _stop.Cancel();
}
