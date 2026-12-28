# RetroCore.Machines.CpmZ80

Cpuville-compatible Z80 CP/M machine — Zilog Z80 CPU + flat 64KB RAM + 2KB monitor ROM overlay at 0x0000 + 8251A-style serial UART + IDE-style disk controller. Holds no ROM bytes: the cpuville monitor ROM, CP/M BIOS, DUMP.COM, CP/M system and boot loader are files the user puts in the machine's ROMs folder.

## ROMs

**No ROM bytes are in the package.** The machine runs the programs of the cpuville single-board
Z80 computer kit, and each one is a file the user puts in `<data folder>/Machines/CpmZ80/ROMs`.
The machine finds them through its ROM slots; a file found by name must have the size and MD5
below. Put files you own in that folder.

| Slot | File | Size | MD5 | Required | What it is |
|---|---|---|---|---|---|
| `monitor` | `monitor-v8-rom.bin` | 2,026 | `145d50384625a99cfc2c2e3255dcf940` | yes | The cpuville ROM monitor, version 8, ROM build. Mapped at 0x0000 from reset (2 KB region); the program the Z80 starts in. |
| `bios` | `z80_cbios.bin` | 1,138 | `6882a39307963ac7c389c62f5a9d9209` | no | The cpuville CP/M BIOS. Written to RAM at 0xFA00 when the machine is built, and to the system tracks of drive 0 by `--install-cpm`. |
| `dump` | `dump.com` | 512 | `b2691187dd5d19e71193a0d9f690b018` | no | CP/M DUMP.COM. Written to RAM at 0x0100 when the machine is built. |
| `cpm-system` | `cpm22.sys` | 5,683 | `064b6eabef000aeb3b29bef023b0f696` | no | The CP/M 2.2 system image for the board. Written to the system tracks of drive 0 by `--install-cpm`. |
| `cpm-loader` | `cpm_loader.bin` | 136 | `f6f05a3f46ea0eddfa768653106c5a99` | no | The CP/M boot loader. Written to the first sector of drive 0 by `--install-cpm`. |

- With the monitor file missing or wrong the ROM region is empty, the slot is reported in the
  machine's ROM report, and the host shows which file to put where instead of a running machine.
- With `z80_cbios.bin` or `dump.com` missing the machine starts in the monitor and nothing is
  written to that part of RAM; the slot is reported missing in the ROM report.
- With `cpm22.sys`, `cpm_loader.bin` or `z80_cbios.bin` missing, `--install-cpm` stops with an error that names
  the file and the folders searched; no disk is written.
- Licence of all of them: **not known**.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.CpmZ80.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.CpmZ80
```

## Usage

```csharp
using RetroCore.Machines.CpmZ80;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.CpmZ80/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.CpmZ80/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.CpmZ80/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
