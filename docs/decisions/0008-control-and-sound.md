# 8. Control, extra loudness, one app, and connecting by itself

Status: accepted, 2026-12-22

## Decision

- **Play, pause and next press the laptop's own media keys.** Nearly every player and
  browser listens to them. Windows knows whether the player is playing and whether it has
  something to skip to, so the laptop tells the phone, which shows the right picture and turns
  off a button that would do nothing. Without that knowledge, the picture follows the sound.
  (Changed in 0.3.1: version 0.3.0 always followed the sound, and was wrong in quiet parts.)
- **Volume goes to 200 %.** Up to 100 is Android's own volume. Above that the phone makes the
  sound itself louder, by up to 10 dB, which sounds about twice as loud. A limiter looks
  1.3 ms ahead and turns peaks down before they would distort.
- **The extra part works only on the phone's own speaker**, ends when someone uses the phone's
  volume buttons, and is never remembered. Headphones at that level can damage hearing.
- **Bass and treble are our own filters**, centred on what small speakers can play.
- **Sending one app** uses Windows' capture of one process and the helpers it started. If the
  app is closed, nothing is sent. Sending everything instead would leak what the person
  wanted to keep out.
- **Starting with Windows is one entry in the user's own settings**, off by default. The
  window opens minimised, but stays visible in the taskbar.
- **The phone connects by itself when its app is opened**, if switched on, and keeps waiting
  after the laptop went away. While it waits it uses no locks and leaves sound to other apps.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Android's own loudness and equalizer effects | They differ between phones, can add delay, and cannot be tested without a phone | Nothing |
| Waking the phone up to connect | Android stops apps from doing this, and it costs battery | A Bluetooth signal from the laptop |

## Measured

- One app is captured at full level even while the laptop is muted at volume 0.
- With another app playing at the same time, nothing of it reached the phone.
- Windows adds noise of one step in 65,536 to the silence of a single app. The laptop removes
  it, or the connection would never rest.

## Consequences

- A phone that is asleep may connect only when it is next woken up.
- Capturing one app needs Windows 10 version 2004 or newer.
