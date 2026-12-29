# First start

The first start ends in the application picker. Click an application to start it.

## Keyboard

The keyboard is a Commodore keyboard, and behaves like one.

- **The machine starts in UPPER CASE, and SHIFT does not change that.** On a Commodore, SHIFT plus a letter gives a
  GRAPHICS character, not a lower-case one, as on the real machine.
- **Lower case is `C=` + `SHIFT`.** `C=` is **Left Alt** on the PC, so press **Left Alt + Shift**. The same keys go
  back to upper case.
- **F1 to F8 are the soft keys** shown along the bottom line of the screen. The labels change with the application:
  RENAME / COPY / DIRECTORY / ... in the shell, GRAPHIC / DLOAD / DIRECTORY / ... in BASIC, SCREEN / NO SCROLL /
  RECEIVE / ... in TERMINAL.
- You can also **click the soft keys on screen** instead of pressing the F key.

## Pointing at the screen

The prototype has no touchscreen. Clicking is something RetroCore adds.

- **Clicking a soft key** on the bottom bar presses the matching function key.
- **Clicking an application name** in the picker starts that application. This is a COLD start: the machine clears its
  RAM and resets, so the ROM check goes by before the application appears.
- **Clicking an option in a pop-up list** moves to it with the cursor keys.

## The next start

The whole of RAM is battery-backed, as on the real machine, and RetroCore saves it. **The machine resumes where you
left it**: if you left it in TERMINAL, it comes back in TERMINAL. [Problems](problems.md) says how to get the
application picker back.
