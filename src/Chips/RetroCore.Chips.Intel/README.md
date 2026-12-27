# RetroCore.Chips.Intel

Intel silicon emulators for the RetroCore ecosystem.

| Chip | Type | Summary |
|------|------|---------|
| `Intel82586` | `IMemoryDevice` | LAN coprocessor — DMA-driven Ethernet MAC (Sun-2 / Sun-3 Carrera boards). |
| `I8259` | `IIODevice` | 8259A Programmable Interrupt Controller — 8 prioritised IRQs, ICW/OCW sequence, EOI, priority rotation, master/slave cascade. |
| `I8253` | `IIODevice` | 8253/8254 Programmable Interval Timer — three 16-bit down counters, six modes, binary/BCD, GATE inputs, per-counter OUT events. |
| `I8255PPI` | `IIODevice` | 8255A Programmable Peripheral Interface — ports A/B/C + control word, Mode 0/1/2, bit set/reset, handshaking. |
| `I8237A` | `IIODevice` | 8237A DMA Controller — four channels, single/block/demand/cascade, autoinit, DREQ/DACK/HRQ/EOP. |
| `Intel82072` | `IMemoryDevice` | 82072 floppy controller (Sun-4c) — MSR/DSR + FIFO, seek / recalibrate / sense / specify / configure / dumpreg, polling interrupt after reset. Built from the 82077AA data sheet, as the 82072 sheet is not online; data commands are not modelled yet and throw. |

Together the 8259 / 8253 / 8255 / 8237A form the IBM PC/XT interrupt, timer, I/O
and DMA core (consumed by the PC/XT machine). Each is CPU-agnostic:
interrupt and transfer signals are surfaced as named-delegate events the machine
wires to the CPU and peripherals.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Intel.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Intel
```

## Usage

```csharp
using RetroCore.Chips.Intel;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Intel/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Intel/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Intel/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
