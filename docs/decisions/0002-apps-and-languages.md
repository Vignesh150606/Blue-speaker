# 2. A laptop program and a Flutter app, joined by the network

Status: accepted, 2026-12-22

## Problem

Laptops can already send sound over Bluetooth, so why not let the phone act as a
Bluetooth speaker? Because Android does not let an ordinary app do that. Phones are
built to be the sending side.

## Decision

- **The network** (Wi-Fi, or the phone's hotspot) carries the sound.
- **Laptop:** a small C# program that captures the sound and sends it.
- **Phone screens:** Flutter.
- **Phone sound:** Kotlin, in an Android service. It receives, decrypts and plays.

Flutter never touches the sound. Its code can pause for a few milliseconds at any time,
and Android may stop it when the screen is off. An Android service keeps running and
shows the "playing" notification that Android requires.

The receiving code is a separate Kotlin module, `phone/android/engine`, that does not
depend on Android. It can be tested on a laptop in seconds, without a phone.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Phone as Bluetooth speaker | Needs a modified Android system | Android opening this to apps |
| React Native | Would work as well. The hard part is in Kotlin either way, and Flutter draws the animated grille itself | A team that already knows React |
| Kotlin only, no Flutter | Simplest of all for Android alone | Dropping the plan for an iPhone version |
| Web page instead of a phone app | Browsers stop or delay sound when the screen is off, and cannot use UDP | Nothing |
| Laptop program in Electron | 150 MB or more, and still needs native code to capture sound | Needing the same window on macOS and Linux |

## Consequences

- An iPhone version can reuse the screens, but needs its own sound engine in Swift.
- The laptop side works on Windows only. See decision 1.
