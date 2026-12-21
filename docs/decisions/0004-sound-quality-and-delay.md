# 4. Uncompressed sound and a buffer the user can choose

Status: accepted, 2026-12-22

## Problem

Wi-Fi delivers packets unevenly. Playing each one the moment it arrives would stutter.
Waiting longer hides that, but then the sound falls behind the picture.

## Decision

- **Uncompressed** 48 kHz, 16-bit stereo, 5 ms per packet. About 1.6 Mbit/s.
- **Two buffers:** Video holds back 60 ms, Music 200 ms. After an interruption the
  buffer grows for a while by itself.
- **Clock correction:** the laptop's and phone's clocks never run at quite the same speed.
  The phone plays up to 0.4 % faster or slower to keep the buffer level. That is far
  too little to hear as a change in pitch.

Without the correction, clocks that differ by 0.02 % would use up the whole Video buffer
in five minutes.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Opus compression | Saves bandwidth that a home network has plenty of. Costs delay, quality and a library on both sides | Real networks where 1.6 Mbit/s is too much |
| 10 ms packets | Larger than one network frame, so each would be split, and losing half loses all | Nothing |
| One fixed buffer | Video and music want opposite things | Nothing |

## What we measured

Laptop sound through the real network code into the phone engine, running on the same laptop:

| Case | Lost | Interruptions | Delay |
|---|---|---|---|
| Clean network | 0 | 0 | 80 ms |
| 3 % of packets dropped, clocks 0.02 % apart | 0 | 0 | 83 ms |

The phone's own speaker path adds more delay. **That has not been measured yet**, and
neither has real Wi-Fi.
