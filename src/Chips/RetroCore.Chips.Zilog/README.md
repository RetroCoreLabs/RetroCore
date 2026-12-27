# RetroCore.Chips.Zilog

Zilog peripheral chip family. Currently ships: Z80CTC (Z8430 — 4-channel counter/timer), Z80PIO (Z8420 — 2-port parallel I/O), Z80SIO (Z8440/Z8470 — serial I/O controller covering both full SIO and DART variants). Machines consume via IIODevice attachment to SystemBus. Interrupt generation is surfaced as an event — the host wires it to the CPU's SetINT API so chip packages stay CPU-agnostic.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Chips.Zilog.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Zilog
```

## Usage

```csharp
using RetroCore.Chips.Zilog;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

## Receiving bytes from a host line (Z80 SIO)

The chip is single-threaded, like every chip in the ecosystem: `Z80SIO2.SetRXByte` is called on the
machine thread only. A transport's reader thread (a real COM port, a socket) never reaches the chip;
it writes the machine's console port, which queues the byte until the machine thread delivers it
before the CPU runs (`Z80Sio2ChannelConsole` in `Adapters.Console.Zilog` and
`MachineBase.DrainConsoleInput`). Inside the chip the bytes wait in a ring and move into the
three-byte receive FIFO one per character time of the programmed baud rate (start + data + parity +
stop bit times, in receive-clock edges), so a host that is faster than the emulated line is throttled
exactly as a real line would throttle it, and the CPU sees bytes at the rate its firmware was written
for. `PendingReceiveCount` reports what is still waiting in the ring.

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Zilog/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Zilog/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Zilog/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
