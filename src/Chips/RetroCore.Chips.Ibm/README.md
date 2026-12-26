# RetroCore.Chips.Ibm

IBM PC / XT **board-level** peripherals — the parts that are IBM motherboard
logic rather than a standalone vendor chip. The Intel silicon (8259 PIC, 8253
PIT, 8255 PPI, 8237A DMA) lives in `RetroCore.Chips.Intel`; the
µPD765 floppy controller lives in `RetroCore.Chips.Nec`; the
MC6845 CRT controller lives in `RetroCore.Chips.Motorola`. This
package is the home for the pieces that are specific to the IBM PC board.

## Contents

| Chip | Type | Summary |
|------|------|---------|
| `IbmPcVideoCard` | `IDisplayChip` + `IIODevice` | MDA / CGA video card. Reuses the Motorola `MC6845CRTC` for all timing and register storage; adds the CP437 font ROM, MDA monochrome + CGA colour text rendering, CGA 320×200 / 640×200 graphics, the mode/colour-select registers, and the status register (retrace bits) the BIOS polls. |
| `PCSpeaker` | `ISoundChip` | 1-bit PC speaker. Driven by Port-61h control bits and the PIT counter-2 square wave; DC-offset filter centres the waveform; pushes samples to the mixer. |
| `PostCodePort` | `IIODevice` | The port-80h POST diagnostic card. Captures the boot-progress codes the BIOS writes during POST and raises an event so a host can log them. |
| `IbmFonts` | static data | CP437 character ROM — CGA 8×8 and MDA 8×14 glyph tables. |

## ROM data

The video card's character ROM is kept as two byte tables in `src/Video/IbmFonts.cs`; no file is
loaded. (The VGA card holds no font of its own: its glyphs are the ones the VGA BIOS loads.)

- **MDA 8 x 14 font** (`Mda8x14Font`, 3,584 bytes): the code comment names `FONTS/PC-IBM/MDA9.F14`
  in <https://github.com/viler-int10h/vga-text-mode-fonts> and calls it public domain. The bytes
  were not compared with that file again.
- **CGA 8 x 8 font** (`Cga8x8Font`, 2,048 bytes; the VGA card also copies it into its font memory at
  start-up on the 286): **source not recorded** (checked the comments in `IbmFonts.cs`, this README,
  `src/docs`, and the git history, which starts with commit `2f2707b71`, 2026-06-24).
  Licence: not known.

## Design notes

- **No duplicated CRTC.** `IbmPcVideoCard` owns and ticks an `MC6845CRTC`
  instance and reads its sync pins / cursor / display-start registers. There is
  no second copy of the CRTC register file — the IBM video card is exactly the
  pixel/font/attribute logic that sits *downstream* of a real 6845.
- **The card owns the CRTC's clock.** Register only the card with the machine's
  `DeviceScheduler`; the card ticks the CRTC. The CRTC is exposed via
  `IbmPcVideoCard.Crtc` for the Cli chip browser, but must NOT be
  scheduler-registered separately (that would double-tick it).

## License

MIT — see the repository root.
