# 12. The phone says why it cannot connect

Status: accepted, 2026-12-26. On a real phone it named a closed app after about 15 s. The other causes are tested only with
simulated phones and laptops.

"Cannot connect" has a few usual causes, and each has its own fix. The phone now looks for the cause
while it searches, and names it with the fix next to it.

## How it finds out

It runs these checks after 5 s without the laptop, then every 8 s:

| What the phone sees | What it says |
|---|---|
| No Wi-Fi and no hotspot | Turn one on |
| None of the laptop's earlier addresses is in this network | They have not met here yet: open the app, then compare the networks |
| A computer is at that address, but no call comes from the app | The app is closed on the laptop |
| Nobody is at that address | It is asleep, on another Wi-Fi, or kept apart by the network |
| The laptop's calls arrive, but what the phone sends does not | A VPN, firewall or the network blocks it |

To see whether a computer is there, the phone "knocks": it tries to open a TCP connection to the laptop's
port. Nobody listens for TCP there, and that is the point. A computer refuses, or its firewall stays silent
until the 5 s are over. At an address that nobody has, the phone's own system gives up after about 3 s with
"no route to host". So silence means that the laptop is there.

## Limits

- An address from an earlier network proves little. The first version said "probably on different networks", and a
  real phone was wrong at once: the laptop was on its hotspot, and a hotspot hands out new addresses each time it
  starts. Now it only says that they have not met here.
- It is a guess, so the words say "probably". Another device may have the laptop's old address by now.
- The phone knocks only on the laptop it already knows, and only inside its own network. It never scans.
- Android gives an app the Wi-Fi's name only with the location permission. That is too much to ask for a
  hint. So the laptop shows its Wi-Fi name, and the person compares.
