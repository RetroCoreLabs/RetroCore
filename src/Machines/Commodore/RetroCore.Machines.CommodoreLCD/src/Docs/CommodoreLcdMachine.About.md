# Commodore LCD

A portable Commodore prototype shown at the Winter CES in January 1985 and never
put into production. Around half a dozen prototypes are known to survive. It has
a 480x128 monochrome LCD, a full-travel keyboard, battery-backed RAM, and a
built-in office suite in ROM.

## Keyboard

The keyboard is a Commodore keyboard, and behaves like one.

 - **The machine starts in UPPER CASE, and SHIFT does not change that.** On a
   Commodore, SHIFT plus a letter gives a GRAPHICS character, not a lower-case
   one. This is the real hardware's behaviour, not a limitation.
 - **Lower case is `C=` + `SHIFT`** — on this keyboard `C=` is mapped to **Left
   Alt**, so press **Left Alt + Shift**. It toggles, so the same chord goes back.
 - **F1 to F8 are the soft keys** shown along the bottom line of the screen. The
   labels change with the application: RENAME / COPY / DIRECTORY / ... in the
   shell, GRAPHIC / DLOAD / DIRECTORY / ... in BASIC, SCREEN / NO SCROLL /
   RECEIVE / ... in TERMINAL.
 - You can also **click the soft keys on screen** instead of pressing the F key.

## Pointing at the screen

The prototype has no touchscreen — that was never built — so clicking is a
convenience of this emulator rather than emulated hardware.

 - **Clicking a soft key** on the bottom bar presses the matching function key.
 - **Clicking an application name** in the picker starts that application. Note
   that this is a COLD start: the machine clears its RAM and resets, so you will
   see the ROM check go by before the application appears.
 - **Clicking an option in a pop-up list** walks the highlight onto it with the
   cursor keys.

## Battery-backed RAM

The whole of RAM is battery-backed on this machine, exactly as on the real
hardware, and this emulator persists it. That means **the machine resumes where
you left it** rather than cold-booting — if you left it in TERMINAL, it comes
back in TERMINAL.

To force a cold start back to the application picker, delete the machine's
`Nvram/nvram.bin`, or press the `OTHER APP` soft key (F7) to reach the other
built-in applications.

## Applications in ROM

BASIC 3.6, a word processor, a spreadsheet (CALCSHEET), a memo pad, an address
book, a scheduler and a terminal. The picker lists the ones meant to be started
directly.

## Not emulated

There is no modem attached, so TERMINAL has nothing to talk to. Its serial port
is present and its interrupt works — which is what lets TERMINAL run at all —
but the line is idle.
