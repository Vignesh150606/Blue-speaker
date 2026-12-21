# 6. How the two apps look and behave

Status: accepted, 2026-12-22

## The idea

Both apps and the website are drawn as **the punched metal front of a loudspeaker**. The
holes open with the real sound. Yellow appears in one place only: the lamp that means
"playing".

## Laptop

- **WPF, one `.exe`, nothing to install.** It contains .NET, which is why it is about 62 MB.
  Without that, many people would first have to install .NET.
- **No icon hidden near the clock.** Closing the window stops everything. A program that
  sends your sound somewhere should not run where you cannot see it.
- **The laptop is muted while the phone plays**, because hearing both sounds like an echo.
  A switch turns this off. The app writes down what it muted *before* muting, so if it
  crashes, the next start puts the sound back.

## The QR code

It is made of round holes too, and that nearly broke it:

- The first version held a web-style link. It needed so many small holes that it was hard
  to scan. Packing the same data as Base45 made each hole larger.
- Rounding the three corner squares made it **unreadable** to our test scanner. They are
  now plain squares.

## Phone

- Playing continues with the screen off, through a notification with a Disconnect button.
- A call, another app or unplugged headphones pause it, as with any music app. Without
  that, unplugging headphones would suddenly play out loud.
