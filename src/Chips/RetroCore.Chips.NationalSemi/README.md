# RetroCore.Chips.NationalSemi

National Semiconductor chips for the RetroCore emulation framework.

## DP8390 Network Interface Controller

The Ethernet chip on the Novell NE1000 and NE2000 cards (and later the 3Com 3C503), built from
National's data sheet "DP8390D/NS32490D NIC Network Interface Controller", July 1995
(literature number SNLS377A). Page numbers in the source refer to that document.

What the chip does here:

- the three register pages selected by the command register;
- the receive buffer ring: 256-byte pages between PSTART and PSTOP, the 4-byte header in front
  of each packet, the boundary check when a packet needs a new page, and the overwrite warning;
- remote DMA read, remote DMA write and the send packet command, through a data port the card
  wires to its bus;
- transmit and receive at the wire rate of 10 Mbit/s (one chip clock per byte, 1.25 MHz);
- the interrupt status and mask registers and the INT pin;
- the address filter: own address, multicast hash, broadcast, promiscuous and monitor mode;
- the three tally counters and the three loopback modes.

The chip's local bus (the card's buffer RAM and station address PROM) is reached through two
delegates the card supplies. `Dp8390EthernetController` puts the chip on a machine's Ethernet
manager, so frames reach the host network the same way as for every other network chip.

Things the chip does not do yet fail loudly with an exception; they are listed in
`Nuget/BUGS.md`.

## MM58167B real-time clock

**MM58167B** Microprocessor Real-Time Clock: milliseconds-through-month BCD counters, 56-bit alarm RAM, dual interrupt outputs. Used on the Sun-2 mainboard at OBIO offset 0x7F2800.

## NS16550A / NS16450 UART

**NS16550A / NS16450** UART (`Ns16550`): the eight registers, the 16-byte receive FIFO with trigger levels, the prioritised interrupts, modem lines and loopback. Given a time source, it also has the receive-FIFO character timeout (four character times from the divisor, LCR and the crystal). Used as the console of the RISC-V virt machines. It models no serial line: a byte leaves the moment it is written (see `Nuget/BUGS.md`).

The clock and the UART were in a package of their own, under the old brand name, until
2026-12-22; the two packages were merged into this one.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.NationalSemi.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.NationalSemi
```

## Usage

```csharp
using RetroCore.Chips.NationalSemi;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.NationalSemi/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.NationalSemi/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.NationalSemi/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
