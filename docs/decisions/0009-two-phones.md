# 9. Two phones, left and right

Status: accepted, 2026-12-22. Measured with simulated phones, and heard on two real ones.

## The problem

Two phones that play the same sound more than about 5 ms apart make its direction wander.
From about 30 ms on it is an echo. But each phone has its own clock, its own sound chip that
runs a little fast or slow, its own delay before a sound leaves the speaker, and its own gaps
in the Wi-Fi.

## Decision

**The laptop says when, and each phone works out how.**

1. Every STATUS carries the laptop's clock. The phone compares it with its own, as computers
   do over the internet with NTP, and trusts only the quickest of the last 24 answers.
2. The laptop tells both phones the same moment for the same packet. The moment is late
   enough for the slower phone.
3. Android reports when a sample really leaves the speaker. The phone starts exactly on time,
   then plays up to 0.4 % faster or slower to stay there. That is too little to hear.
4. The laptop sends each phone its own side, so the phones need no setting.

Each phone shows its half of one round speaker, cut at the inner edge, so that two phones side
by side look like what they are: one speaker in two parts. The laptop shows the same two halves.

It is off by default. With it off, a second phone takes over from the first, as before.

## Rejected

| Option | Why not | What would change our mind |
|---|---|---|
| Give both phones the same buffer length | The phones differ in what comes after the buffer, by 100 ms and more | Nothing |
| Let one phone follow the other | Their messages to each other are often blocked on shared Wi-Fi | Nothing |
| Listen with the microphone to measure the delay | Needs microphone permission and a quiet room | Many phones that report their delay wrongly |
| More than two phones | Left and right need two | People asking for it |

## Measured

The real laptop program sent noise to two simulated phones. Their clocks were a day apart,
their sound chips differed by 120 parts in a million, one had 90 ms more delay, and one lost
2 % of its packets.

| | Apart on average | At worst |
|---|---|---|
| Real program, one computer, 24 s with a pause | 0.15 ms | 0.5 ms |
| Simulated uneven Wi-Fi, 60 s with a pause | 0.15 ms | 1.1 ms |

## Consequences

- After 10 s of silence a phone lets its sound chip sleep. It then needs a moment to learn its
  own delay again, so the first instant of sound may stutter on two phones.
- **Some phones report their delay wrongly.** The Sound settings have a Timing slider for that.
- The delay grows to what the slower phone needs, so two phones suit music better than video.
- Both phones need version 0.3.0 or newer.
