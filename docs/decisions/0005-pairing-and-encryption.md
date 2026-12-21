# 5. Pair with a QR code, encrypt everything

Status: accepted, 2026-12-22

## Problem

A laptop's sound includes calls and private videos. On shared Wi-Fi, others must not be
able to listen in, or connect a phone of their own.

## Decision

The laptop shows a **QR code with a random 32-byte secret**. Whoever can see the screen can
pair, and nobody else. Both sides derive their keys from it, and every packet is
encrypted with **AES-256-GCM**, which also reveals tampering.

Each code works for one phone. After that the laptop shows a new one, so a photo of a used
code is worthless. The secrets are stored encrypted: by the Android Keystore on the
phone and by Windows (DPAPI) on the laptop.

## Rejected

| Option | Why not |
|---|---|
| No encryption, "it is only the local network" | Public Wi-Fi is a local network too |
| A 4 or 6 digit PIN | Short enough to guess, unless a more complicated protocol protects it |
| Accounts and a server | Costs money, collects data, and stops working when the server does |
| TLS or DTLS | Built around certificates, which two devices on a home network do not have |

## Known limits

- **No forward secrecy.** Someone who records the encrypted traffic *and* later steals the
  secret from one of the devices could decrypt the recording.
- Anyone on the network can see that Blue Speaker is running, but not what it plays.

## How we know both sides agree

`shared/make_vectors.py` is a third, separate implementation in Python. It writes
example packets that the C# and the Kotlin tests must both reproduce or read.
