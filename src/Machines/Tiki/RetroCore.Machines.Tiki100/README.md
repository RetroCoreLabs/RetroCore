# RetroCore.Machines.Tiki100

TIKI-100 emulation on the new NuGet stack — the Norwegian Z80 CP/M machine launched in 1984. 4 MHz Z80, 64 KB RAM + 32 KB graphics RAM + 8 KB ROM. Uses RetroCore.CPU.Z80 with peripheral chips from Chips.GeneralInstruments (AY-3-8912 sound), Chips.Zilog (Z80CTC timers + Z80PIO parallel I/O), and Chips.WesternDigital (WD1797 floppy + optional WD1010 hard disk). Machine-local glue includes the discrete TTL video logic (TikiDisplay), the Tiki keyboard matrix, and the optional 8088 expansion card.

## ROMs

No ROM is built in. The machine needs two files in `<data folder>/Machines/Tiki100/ROMs` (the
data folder is the user's RetroCore folder, `Documents\RetroCore` on Windows unless it was moved):

- **Slot `system`** (required): the KONTIKI boot ROM, 8 KB, named `kontiki.rom` (`tiki100.rom`,
  `tiki.rom`, `kontiki203w.rom` and `kontiki130.rom` are taken too), or `--rom:system=PATH`. Only
  the size is checked, not a checksum, so any KONTIKI version can be the usual file.
- **Slot `prom`** (required): the 53LS140 PROM, 256 bytes, named `53ls140.u4`. Its checksum is
  checked. A reset copies it to 0x0100, where the boot ROM reads it.

Without them the machine does not start and the program says which file is missing.

**Choosing a boot ROM version.** Other versions can lie in the same folder under any name: the
machine knows the ones in the table by their SHA-1. The `rom` option picks one:
`--rom=default` (the usual file), `--rom=v130`, `--rom=v135`, `--rom=v203w` or `--rom=hd`. A ROM
that is not in the table is picked by its file name: `kontiki.NAME.rom` is `--rom=NAME`. A version
that is not in the folder is reported as missing; no other ROM is used in its place.

| Version | What it is | Size | MD5 | SHA-1 |
|---|---|---|---|---|
| `v130` | KONTIKI boot ROM v1.30 | 8,192 | `de943011fc302c1c879b87653c4adc4b` | `d140706bb7fc8b1fbb37180d98921f5bdda73cf9` |
| `v135` | TIKI ROM v1.35 | 8,192 | `ab0004b01630ac291f7dcedb7804ce8f` | `14d622fd843833faec346bf5357d7576061f5a3d` |
| `v203w` | TIKI ROM v2.03 W; looks for a hard disk first, then the floppy | 8,192 | `1549272878e212cf7a24fe50f904be08` | `96336633ecaf1b2190c36c43295ac9f785d1f83a` |
| (slot `prom`) | the 53LS140 PROM, copied to 0x0100 | 256 | `91e34be8926e5d1a95c5ceb27bafe8aa` | `429e10de0e0e749246895801b18186ff514c12bc` |
| `hd` | Frank Fugledal's Monitor v2.00 (2016) for his HD floppy design; 16 KB, of which only the first 8 KB is mapped, and it does not work in this emulator yet | 16,384 | `0760922059ccba204ca9b80c47d82171` | `a3045039d4d5a50fb9e7bdb3355e9a7173f2f0f2` |

**Where they came from:** for the four Tandberg/Tiki images, **source not recorded** (checked this
README, `TODO.md`, the comments beside the byte arrays this package held until the ROM bytes were
taken out of the source code, the old machine's copy, and the git history, which goes back only to
a 2021 folder rename). For the HD monitor that comment pointed to
<https://archive.sundby.com/files/tiki-100/tikihd/>; that folder was not opened to confirm the file.
Licence of all of them: not known.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.Tiki100.html) for the full surface area exposed by this NuGet package.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.Tiki100
```

## Usage

```csharp
using RetroCore.Machines.Tiki100;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.Tiki100/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.Tiki100/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.Tiki100/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
