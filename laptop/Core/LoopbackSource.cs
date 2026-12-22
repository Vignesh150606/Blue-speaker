using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace BlueSpeaker.Core;

public interface IAudioSource : IDisposable
{
    /// <summary>Raised with 48 kHz 16-bit stereo audio, in whatever sizes Windows delivers.</summary>
    event Action<ReadOnlyMemory<byte>>? Data;
    /// <summary>Null while capturing normally, otherwise what is wrong.</summary>
    event Action<string?>? ProblemChanged;
    void Start();
}

/// <summary>Captures what the laptop, or one app on it, is playing. Follows Windows when the default output changes.</summary>
public sealed class LoopbackSource : IAudioSource
{
    static readonly WaveFormat Format = new(Protocol.SampleRate, 16, Protocol.Channels);

    readonly MMDeviceEnumerator _devices = new();
    readonly MMDeviceNotificationClient _changes;
    readonly AutoResetEvent _restart = new(false);
    readonly Thread _thread;
    volatile bool _closing;
    volatile string? _program;

    public event Action<ReadOnlyMemory<byte>>? Data;
    public event Action<string?>? ProblemChanged;

    /// <summary>The program to capture alone, see <see cref="SoundApp.Program"/>, or null for everything.</summary>
    public string? Program
    {
        get => _program;
        set
        {
            _program = value;
            _restart.Set();
        }
    }

    /// <summary>The chosen program is not open, so there is nothing to capture. <see cref="ProblemChanged"/> tells when this changes.</summary>
    public bool ProgramIsMissing { get; private set; }

    public LoopbackSource()
    {
        _changes = _devices.CreateNotificationClient(useSynchronizationContext: false);
        _changes.DefaultDeviceChanged += (_, e) =>
        {
            if (e.Flow == DataFlow.Render && e.Role == Role.Multimedia) _restart.Set();
        };
        _thread = new Thread(Run) { IsBackground = true, Name = "Capture control" };
    }

    public void Start() => _thread.Start();

    void Run()
    {
        while (!_closing)
        {
            WasapiRecorder? recorder = null;
            string? program = _program;
            int? process = null;
            try
            {
                if (program is not null)
                {
                    process = SoundApps.Find(program, null);
                    ProgramIsMissing = process is null;
                    if (process is null)
                    {
                        // Never send everything instead: the person chose this app to keep the rest private.
                        ProblemChanged?.Invoke(null);
                        _restart.WaitOne(1000);
                        continue;
                    }
                }
                else if (!_devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    ProblemChanged?.Invoke("Windows has no sound output to capture.");
                    _restart.WaitOne(2000);
                    continue;
                }

                recorder = process is { } id ? CaptureProcess(id) : CaptureOutput();
                recorder.DataAvailable += (buffer, flags, _, _) =>
                {
                    if (buffer.IsEmpty) return;
                    byte[] copy = new byte[buffer.Length];
                    if (!flags.HasFlag(AudioClientBufferFlags.Silent) && !(process is not null && IsOnlyDither(buffer))) buffer.CopyTo(copy);
                    Data?.Invoke(copy);
                };
                recorder.RecordingStopped += (_, _) => _restart.Set();
                recorder.StartRecording();
                ProgramIsMissing = false;
                ProblemChanged?.Invoke(null);
                if (process is null) _restart.WaitOne();
                else while (!_restart.WaitOne(1000) && SoundApps.Find(program!, process) == process) { }
                recorder.StopRecording();
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or NotSupportedException)
            {
                // Common for a moment while a device is being plugged in or removed.
                ProblemChanged?.Invoke(process is null
                    ? "Windows won't let this app capture the current sound output."
                    : "Windows won't let this app capture one app alone. Choose \u201cAll apps\u201d instead.");
                _restart.WaitOne(1000);
            }
            finally
            {
                recorder?.Dispose();
            }
            _restart.Reset();
        }
    }

    WasapiRecorder CaptureOutput()
    {
        using MMDevice device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return new WasapiRecorderBuilder().WithDevice(device).WithLoopbackCapture().WithFormat(Format).Build();
    }

    static WasapiRecorder CaptureProcess(int id)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041)) throw new NotSupportedException();
        return new WasapiRecorderBuilder()
            .WithProcessLoopback((uint)id, ProcessLoopbackMode.IncludeTargetProcessTree).WithFormat(Format)
            .BuildAsync().GetAwaiter().GetResult();
    }

    /// <summary>Windows adds the faintest possible noise to the silence of one app, which would keep the connection busy forever.</summary>
    static bool IsOnlyDither(ReadOnlySpan<byte> buffer) =>
        MemoryMarshal.Cast<byte, short>(buffer).IndexOfAnyExceptInRange((short)-1, (short)1) < 0;

    public void Dispose()
    {
        _closing = true;
        _restart.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        _changes.Dispose();
        _devices.Dispose();
    }
}
