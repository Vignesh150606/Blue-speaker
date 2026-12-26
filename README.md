# Blue Speaker

Use your Android phone as a speaker for your Windows laptop, over Wi-Fi or the phone's
hotspot. Encrypted, free, and without an account.

**Status:** early, but working. It has played on real phones: in step with video, with the screen
locked, louder than the phone's maximum, on two phones as left and right, with the song's cover,
and with the seek bar in the app. The seek bar on the lock screen has not been tried yet, and
connecting by itself has been tested with simulated phones only. Version 0.6 is new: the volume
dial and the connection check work on a real phone, and a room has been joined by one real phone and a
simulated one. Several real phones have not been heard together in a room yet.

## What it can do

- Play everything the laptop plays, or only one app.
- Set the phone's volume from the laptop, up to about twice as loud as its own maximum.
- Play, pause and skip from the phone, its lock screen or its headset.
- See the song's title, artist and cover on the phone and its lock screen.
- See how far the song or video is, and jump to another place in it.
- Adjust bass and treble.
- Start with Windows, and connect when you open the phone app.
- Use two phones as left and right speakers, or up to six for a whole room.
- Turn the speaker itself to set the volume, for each phone or all at once.
- Say why the phone cannot connect, and what to do about it.

## How it works

```
LAPTOP                                              PHONE
Windows sound ─► capture ─► encrypt ══ Wi-Fi ══► decrypt ─► buffer ─► speaker
```

1. The laptop program copies the sound that Windows is playing.
2. It sends the copy in small encrypted packets, 200 a second.
3. The phone holds back a few of them to even out the Wi-Fi, then plays them.

| Folder | What is in it |
|---|---|
| `laptop/Core` | Capture, encryption and sending (C#) |
| `laptop/App` | The Windows app |
| `phone/lib` | The phone's screens (Flutter) |
| `phone/android/engine` | Receiving, decrypting and buffering (Kotlin, no Android needed) |
| `phone/android/app` | The Android service that plays the sound |
| `site` | The website |
| `shared` | Example packets that both sides are tested against |
| `design` | Fonts, and scripts that draw the icons and the website's images |

`laptop/CaptureToWav` records the laptop's sound to a file, and `laptop/Headless` runs the
sender without a window. Both are for testing.

## Build

The laptop app needs the [.NET 10 SDK](https://dotnet.microsoft.com/download):

```powershell
dotnet publish laptop/App -c Release -o out
```

The phone app needs [Flutter](https://docs.flutter.dev/get-started/install) 3.50 or newer:

```powershell
cd phone
flutter build apk --release --target-platform android-arm,android-arm64
```

Without `phone/android/key.properties`, the APK is signed with a debug key. It runs, but
cannot update an installed release.

The website is plain files. Open `site/index.html`.

## Test

```powershell
dotnet test --project laptop/Core.Tests -c Release
```

```powershell
cd phone; flutter test
```

```powershell
cd phone/android; ./gradlew :engine:test
```

The last one needs `gradlew`, which Flutter creates the first time you build the APK.

## Decisions

Why it is built this way, and what was rejected:

1. [Capture laptop audio with WASAPI loopback](docs/decisions/0001-laptop-audio-capture.md)
2. [A laptop program and a Flutter app, joined by the network](docs/decisions/0002-apps-and-languages.md)
3. [UDP, with the laptop calling out first](docs/decisions/0003-finding-and-sending.md)
4. [Uncompressed sound and a buffer the user can choose](docs/decisions/0004-sound-quality-and-delay.md)
5. [Pair with a QR code, encrypt everything](docs/decisions/0005-pairing-and-encryption.md)
6. [How the two apps look and behave](docs/decisions/0006-the-apps.md)
7. [A static page on Vercel, downloads on GitHub](docs/decisions/0007-website-and-downloads.md)
8. [Control, extra loudness, one app, and connecting by itself](docs/decisions/0008-control-and-sound.md)
9. [Two phones, left and right](docs/decisions/0009-two-phones.md)
10. [Song title and cover](docs/decisions/0010-song-and-cover.md)
11. [The seek bar](docs/decisions/0011-seek-bar.md)
12. [The phone says why it cannot connect](docs/decisions/0012-connection-check.md)
13. [A whole room of phones](docs/decisions/0013-whole-room.md)
14. [The speaker is the volume control](docs/decisions/0014-volume-dial.md)

The packets are described in [docs/protocol.md](docs/protocol.md).
