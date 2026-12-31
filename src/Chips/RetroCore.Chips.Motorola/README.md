# RetroCore.Chips.Motorola

Motorola peripheral chip family. Currently ships: MC6821 PIA (Peripheral Interface Adapter — two 8-bit bidirectional ports with handshaking), MC6850 ACIA (Asynchronous Communications Interface Adapter — 6800-family UART), MC6883 SAM (Synchronous Address Multiplexer — Dragon/CoCo clock divider + memory paging + DRAM refresh), MC6847 VDG (Video Display Generator — 256x192 semi-graphics / alphanumeric video), MC68901 MFP (Multi-Function Peripheral — four 8-bit timers + 8-bit GPIO with edge-triggered interrupt logic + 16-source vectored interrupt controller + USART; system MFP on Atari ST and many other 68K machines). Memory-mapped chips intended for machines with a unified address space (MC6809, MOS6502, MC68000). Interrupt generation is surfaced as named-delegate events so the host wires them to the CPU (SetINT / SetFIRQ / SetNMI) and chip packages stay CPU-agnostic.

## ROM data

The MC6847 video chip has a character ROM inside it. This package keeps the characters as a table
in the source (`src/Video/MC6847/Font.cs`); it loads no file. The checksums are of the arrays.
`MC6847VDG.ReadTextScreen()` reads the 32 x 16 alphanumeric screen back as text, in the order of
that font (semigraphics as `?`), for `machine.screen.text`.

| Table | Size | MD5 | SHA-1 |
|---|---|---|---|
| `font_6847` (the 64 characters) | 768 | `9c5c26563c82a4a59ad448c762af465d` | `9819104e286bfbf4b3cf597ff033267c987499c6` |
| `semi_graph_4` (block graphics, 2 x 2) | 192 | `ac6e4db05b8685b8f6b0e075bf556936` | `f475b99de3a7add8969c8d06f6a68b8a4d68b636` |
| `semi_graph_6` (block graphics, 2 x 3) | 768 | `2d22e03357b77b9c8d16bea71550845a` | `0dda1021544430a69f8861d34c6a83ed5e7fdae0` |

**Where it came from:** drawn for this package from two Motorola data sheets; no ROM was read.

- *MC6847/MC6847Y MOS Video Display Generator* (1984): the size of the characters (5 x 7 dots), their
  place in the cell of 8 x 12 dots (page 18), their order (Figure 20) and the block graphics (Table 3
  and Figure 21). That sheet prints the characters as plain type and draws the dots of one example only.
- *MC6847T1 MOS Video Display Generator*, Figure 24 "Character ROM pattern" (page 23): the dots.

So the shapes are those of the later MC6847T1; a character of the first MC6847 may have looked a little
different. The comma and the semicolon reach below the seven rows on the MC6847T1; the MC6847 has no
room there, so here they stand two rows higher. The tables are under this package's MIT licence.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Motorola.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Motorola
```

## Usage

```csharp
using RetroCore.Chips.Motorola;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## License

MIT License — see [LICENSE](LICENSE).

Parts of this package come from [MAME](https://github.com/mamedev/mame) and [Dragon32-RPi-Bare-Metal](https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal), each under its own licence: see
[THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

<!-- END nuget-template-sections -->


## Controller ports

`Input/AnalogJoystick` is the CoCo and Dragon joystick circuit: two sockets of two potentiometers (0 to 5 V) and buttons, the 4529 multiplexer on SEL 1 / SEL 2, the 6-bit DAC (N x 0.0715 V + 0.25 V, TRS-80 Color Computer Technical Reference Manual, 1981, page 30) and the comparator on PIA0 PA7. A stick position becomes a voltage through the shared `AnalogInput` conversion; each machine says which socket is which and which PIA bit each button pulls low. See `src/docs/architecture/controller-input-design.md`.
