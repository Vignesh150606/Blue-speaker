# 11. The seek bar

Status: accepted, 2026-12-24. Tested on a real phone with a video in Brave, and with a simulated phone on a bad network. Not yet on the lock screen.

The phone shows where the song or video is, and jumps to where you let go of the bar.

## The position is worked out, not read

Players tell Windows their position rarely. The browser it was tried with gives it only when something
changes: 82 s into a video, Windows still said 0:00, given 82 s ago. So each side counts on by itself:

1. The laptop adds the time since the player's last word, and stops counting when it pauses
   (`laptop/Core/PlayerClock.cs`).
2. STATUS carries the result twice a second, with the length and the speed.
3. The phone counts on too. Its screen and lock screen only hear about it when counting on would
   be more than 0.4 s wrong.

Rejected: sending the position many times a second. It is more traffic for something each side can count.

## A jump shows at once

The way from the finger to the player and back takes a moment, and until then the player still gives the
old position. Taken as it comes, the bar would snap back and then forward again. So:

- The phone shows the new position at once, and ignores the laptop's until the laptop confirms the jump.
- The laptop then uses the new position too, and ignores a player that still gives the old one for 1.5 s.
  If the player ignored the jump, the bar goes back to the truth after that.
- Like a button press, a jump has a number and is repeated until confirmed, so none is lost or done
  twice. Unlike presses, jumps do not queue: only the newest matters.
- The jump goes out when the finger lets go. If another song starts before that, it is dropped.

## Limits

- Without a length, as with live streams, there is no bar. If the player cannot jump, the bar only shows
  the position.
- As with the title, it is about the player that Windows puts first.
