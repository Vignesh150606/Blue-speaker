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

/// <summary>Captures what the laptop is playing, and follows Windows when the default output changes.</summary>
public sealed class LoopbackSource : IAudioSource
{
    static readonly WaveFormat Format = new(Protocol.SampleRate, 16, Protocol.Channels);

    readonly MMDeviceEnumerator _devices = new();
    readonly MMDeviceNotificationClient _changes;
    readonly AutoResetEvent _restart = new(false);
    readonly Thread _thread;
    volatile bool _closing;

    public event Action<ReadOnlyMemory<byte>>? Data;
    public event Action<string?>? ProblemChanged;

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
            try
            {
                if (!_devices.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                {
                    ProblemChanged?.Invoke("Windows has no sound output to capture.");
                    _restart.WaitOne(2000);
                    continue;
                }

                using MMDevice device = _devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                recorder = new WasapiRecorderBuilder().WithDevice(device).WithLoopbackCapture().WithFormat(Format).Build();
                recorder.DataAvailable += (buffer, flags, _, _) =>
                {
                    if (buffer.IsEmpty) return;
                    byte[] copy = new byte[buffer.Length];
                    if (!flags.HasFlag(AudioClientBufferFlags.Silent)) buffer.CopyTo(copy);
                    Data?.Invoke(copy);
                };
                recorder.RecordingStopped += (_, _) => _restart.Set();
                recorder.StartRecording();
                ProblemChanged?.Invoke(null);
                _restart.WaitOne();
                recorder.StopRecording();
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                // Common for a moment while a device is being plugged in or removed.
                ProblemChanged?.Invoke("Windows won't let this app capture the current sound output.");
                _restart.WaitOne(1000);
            }
            finally
            {
                recorder?.Dispose();
            }
            _restart.Reset();
        }
    }

    public void Dispose()
    {
        _closing = true;
        _restart.Set();
        if (_thread.IsAlive) _thread.Join(3000);
        _changes.Dispose();
        _devices.Dispose();
    }
}
