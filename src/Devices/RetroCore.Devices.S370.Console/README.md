# RetroCore.Devices.S370.Console

The IBM console printer-keyboard for the RetroCore System/360 and System/370 machines:
the 3215 (System/370), the 3210 Model 1 and the 1052 Model 7 (System/360). One class,
`S370ConsolePrinterKeyboard`, with the model as a setting; all three take the same channel
commands and differ only in speed.

It implements `IS370Device` from `RetroCore.Buses.S370Channel`.

## Commands

| Code | Command | Source |
|---|---|---|
| 01 | Write, no carrier return | GA24-3557-3 page 15 |
| 09 | Write with automatic carrier return | page 16 |
| 0A | Read | page 16 |
| 04 | Sense (one byte) | page 16 |
| 03 | No-op | page 16 |
| 0B | Audible alarm | page 17 |

Any other code: unit check with command reject. Write and read while not ready: unit check with
intervention required. The request key (`PressRequestKey`) gives attention; not ready to ready
(`SetReady`) gives device end.

## Host side

`Console` is a byte-stream console (UTF-8) like a serial port, so the cli and the window app can
attach to it. Printed EBCDIC is turned into Unicode with code page 037, a new line is sent as
CR LF, the alarm as BEL. Typed keys are kept until a whole line is typed: CR or LF is the END
key, ESC is the CANCEL key. Keys are shown to the host as
they are typed and are not shown again when the read prints the line. Backspace takes back the
last character (a host convenience; the real keyboard has only CANCEL). A line that no read has
asked for half a second after it was ended (or after the print then running) presses REQUEST by itself, so a host user only
types the command and Enter; `s370.request` and the panel key still press it by hand. The half
second is a chosen value. The keys that are not typewriter keys are methods too: `PressRequestKey`,
`PressEndKey`, `PressCancelKey`, `SetReady` (GC38-0015-2 "Console Printer-Keyboards"). The window app
shows them under the console's tab and under the drawn operator panel; both hosts have them as
`console.key <port> [key]` and `s370.button <address> [key]`. ALTER/DISPLAY and ALARM RESET are not
built, so they are not shown.

## Timing

3215: 12 ms per printed or spaced position, carrier return 6.67 ms per position (12 ms under 7
positions), line feed 140 ms, line feed overlapped with returns longer than 16 positions
(GA24-3550-1 Figure 4). 3210 and 1052: 64.5 ms per character and 15 inches per second carrier
return (GA22-6942-1 page 30); their 140 ms line feed is a chosen value, no source found. All are
settable properties. `InstantPrinting` makes printing take no machine time (the machine setting
`console-speed`).

## Channel signals

The device also implements `IS370SignalingDevice`:

- A read issued before the operator has finished a line waits (`NoEndYet`) and ends through
  `EndOperation` when END or CANCEL is typed.
- The request key (attention) and not ready to ready (device end) call `StatusPending`, so the
  channel queues an I/O interruption, held while an operation runs.
- No-op and alarm are immediate operations: channel end and device end at initial selection
  (GA24-3557-3 pages 16-18), so START I/O ends with condition code 1.

HALT I/O: not implemented. The manuals read say only that a halt I/O does not clear a device end
at the printer-keyboard (GA24-3557-3 page 18), nothing about stopping a read or write.

## Not built yet

- Device end comes after the whole new line, not when the carrier starts to return.
- A read that ends later does not add the printing time of the typed keys.
- Alter/display, parity and equipment checks.

## Sources

- IBM 3215 Console Printer-Keyboard Component Description, GA24-3550-1 (bitsavers).
- IBM System/370 Model 145 Functional Characteristics, GA24-3557-3 (bitsavers).
- IBM System/370 Model 155 Functional Characteristics, GA22-6942-1 (bitsavers).
