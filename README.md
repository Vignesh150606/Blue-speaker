# Blue-speaker

Use your phone as a speaker for your laptop, over Wi-Fi.

**Status:** phase 1. The laptop program can record system audio to a file.
Nothing is sent to a phone yet.

## Record laptop audio (Windows)

Needs the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project laptop/CaptureToWav -- capture.wav --seconds 10
```

Leave out `--seconds` to record until Ctrl+C. Use `--device "name"` to record an
output other than the Windows default.

## Decisions

- [1. Capture laptop audio with WASAPI loopback](docs/decisions/0001-laptop-audio-capture.md)
