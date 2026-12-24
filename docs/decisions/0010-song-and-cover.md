# 10. Song title and cover

Status: accepted, 2026-12-24. Measured with a simulated phone: with 3 % of packets lost, a new 95 KB
cover every second arrived whole, and no sound was lost.

The phone shows what the laptop plays: title, artist and cover, in the app and on the lock screen.

## Where it comes from

Players tell Windows what they play, for its own volume panel. The laptop app reads the same
(`laptop/App/SongWatch.cs`). It works with any player that Windows shows there, and with none of its
own code per player. What a player does not tell Windows, the phone cannot show.

Some players give the title first and the right cover a moment later, so the cover is read again for
6 s after each new title. Any picture becomes a JPEG of at most 480 pixels, about 50 KB: sharp on a
lock screen, and quick to send.

## How it gets to the phone

A packet carries about 1000 bytes, so a cover has to be cut into pieces and put together again.

| Option | For | Against |
|---|---|---|
| **The phone asks for pieces over UDP** | Uses the connection that already works, with its encryption. A lost piece is asked for again | We write the asking and the joining ourselves |
| TCP beside the UDP | Does the cutting, order and repeats for us | Windows Firewall lets the phone in only because the laptop broadcast first, and that covers UDP alone. A second connection to secure as well |
| The laptop just sends every piece | Simplest | Nobody notices a lost piece, and older phone apps get packets they do not know |

**The phone asks.** STATUS carries a song number. When it changes, the phone asks for up to 8 pieces, and
for the next ones once those are here, or again after 150 ms. The title and artist are in the first
piece, so they show at once.

- At most 8 KB are on their way at a time, so the sound never waits behind a picture.
- An older phone app never asks, and an older laptop app never sends a number. Both keep working as before.
- The number says "something changed", so nothing is sent again while a song plays.

## Limits

- With "one app" chosen on the laptop, the title is still that of the player Windows puts first, which can
  be another one. The same is true for the play button.
- The cover is cropped to a square on the phone.
