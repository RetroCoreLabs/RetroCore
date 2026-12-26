# TODO — RetroCore.Machines.TDV2200

```status
package: RetroCore.Machines.TDV2200
phase: one picture (phase 5 of 6) — both boards on their real firmware, text and graphics overlaid on one screen in both hosts; Z80 clock, NMI source and how the two pictures line up are ASSUMED (BUGS.md)
boots: yes — real 9 S firmware passes its power-on ROM sum (A = 0xAA at 0x06B6, U93 + U32 with the factory test table), shows no error number, lights the cursor; MODE twice (Ctrl+HJELP) shows the set-up screen "TDV 2200/9 S / Rev. Lev. 24"; host text on screen, keys to the host; the host's identify request (US ESC \" 17 h) is answered by the graphics board's firmware through the main board
tests: 81 pass, 0 fail, 0 skipped (whole package, measured 2026-12-12, 1 h 5 min; plus the explicit NOTIS-BG replays, their timing, the 19200-baud flow-control chart test, the terminal spec generator and the firmware trace tests)
blocker: none for the emulator; the hardware assumptions need a photo of the board and of a chart on a real screen
```

**Status:** The main board runs the real 9 S firmware unpatched. The TD720 graphics board runs
its real firmware on its own Z80: it starts, answers the identify request with its banner, and
draws Tektronix vectors into its picture memory where the scales say. The two boards are joined
over the link, text and graphics share one picture, and the machine runs in retrocore-cli and the
Avalonia app with the on-screen 4580 keyboard, its lamps on the operator panel and the light pen on mouse clicks. Not yet: the live
NOTIS-BG run on an ND host. The facts every part rests on, with their sources, are in `src/docs/tdv2200-9s-hardware-facts.md`.

## Next

1. The NOTIS-BG line chart draws live from a private copy of D102 (2026-12-10,
   screenshots/live-d102-notis-bg-ex05-ex06-chart.png): log in as NOTIS, Archive Fetch
   BG-EX05-EN-C04:CDBG and BG-EX06-EN-C04:DABG, handshake XON/XOFF, Shift+Print, Enter through the
   Display form. Axes, labels and legend draw, but the curve is one vertical line at x = 0 and the
   x axis reads -1 / 0 / 1. The bytes recorded from real D102 on 12-05 give the same picture, so
   the ND sends every category as 0 - the fault is on the ND side, not in this terminal. NOTIS-BG
   C04 runs on the ND-100 (no ND-500 on D102); with FPP32 it stops with FORTRAN exceptions in
   SINE/COSINE, so FPP48 is right and the fault is in the ND-100 48-bit float path (Nuget BUGS.md).
   With the SINTRAN line set per ND-210793 6.1 (README) the chart stays up at normal terminal
   speed; before, the XOFF/XON bytes reached NOTIS-BG as keys and closed it.
   Fixed the same day: after a chart the terminal hung (black screen, sends and reads nothing). The
   SIO interrupt was acknowledged when raised, not when the CPU took it, so a receive request
   raised over a waiting transmit request left the transmit request under service for ever (SIO
   RR0 = 7E, transmit flag 5D51 = 01). Test HostByteDuringAWaitingTransmitInterrupt_KeysStillGoToTheHost.

## Open questions

- The Z80 clock and what drives the board's NMI: ASSUMED (frame tick, 4 MHz), BUGS.md. The
  firmware ties them: it counts 49-cycle loops over two NMI periods (0DF3) and picks one of
  three timing sets.
- Where the graphics dots sit relative to the text, and what graphics latch bit 5 and STX/ETX
  (port 60 bit 3) do to the video: read in the firmware (facts file), not in hardware.
- Graphics board status port 20 bits 2, 3, 4, port 60, port C0, latch bits 3-7: read by the
  firmware, nothing drives them yet (the light pen will drive some of them).

- What main-board selects 1, 3, 4, 5 enable (the firmware never uses them; they read 0 here).
- The 9 S character clock: the TMS9927 values give 47.2 Hz at the 2215's crystal.
- U63 is 16 KB; only the first 4 KB is drawn. How the other pages are chosen, and what the upper
  four bits of the 8-bit attribute RAM do.
- The 4580's own processor is not run (its ROM tables and its repeat counts are). Key repeat
  timing rests on the 2400 bit/s line rate, whose clock comes from the 1980 drawings. LOCK and CAPS work and have lamps on the on-screen keyboard; where the lamps sit on the
  real keyboard and their colour are not verified (drawn red, below the keys).
- The real factory contents of the set-up memory: not read from a real 9 S. The emulator starts
  with the owner's default (SGR, Extended Control On, Modem Leased, measured through the
  firmware's own menu); the other parameter bytes are the 2215's, the test table is built from
  the firmware's own rule. The 9 S unpacks through the mask table at 9200, not 0999.
