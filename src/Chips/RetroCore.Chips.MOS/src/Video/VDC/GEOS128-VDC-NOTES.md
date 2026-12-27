# What GEOS 128 does with the MOS 8563 VDC

This note lists every use GEOS 128 makes of the 80-column video chip, so that the chip
model in `MOS8563.cs` (same folder) can be checked against it. The tests that drive the
chip with exactly these values are in `../../../tests/Vdc8563GeosTests.cs`.

## Sources

| Short name | What it is | How sure |
|---|---|---|
| GEOS | The reverse engineered Berkeley Softworks GEOS source (Maciej Witkowiak, Michael Steil), 128 build (`bsw128`). File names below are relative to the root of that source tree. Line numbers are those of the copy read on 2026-12-26. | Read directly. It is the kernal only: what GEOS programs (geoPaint, geoWrite, the desktop, Configure) do on top is NOT covered. |
| Ref C | "VDC (Video Display Controller) reference", Graham, 2010-2012, oxyron.de `html/registers_vdc.html` | A register table on the web. Not measured by us. |

Not read: the Commodore 128 Programmer's Reference Guide chapter on the 8563 and
"Mapping the Commodore 128". No copy was at hand. A row below that names no source is
not measured and has no source we can name.

## The two ports

GEOS names them `vdcreg = $D600` and `vdcdata = $D601` (`inc/c64.inc` lines 91-92).

Every access has the same shape (`kernal/c128/vdc_base.s` lines 19-31):

```
stx vdcreg        ; register number to $D600
bit vdcreg        ; read status
bpl <back>        ; loop until bit 7 is set
sta vdcdata       ; or: lda vdcdata
```

So GEOS needs from the status port:

- **Bit 7 (ready)**: polled before every data port access, everywhere. GEOS never gives
  up on this loop, so a chip that never sets bit 7 hangs GEOS.
- **Bits 0-2 (version)**: read once per colour mode change (`kernal/c128/vdc.s`
  lines 56-63). If they are not 0, GEOS sets bits 0-2 of the value it writes to register 25.
- **Bit 5 (vertical blank)** and **bit 6 (light pen)**: not used anywhere in the GEOS
  kernal source (searched for every read of `vdcreg`).

## Registers GEOS writes

### Start-up table (`kernal/c128/vdc_init.s`, `VDC_IniTbl`, lines 37-39)

`InitVDC` walks registers 36 down to 0. For each it READS the register, and writes the
table value only when the read value differs and the table value is not `$FF`.
The table holds the value as the chip reads it back: bits a register does not have are 1.

| Reg | Value | Meaning of the value |
|---|---|---|
| 0 | `$7E` | 127 character times per line |
| 1 | `$50` | 80 columns shown |
| 2 | `$66` | horizontal sync position |
| 3 | `$49` | sync widths |
| 5 | `$E0` | vertical adjust 0 (top 3 bits do not exist) |
| 7 | `$20` | vertical sync position (the mode table writes it again) |
| 8 | `$FC` | no interlace (top 6 bits do not exist) |
| 10 | `$A0` | cursor mode 01 = cursor off, start line 0 (bit 7 does not exist) |
| 11 | `$E7` | cursor end line 7 |
| 12, 13 | `$00`, `$00` | picture starts at video RAM address `$0000` |
| 14, 15 | `$00`, `$00` | cursor address 0 |
| 22 | `$78` | character 8 pixels wide, all 8 shown |
| 23 | `$E8` | last line of a row that shows data = 8 |
| 27 | `$00` | no extra address step per row |
| 29 | `$F8` | underline line |
| 34, 35 | `$7D`, `$64` | where the line is blanked |
| 4, 6, 9, 16-21, 24-26, 28, 30-33, 36 | `$FF` | left alone by this table |

### Colour mode tables (`kernal/c128/vdc.s`, `_SetColorMode` lines 38-87, tables lines 95-114)

`_SetColorMode` takes mode 0-4 in A. For each (register, value) pair it reads the
register and writes only when different. Then: register 28 is read, bit 4 cleared, and
set again for modes 2, 3 and 4 (lines 71-81); register 26 = `scr80colors`; register 24 =
`scr80polar`. Both come from `kernal/init/init2.s` lines 44-45: `scr80polar = $40`,
`scr80colors = $E0`.

| Reg | Mode 0 | Mode 1 | Mode 2 | Mode 3 | Mode 4 | Meaning |
|---|---|---|---|---|---|---|
| 4 | `$20` | `$20` | `$20` | `$40` | `$80` | rows per frame - 1 |
| 6 | `$19` | `$16` | `$19` | `$32` | `$64` | rows shown: 25, 22, 25, 50, 100 |
| 7 | `$1C` | `$1C` | `$1C` | `$38` | `$70` | vertical sync row |
| 9 | `$E7` | `$E7` | `$E7` | `$E3` | `$E1` | lines per row - 1: 8, 8, 8, 4, 2 lines |
| 20, 21 | `$3880` | `$3880` | `$4000` | `$4000` | `$4000` | attribute start address |
| 25 | `$87` | `$C0` | `$C0` | `$C0` | `$C0` | bit 7 bitmap, bit 6 attributes on. Low bits become 7 when the version is not 0 |
| 36 | `$F5` | `$F5` | `$F5` | `$F4` | `$F2` | memory refresh cycles per line |
| 28 bit 4 | 0 | 0 | 1 | 1 | 1 | 64 KB addressing |
| 26 | `$E0` | `$E0` | `$E0` | `$E0` | `$E0` | foreground 14, background 0 |
| 24 | `$40` | `$40` | `$40` | `$40` | `$40` | bit 6 reverse screen on, bit 7 clear = fill |

What each mode is on screen:

| Mode | Picture | Colour cell | Lines | Video RAM needed |
|---|---|---|---|---|
| 0 | 640x200, two colours from register 26 | none | 25 x 8 = 200 | 16000 bytes |
| 1 | 640x176 | 8x8 | 22 x 8 = 176 | 14080 bitmap + 1760 colours at `$3880`, fits 16 KB |
| 2 | 640x200 | 8x8 | 25 x 8 = 200 | 16000 + 2000 at `$4000`, needs 64 KB |
| 3 | 640x200 | 8x4 | 50 x 4 = 200 | 16000 + 4000 at `$4000`, needs 64 KB |
| 4 | 640x200 | 8x2 | 100 x 2 = 200 | 16000 + 8000 at `$4000`, needs 64 KB |

`GetColorAddr` (`kernal/c128/vdc.s` lines 140-184) computes the address of a colour
byte: `$3880 + ...` for modes 0-1 (line 173, `COLOR_MATRIX_80_1`) and `$4000 + ...`
for modes 2-4 (line 171). This matches registers 20/21 above.

The first call is `_DoFirstInitIO` (`kernal/hw/hw1b.s` lines 86-89): `InitVDC`, then
`SetColorMode` with A = 0.

### Leaving the 80-column screen (`kernal/graph/mode.s` lines 33-41)

When GEOS switches to the 40-column screen it writes register 26 = `$00` and
register 25 = `$80`: bitmap, attributes off, black on black.

### Video RAM access

| What | Where in GEOS | Registers |
|---|---|---|
| Store one byte at an address | `kernal/c128/vdc.s` `StaFBuff_0`, lines 357-380 | 18 = high, 19 = low, 31 = byte |
| Load one byte from an address | `kernal/c128/vdc.s` `LF52D` / `LF4C5`, lines 268-287 and 310-312 | 18, 19, then read 31 |
| Store or load the next byte | `kernal/c128/vdc.s` lines 232-239, 298-301, 387-397; `kernal/graph/line.s` lines 594-596, 625-627; `kernal/c128/softsprites.s` lines 429-432, 525-527, 548-551 | 31 again, relying on the address stepping on by one after each access |
| A run of the same byte | `kernal/c128/vdc.s` `VDCFillr4LA`, lines 218-229; caller `kernal/graph/line.s` line 255 (solid horizontal line) | store one byte through 31, then register 30 = count - 1. A count of 1 writes no register 30 at all. Register 24 bit 7 is 0 (fill) |
| Read or write a colour byte | `kernal/c128/vdc.s` `_ColorCard`, lines 116-135 | same store / load as above, at the address from `GetColorAddr` |

The bitmap is one bit per pixel, 80 bytes per line, line 0 at address 0
(`VDCNextLine` adds `SCREENPIXELWIDTH/8` = 80, `kernal/c128/softsprites.s` lines 286-293).

### Not used by the GEOS kernal

- Block copy (register 24 bit 7, registers 32 and 33). No write of register 32 or 33
  and no value with bit 7 for register 24 was found in the kernal source.
- Registers 16 and 17 (light pen), 14 and 15 other than the start-up zero.
- Text mode. GEOS runs the chip in bitmap mode only.
- Smooth scroll, interlace, double width pixels, gap fill (register 25 bits 4 and 5).

## Chip behaviour GEOS relies on, and where the model gets it from

| Behaviour | Source | Notes |
|---|---|---|
| Bitmap mode on with register 25 bit 7; one bit per pixel, leftmost pixel = bit 7, bytes taken in address order from the address in registers 12/13 | Ref C | Not measured. |
| Next line of the bitmap = this line + register 1 + register 27 | Ref C | Not measured. |
| Attributes off: 1 bit = register 26 high nibble, 0 bit = register 26 low nibble | Ref C | Not measured. |
| Attributes on: one byte per 8 pixel wide cell, from the address in registers 20/21, next row = + register 1 + register 27, a row is register 9 + 1 lines high. Low nibble = colour of 1 bits (foreground), high nibble = colour of 0 bits (background) | Ref C table "VDC character attributes" | Not measured. |
| Register 24 bit 6 (reverse screen) flips every bitmap bit before the colour is chosen | Source: none found | Not measured. With GEOS's `$40` a 1 bit therefore shows the HIGH nibble (or register 26 low nibble). GEOS writes its VIC-II colour bytes the same way round (high nibble = colour of 1 bits), which fits. That fit is our reading, not a quoted fact. |
| Lines of a row after the line number in register 23 show as bitmap byte 0 | Source: none found | Not measured. GEOS sets 8 with at most 8 lines per row, so nothing is cut. |
| No cursor, no blink, no underline in bitmap mode | Source: none found | Not measured. GEOS has the cursor off anyway (register 10 = `$A0`). |
| Bits a register does not have read back as 1 | Ref C footnote 1, and the GEOS tables themselves | Not measured. GEOS's own table has `$E0` for register 5, so `$E0` is used. |
| A register number above 36 reads `$FF` | Source: none found | Not measured. Register 37 exists only on the 8568; it is not modelled, so it reads `$FF` here too. |
| Count 0 in register 30 means 256 bytes | Source: none found | Not measured. |
| Register 28 bit 4 chooses how the 16 address bits go to the RAM chips, whatever RAM is fitted | Source: none found | Not measured. See `MapVideoRamAddress` in `MOS8563.cs`. |
| Status bit 7 is 0 for a short time after an access to registers 18, 19, 30 or 31 | Source: none found | NOT built: the model has no CPU clock to count against, and GEOS only ever waits for the bit. The model answers "ready" always. |
| Horizontal smooth scroll (register 25 bits 0-3) moves the picture by pixels; rest value is 7 on version 1 and 2 | Source: none found | NOT built. The frame is always drawn at the rest position. GEOS writes the rest value on version 1 and 2 (the "or 7" above). |
| Version in status bits 0-2 | Ref C | Ref C says 1 = 8563, 2 = 8568; GEOS tests for 0 as well (see above). The model just returns the number the machine gives it. |

## What the machine has to give the chip for GEOS

- 64 KB video RAM for colour modes 2, 3 and 4: constructor argument `vramSize: 65536`,
  or `SetVideoRamSize(65536)` on a chip that is already built (the new RAM is empty).
  With 16 KB those modes cannot work: the colour bytes at `$4000` and up land inside
  the bitmap. That follows from the address rules in `MapVideoRamAddress`; it was not
  seen on a real machine by us.
- A version number: constructor argument `version`, or the `Version` property. With 0,
  GEOS writes `$C0` to register 25; with 1 or 2, `$C7`. The picture in this model is
  the same either way.
