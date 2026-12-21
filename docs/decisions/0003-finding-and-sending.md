# 3. UDP, with the laptop calling out first

Status: accepted, 2026-12-22

## Problem

The phone must find the laptop and get a steady stream from it, without the user typing
addresses, changing the firewall or having administrator rights.

## Decision

Sound travels in **UDP** packets. The laptop **broadcasts** a short "I am here" packet
every second, and the phone answers it.

The direction matters. Windows Firewall drops packets that arrive uninvited on networks
marked Public, which is the default for new Wi-Fi networks. It does let in answers to
something the laptop sent, and that includes answers to a broadcast.

## What we measured

A program that Windows had never seen, on a network marked Public, with the firewall on:

- packets sent straight to it: **0** arrived
- answers to its broadcast: **all 37** arrived, even though Windows had added rules that
  block that program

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
