# RetroCore.Machines.M68000

Generic Motorola 68000 test-bench machine — 16 MB RAM, polled UART at $20-$23, runs Gordon Brandly's MC68000 Tiny BASIC v1.2 from a ROM file the user puts in the machine's ROMs folder (no ROM bytes in the package). Built on the canonical SystemBus + MachineBuilder. The minimal Nuget host that proves the MC68K stack runs end-to-end through MachineBase + the CLI runner. Pattern reference for porting larger 68K machines (Mac IIci, Atari ST, Sun-2/3) into Nuget.

## ROMs

One ROM, and it is **not in the package**. The user puts the file `tinybasic68k.bin` in
`<data folder>/Machines/TinyBasic68k/ROMs`; the machine finds it through its one required ROM
slot, `rom`. With the file missing or wrong nothing is copied into RAM, the slot is reported in
the machine's ROM report, and the host shows which file to put where instead of a running
machine. Put a file you own in that folder.

- **What it is:** Gordon Brandly's MC68000 Tiny BASIC, version 1.2, as a machine-code image. On
  reset the machine copies it into RAM at address 0.
- **Size and checksums:** 4,095 bytes, MD5 `71e3738c056854a56343a14b3bb98ff8` (the one the slot
  checks), SHA-1 `0856633488cf4466dca0727c008dd9cb19e3c42c`.
- **Licence:** the source header says "Copyright (C) 1984 by Gordon Brandly. This program may be
  freely distributed for personal use only. All commercial rights are reserved." It is not under
  this package's MIT licence.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.M68000.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.M68000
```

## Usage

```csharp
using RetroCore.Machines.M68000;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.M68000/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.M68000/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.M68000/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
