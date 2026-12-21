using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

// Records whatever the laptop is playing into a WAV file.
// Usage: CaptureToWav [output.wav] [--seconds N] [--device "part of name"]

string outputPath = "capture.wav";
double? seconds = null;
string? deviceFilter = null;

for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--seconds" && i + 1 < args.Length &&
        double.TryParse(args[i + 1], System.Globalization.CultureInfo.InvariantCulture, out double s) &&
        s > 0 && s <= 86400)
    {
        seconds = s;
        i++;
    }
    else if (args[i] == "--device" && i + 1 < args.Length)
    {
        deviceFilter = args[++i];
    }
    else if (!args[i].StartsWith("--"))
    {
        outputPath = args[i];
    }
    else
    {
        Console.Error.WriteLine($"Bad option or value: {args[i]}");
        Console.Error.WriteLine("Usage: CaptureToWav [output.wav] [--seconds N] [--device \"part of name\"]");
        return 1;
    }
}

using var enumerator = new MMDeviceEnumerator();
if (!enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
{
    Console.Error.WriteLine("Windows has no active audio output to record.");
    return 1;
}

MMDevice device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
string defaultId = device.ID;

Console.WriteLine("Audio outputs (* = Windows default):");
foreach (MMDevice d in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
    Console.WriteLine($"  {(d.ID == defaultId ? "*" : " ")} {d.FriendlyName}");

if (deviceFilter is not null)
{
    MMDevice? match = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active)
        .FirstOrDefault(d => d.FriendlyName.Contains(deviceFilter, StringComparison.OrdinalIgnoreCase));
    if (match is null)
    {
        Console.Error.WriteLine($"No active output matches \"{deviceFilter}\".");
        return 1;
    }
    device = match;
}

using WasapiRecorder capture = new WasapiRecorderBuilder()
    .WithDevice(device)
    .WithLoopbackCapture()
    .Build();
WaveFormat format = capture.WaveFormat;
Console.WriteLine($"Recording: {device.FriendlyName}");
Console.WriteLine($"Format:    {format.SampleRate} Hz, {format.Channels} channels, {format.BitsPerSample}-bit");

WaveFileWriter output;
try
{
    output = new WaveFileWriter(outputPath, format);
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"Cannot write {outputPath}: {ex.Message}");
    return 1;
}
using WaveFileWriter writer = output;
var gate = new object();
// All times are in 100 ns units, like Windows' packet timestamps.
long lastPacketEnd = 0;
long framesWritten = 0;
long framesFilled = 0;
int gapsFilled = 0;
Exception? failure = null;
using var stopped = new ManualResetEventSlim();

static long Now() => (long)(Stopwatch.GetTimestamp() * (10_000_000.0 / Stopwatch.Frequency));

void WriteSilence(long frames)
{
    byte[] zeros = new byte[format.SampleRate / 10 * format.BlockAlign];
    for (long left = frames * format.BlockAlign; left > 0; left -= zeros.Length)
        writer.Write(zeros, 0, (int)Math.Min(left, zeros.Length));
    framesWritten += frames;
}

// Windows can send no packets at all while nothing is playing. Without this,
// a 3 second pause would vanish and later audio would land too early.
// Gaps under 30 ms are ignored: they are timestamp jitter, not real pauses,
// and filling them would add audible clicks.
void FillGapUntil(long time)
{
    long gap = time - lastPacketEnd;
    if (gap < 300_000) return;
    long frames = gap * format.SampleRate / 10_000_000;
    WriteSilence(frames);
    framesFilled += frames;
    gapsFilled++;
}

capture.DataAvailable += (buffer, flags, _, timestamp) =>
{
    if (buffer.IsEmpty) return;
    lock (gate)
    {
        long frames = buffer.Length / format.BlockAlign;
        long duration = frames * 10_000_000 / format.SampleRate;
        long packetStart = flags.HasFlag(AudioClientBufferFlags.TimestampError)
            ? Now() - duration
            : timestamp;

        FillGapUntil(packetStart);
        if (flags.HasFlag(AudioClientBufferFlags.Silent))
        {
            WriteSilence(frames); // Windows says to ignore the buffer's contents here
        }
        else
        {
            writer.Write(buffer);
            framesWritten += frames;
        }
        lastPacketEnd = packetStart + duration;
    }
};
capture.RecordingStopped += (_, e) => { failure = e.Exception; stopped.Set(); };

using var stopRequested = new ManualResetEventSlim();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopRequested.Set(); };

long begin = Now();
lastPacketEnd = begin;
capture.StartRecording();
Console.WriteLine(seconds is null ? "Press Ctrl+C to stop." : $"Stopping after {seconds} s.");

// Starting the device takes a moment (about 0.2 s), so count it in the time limit.
TimeSpan timeout = Timeout.InfiniteTimeSpan;
if (seconds is not null)
    timeout = TimeSpan.FromTicks(Math.Max(0, (long)(seconds.Value * 10_000_000) - (Now() - begin)));

// Wake on Ctrl+C, the time limit, or the device failing (for example, unplugged).
WaitHandle.WaitAny(
    [stopRequested.WaitHandle, stopped.WaitHandle],
    timeout);

long end = Now();
capture.StopRecording();
stopped.Wait(TimeSpan.FromSeconds(5));

lock (gate) FillGapUntil(end); // the recording may have ended during a pause

Console.WriteLine($"Saved {Path.GetFullPath(outputPath)}");
Console.WriteLine($"Length: {framesWritten / (double)format.SampleRate:F2} s " +
    $"({framesFilled / (double)format.SampleRate:F2} s of silence filled in {gapsFilled} gap(s))");

if (failure is not null)
{
    Console.Error.WriteLine($"Recording stopped early: {failure.Message}");
    return 1;
}
return 0;
