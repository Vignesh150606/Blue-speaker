# 1. Capture laptop audio with WASAPI loopback

Status: accepted, 2026-12-22

## Problem

The phone can only play what the laptop sends, so the laptop program must first
get a copy of everything Windows is playing.

## Decision

Use **WASAPI loopback** from C#, through the NAudio library (`WasapiRecorder`).
Loopback is a Windows feature that hands a program a copy of an output's sound.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Custom virtual audio driver | Complex, needs signing and an admin install | Loopback failing on many laptops |
| Recording with the microphone | Picks up the room, and fails when speakers are muted | Nothing |
| Browser screen sharing | Permission every time, less control over delay | Needing laptops where no `.exe` can run |
| Calling WASAPI without NAudio | Lots of low-level code unrelated to streaming | NAudio blocking something we need |

## What we measured (one laptop, Realtek speakers)

- **Pauses:** Windows sends no packets while nothing is playing. We use each
  packet's timestamp to fill the gap with silence, so timing is preserved.
- **Packets:** 480 frames (10 ms) each, arriving about 27 ms after their timestamp.
- **Continuity:** no dropouts inside the test tones. On the Realtek speakers, each
  1 second tone came out about 40-50 ms short; cause not investigated.
- **Mute:** capture stays at full level when the speakers are muted or turned down.
  We can silence the laptop without silencing the phone.
- **Loudness:** a 440 Hz tone played at 0.10 was captured at about 0.68 from the Realtek
  speakers, but at 0.10 from a virtual device with no effects.
  An 880 Hz tone was boosted less (about 0.48). The likely cause is
  the speaker driver's sound effects, which run before loopback copies the audio.

## Consequences

- Effects tuned for laptop speakers will also reach the phone. Compare how it
  sounds with Windows audio enhancements on and off in phase 2.
- We record one output, chosen at the start. Plugging in headphones mid-recording
  does not switch to them yet.
- Windows only. macOS and Linux need their own capture code.
