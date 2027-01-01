# RetroCore.Chips.Motorola

Motorola peripheral chip family. Currently ships: MC6821 PIA (Peripheral Interface Adapter — two 8-bit bidirectional ports with handshaking), MC6850 ACIA (Asynchronous Communications Interface Adapter — 6800-family UART), MC6883 SAM (Synchronous Address Multiplexer — Dragon/CoCo clock divider + memory paging + DRAM refresh), MC6847 VDG (Video Display Generator — 256x192 semi-graphics / alphanumeric video), MC68901 MFP (Multi-Function Peripheral — four 8-bit timers + 8-bit GPIO with edge-triggered interrupt logic + 16-source vectored interrupt controller + USART that passes whole characters, not single bits, with the time a sent character takes when the board names the timer output on the transmitter clock pin; system MFP on Atari ST and many other 68K machines). Memory-mapped chips intended for machines with a unified address space (MC6809, MOS6502, MC68000). Interrupt generation is surfaced as named-delegate events so the host wires them to the CPU (SetINT / SetFIRQ / SetNMI) and chip packages stay CPU-agnostic.

## ROM data

The MC6847 video chip has a character ROM inside it. This package draws those characters in the
source (`src/Video/MC6847/Font.cs`), where they can be seen as pictures; it loads no file.
`MC6847VDG.ReadTextScreen()` reads the 32 x 16 alphanumeric screen back as text, in the order of
those characters (semigraphics as `?`), for `machine.screen.text`.

| Chip | Characters | Where the dots were read |
|---|---|---|
| MC6847 | 64 | A photograph of the chip: [MC6847 Base Layer](https://commons.wikimedia.org/wiki/File:MC6847_Base_Layer.jpg) by Sean Riddle, CC BY 3.0. The data sheet (Motorola, 1984) shows the dots of the letter B only |
| MC6847T1 | 96, with small letters | Figure 24, "Character ROM pattern", of the MC6847T1 data sheet (Motorola, ADI-1048, 1985) |

The semigraphic blocks are calculated from figure 21 of the MC6847 data sheet.

## MC6847 and MC6847T1

`MC6847VDG` is either chip: `new MC6847VDG(part: VdgPart.MC6847T1)`, or the property `Part`. The MC6847
is the default. The MC6847T1 differs in the text modes only:

| Pin | MC6847 | MC6847T1 |
|---|---|---|
| GM0 | joined to INT/EXT: semigraphics 6 instead of 4 | small letters for codes 00 to 1F |
| GM1 | nothing | every character inverse |
| GM2 | nothing | border green or orange instead of black, with GM1 low |

Its characters stand two lines higher in their cell, and it has no semigraphics 6. `BorderColor` gives
the colour of the border; the border is not part of the picture.

### Colours

The eight colours are worked out from the voltages on the chip's three video pins, as a colour television
turns them into red, green and blue. The voltages are the typical values of the data sheet (MC6847, 1984,
page 3 and figure 10; the MC6847T1 sheet gives the same). The strength of the colour is measured against
the chip's colour burst, and the burst, the black level and the step from the two colour signals to red,
green and blue are those of the American television standard (47 CFR 73.682 and 73.699, figures 6 and 8).
Black is drawn as no light and the brightest level as full light.

| Colour | Y | Phase A (R-Y) | Phase B (B-Y) | As drawn |
|---|---|---|---|---|
| green | 0.54 V | 1.0 V | 1.0 V | `1BFF00` |
| yellow | 0.42 V | 1.5 V | 1.0 V | `FFFF1F` |
| blue | 0.65 V | 1.5 V | 2.0 V | `3C12FF` |
| red | 0.65 V | 2.0 V | 1.5 V | `B9003C` |
| buff | 0.42 V | 1.5 V | 1.5 V | `FFFFFF` |
| cyan | 0.54 V | 1.0 V | 1.5 V | `1BD999` |
| magenta | 0.54 V | 2.0 V | 2.0 V | `FF2FFF` |
| orange | 0.54 V | 2.0 V | 1.0 V | `FF8300` |

`ColourStrength` is the colour knob of the television: the two colour signals are multiplied by it before
they become red, green and blue. 1 is the chip's own signal, 0 gives greys of the same brightness. A new
value is used from the next picture on. `VdgColour` holds the machine setting `colour` with its three steps:
`full` (1), `soft` (0.5) and `none` (0). No document gives a value for a softer picture; half is a choice.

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
