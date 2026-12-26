# 13. A whole room of phones

Status: accepted, 2026-12-26. Tested with simulated phones on one computer: six connected, and four
with different clocks, delays and packet loss measured within 0.21 ms of each other. Not yet with real ones.

Up to six phones play the same sound at the same time. The laptop app has one choice with three answers: one
phone, left and right, or whole room.

## Built on the two-phone work

Two phones already agree on a moment to play each packet (see [0009](0009-two-phones.md)). Nothing in that
depends on there being two, so the protocol did not change: STATUS says "both sides" and still gives the moment.
Phones with version 0.3 or newer can join.

- The slowest phone sets the delay for all. The delay only grows while they play, because making it shorter
  would skip sound everywhere.
- A phone that is too old to keep in step is refused while others play. Otherwise it would take over
  and silence the room.
- When a room is full, the next phone takes the place of the one that joined first.

## Why six

The sound goes to each phone separately, about 1.7 Mbit/s each. Broadcasting it once would be less, but Wi-Fi
sends broadcasts slowly and never repeats lost ones, so the sound would break up. Six is about 10 Mbit/s,
which a hotspot can carry. It is a careful guess, not a measured limit.

## Volume

Each phone has its own level. The large dial moves them all and keeps the balance: at half, a phone at 60 and
one at 30 become 30 and 15.
