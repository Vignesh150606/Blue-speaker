# 3. UDP, with the laptop calling out first

Status: accepted, 2026-12-22

## Problem

The phone must find the laptop and get a steady stream from it, without the user typing
addresses, changing the firewall or having administrator rights.

## Decision

Sound travels in **UDP** packets. The laptop **broadcasts** a short "I am here" packet
every second, and the phone answers it.

The direction matters. Windows Firewall drops packets that arrive uninvited on networks
marked Public, which is the default for new Wi-Fi networks. But once a program has sent
a broadcast, Windows expects answers and lets packets in to it.

## What we measured

Firewall on, network marked Public, and a rule that **blocks** the program, which is what
Windows adds when someone cancels its question. A second system (Linux, in a virtual
machine on the same laptop) sent 20 packets a second:

- the program stays silent: **nothing** arrives
- it broadcasts for the first 4 seconds: **everything** arrives, for all 14 seconds of the
  test and from any port

The finished `.exe`, blocked by the same rule, connected and delivered 1,355 packets of
sound without losing one. This still has to be repeated with a real phone on Wi-Fi.

## Rejected

| Option | Why not |
|---|---|
| TCP or WebSocket | One lost packet holds up everything behind it. For live sound, a short gap is better than a growing delay |
| WebRTC | Solves crossing the internet, which we never do. Large, and it decides the buffering for us |
| mDNS (how printers are found) | Works, but the firewall would still block the stream itself |
| Asking the user to allow it in the firewall | Needs administrator rights, which college and office laptops often lack |

## Consequences

- UDP does not resend anything, so the phone asks again for packets it misses.
- Networks that keep devices apart, common in colleges and cafés, cannot work.
  The phone's hotspot is the way around, and the app and the website say so.

The exact packets are in [protocol.md](../protocol.md).
