# Protocol, version 1

How the laptop and the phone talk. Everything is UDP. Integers are big-endian;
audio samples are little-endian, because both devices already use that order.

## Connecting

```
LAPTOP                                          PHONE
BEACON  broadcast to port 47800, every second ─►
        ◄──────────────────────────────  HELLO    "I hold a key you know"
WELCOME ─────────────────────────────►            "So do I. Here is a new session"
        ◄──────────────────────────────  PING     first packet under the new keys
AUDIO, STATUS ───────────────────────►
        ◄────────────────────  PING, RESEND
```

The laptop sends audio only after the first valid PING. A recorded and replayed
HELLO therefore gets an attacker nothing, not even the encrypted stream.

The phone sends HELLO to the addresses from the QR code and to wherever a BEACON
came from. The laptop has to broadcast in any case: that is what makes Windows Firewall let
the phone's packets in. See [decision 3](decisions/0003-finding-and-sending.md).

## The QR code

`BSPK1:` followed by this data in Base45 (RFC 9285):

laptop id (16), secret (32), port (2), then up to four IPv4 addresses (4 each).

QR codes store Base45's characters compactly, so the code stays at 37 by 37 squares.

## Keys

The QR code holds a random 32-byte secret, used by one phone only. Everything else
comes from it through HKDF-SHA256 (output length 32 unless noted):

| Key | Salt | Info |
|---|---|---|
| key id (8 bytes) | empty | `blue-speaker v1 key id` |
| hello key | empty | `blue-speaker v1 hello` |
| welcome key | empty | `blue-speaker v1 welcome` |
| laptop to phone | phone nonce + laptop nonce | `blue-speaker v1 laptop to phone` |
| phone to laptop | phone nonce + laptop nonce | `blue-speaker v1 phone to laptop` |

Encryption is AES-256-GCM with a 16-byte tag at the end of the ciphertext. The bytes
before the nonce or ciphertext are always authenticated.

## Setup packets

All start with `BSPK`, a version byte (1) and a type byte.

| Type | Name | Rest of the packet |
|---|---|---|
| 1 | BEACON | laptop id (16) |
| 2 | HELLO | key id (8), nonce (12), encrypted: phone nonce (16), phone id (16), name length (1), name |
| 3 | WELCOME | key id (8), nonce (12), encrypted: phone nonce (16), laptop nonce (16), session id (4), name length (1), name |
| 4 | UNKNOWN KEY | key id (8). Not authenticated, so it is only a hint |
| 5 | WRONG VERSION | nothing. The version byte is the one the laptop speaks |

## Session packets

Header: type (1), session id (4), counter (8). The nonce is the type, three zero bytes
and the counter. Each type counts separately, so a nonce is never used twice.

| Type | Name | From | Encrypted contents |
|---|---|---|---|
| 0x10 | AUDIO | laptop | 240 frames of 48 kHz 16-bit stereo, or nothing for silence |
| 0x11 | STATUS | laptop | next audio counter (8), idle flag (1), time from the last PING (8), volume request number (1), wanted volume in percent (1), last button press done (1), part (1): 0 both sides, 1 left, 2 right, time since the last PING came in, in µs (4), laptop's clock in µs (8), when packet 0 is due to be heard, by that clock (8), player (1): 1 known, plus 2 playing, 4 has a next, 8 has a previous, 16 can jump, song number (1): 0 none, last jump done (1), position in ms (4), length in ms (4): 0 unknown, speed in percent (2): 0 paused |
| 0x12 | BYE | laptop | reason (1): 1 quit, 2 another phone took over, 3 removed, 4 disconnected on the laptop (since 0.3.0, others count as 1) |
| 0x13 | SONG PIECE | laptop | song number (1), piece number (1), how many pieces (1), up to 1000 bytes |
| 0x20 | PING | phone | phone's clock (8), buffered ms (2), volume in percent (1), last volume request followed (1), button press number (1), button (1): 1 play or pause, 2 next, 3 previous, delay this phone needs in ms (2), jump number (1), position to jump to in ms (4) |
| 0x21 | RESEND | phone | up to 32 of: first audio counter (8), count (1) |
| 0x22 | BYE | phone | nothing |
| 0x23 | WANT SONG | phone | song number (1), then up to 8 piece numbers (1 each) |

- AUDIO counters have no gaps, so a missing counter always means a lost packet.
- A resent packet is the original bytes again, so the nonce rule still holds.
- PING goes out every 500 ms. It goes out more often just after connecting, while a button
  press waits, and while several phones play. Each one is answered with a STATUS. After 5 s without one, the laptop ends the session.
- STATUS also goes out at once when sound stops, so the phone knows nothing was lost.
- The fields from the volume on were added after version 0.1.0. Both sides accept packets
  without them, and hide what the other side cannot do.
- Volume goes to 200 %. Above 100 % the phone adds up to 10 dB of its own.
- A button press is repeated in every PING until a STATUS says it was done. The laptop does
  each number once. The next press waits for that, so none is lost or done twice.
- A jump works like a press, but a newer one replaces one that still waits. The position in STATUS is
  the one at the moment of sending. See [decision 11](decisions/0011-seek-bar.md).
- The due time is 0 while one phone plays alone. With two, both aim for it, which is what
  keeps them in step. See [decision 9](decisions/0009-two-phones.md).
- The laptop repeats its last volume request in every STATUS. The phone follows each number
  once, so its own volume buttons keep working. Request number 0 means nothing was asked.
- All pieces of a song together are: title length (2), title, artist length (2), artist, then the cover as a JPEG,
  or nothing. The first piece always holds the whole text. See [decision 10](decisions/0010-song-and-cover.md).
- The song number changes whenever the title, artist or cover does. The phone then asks for the pieces.
- The phone treats 3 s without any packet as a lost connection and starts over.
