# RetroCore.Chips.Motorola

Motorola peripheral chip family. Currently ships: MC6821 PIA (Peripheral Interface Adapter — two 8-bit bidirectional ports with handshaking), MC6850 ACIA (Asynchronous Communications Interface Adapter — 6800-family UART), MC6883 SAM (Synchronous Address Multiplexer — Dragon/CoCo clock divider + memory paging + DRAM refresh), MC6847 VDG (Video Display Generator — 256x192 semi-graphics / alphanumeric video), MC68901 MFP (Multi-Function Peripheral — four 8-bit timers + 8-bit GPIO with edge-triggered interrupt logic + 16-source vectored interrupt controller + USART; system MFP on Atari ST and many other 68K machines). Memory-mapped chips intended for machines with a unified address space (MC6809, MOS6502, MC68000). Interrupt generation is surfaced as named-delegate events so the host wires them to the CPU (SetINT / SetFIRQ / SetNMI) and chip packages stay CPU-agnostic.

## ROM data

The MC6847 video chip has a character ROM inside it. This package keeps that font as a byte table
in the source (`src/Video/MC6847/Font.cs`); it loads no file. The checksums are of the arrays.
`MC6847VDG.ReadTextScreen()` reads the 32 x 16 alphanumeric screen back as text, in the order of
that font (semigraphics as `?`), for `machine.screen.text`.

| Table | Size | MD5 | SHA-1 |
|---|---|---|---|
| `font_6847` (the internal character font) | 768 | `eaa4934b7d90e5d40f87313d90f2e445` | `dda3df661811f9857f56c4db8e40cb8eb0a19bd9` |
| `font_6847t1` (the MC6847T1 font) | 1,536 | `5c7868a2ad44caa70b68edce72d86e93` | `35b0a1d97d360e952842502bf9cb7027f904d8ec` |
| `font_img5x7` (older table, marked deprecated) | 768 | `049f10159032369dd35db30001f6e794` | - |
| `semi_graph_4`, `semi_graph_6` (block graphics tables) | 192, 768 | `ac6e4db05b8685b8f6b0e075bf556936`, `2d22e03357b77b9c8d16bea71550845a` | - |

**Where it came from:** the comment in `Font.cs` says the font was taken from the XRoar source
(`https://github.com/jedie/XRoar`, which no longer answers), and also names the World of Dragon
CharMap page and DragonPy's `dragon_font.py`; `font_6847t1` says it was made by a `font2c` tool.
`font_img5x7` is from <https://github.com/eyalabraham/Dragon32-RPi-Bare-Metal>. The bytes were not
compared with any of those. **Licence: not known.** XRoar's own site says GPL version 3 or later;
if these bytes did come from it, that licence would apply rather than this package's MIT licence.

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

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Motorola/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Motorola/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Motorola/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

`Input/AnalogJoystick` is the CoCo and Dragon joystick circuit: two sockets of two potentiometers (0 to 5 V) and buttons, the 4529 multiplexer on SEL 1 / SEL 2, the 6-bit DAC (N x 0.0715 V + 0.25 V, TRS-80 Color Computer Technical Reference Manual, 1981, page 30) and the comparator on PIA0 PA7. A stick position becomes a voltage through the shared `AnalogInput` conversion; each machine says which socket is which and which PIA bit each button pulls low. See `src/docs/architecture/controller-input-design.md`.
