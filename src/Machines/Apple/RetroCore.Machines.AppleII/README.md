# RetroCore.Machines.AppleII

Minimal Apple II machine package — validator for the `CPU.MOS6502` NuGet port.

See [`src/docs/README.md`](src/docs/README.md) for usage, memory map, and port status.

## Build

From this folder:

```
dotnet build RetroCore.Machines.AppleII.sln
```

## Test

```
dotnet test RetroCore.Machines.AppleII.sln
```

## ROMs

The user supplies every ROM; none is in the repository. All variants read the `AppleII/ROMs`
folder under the RetroCore machines folder. A slot can be pointed at a file with
`--rom:<slot>=PATH` (also `--rom=PATH`, `--monitor-rom=`, `--system-rom=`). No checksum is checked;
the machine goes by name and size. Checksums below are of the user's files, measured 2026-11-16.

Most of the files are on the Asimov Apple II archive,
<https://mirrors.apple2.org.za/ftp.apple.asimov.net/emulators/rom_images/>: `apple.rom` and
`apple2o.rom` as loose files, `APPLE2E.ROM` inside `apple_iie_rom.zip`, and the chip files inside
`Apple II ROMs.zip`. The file list with SHA-1 and CRC32 in `docs/ROMS.md` of
<https://github.com/twistdroach/cortland> names these same files from that archive and gives the
same checksums. Licence of every Apple ROM: **not known** (Apple's copyright).

| Slot | Variant | File | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|---|
| `system` | Apple ][ | `apple2o.rom` (Integer BASIC + Monitor) | 12,288 | `2a68f049d44e326574b95c0ec638c1ca` | `78008be557f643e956a106121bcc182c0fb9ea6d` | Asimov, loose file `apple2o.rom` |
| `system` | Apple ][+ | `apple.rom` (Applesoft + Autostart Monitor) | 12,288 | `5be2fd85a99905d57785390b8b6c4ed6` | `8c5ca0c39005dfb0898af2c0992f797cc77530c0` | Asimov, loose file `apple.rom` |
| `system` | //e and Enhanced //e | `APPLE2E.ROM` (the Enhanced //e ROM, 65C02) | 32,768 | `003a780b461c96ae3e72861ed0f4d3d9` | `d756eba578a6c5a4807510dfee30ee585c63755e` | Asimov, `apple_iie_rom.zip` |
| `system` | J-Plus | a J-Plus ROM (`apple2jp.rom`, `a2jp.rom`) | - | - | - | **NOT FOUND** (checked the user's folder and the Asimov listing); the J-Plus falls back to `apple.rom`, the US ][+ ROM |
| `video` | //e, Enhanced //e, ][ / ][+ and clone (as a fallback) | `APPLE2E_VIDEO.ROM` and `3420265A.bin` (the same bytes: character ROM 342-0265-A, with MouseText) | 4,096 | `9123fff3442c0e688cc6816be88dd4ab` | `b2b5d87f52693817fc747df087a4aa1ddcdb1f10` | Asimov, `Apple II ROMs.zip` |
| `video` | ][ / ][+ | `3410036.bin` (uppercase character ROM 341-0036) | 2,048 | - | - | not in the ROMs folder; a copy (CRC32 `64f415c6`) is inside `allroms/ROMS.ZIP` in that folder; Asimov, `Apple II ROMs.zip` |
| `video` | J-Plus | `a2jp.chr`, `3410070.bin` (Katakana character ROM) | - | - | - | **NOT FOUND** (checked the user's folder and the Asimov listing) |
| `video` | //e | `342-0133.bin` (the unenhanced //e character ROM) | - | - | - | **NOT FOUND**; the //e uses 342-0265-A instead |
| Disk II boot PROM (P5), not a slot | all | `3410027A.bin` (341-0027) | 256 | `2020aa1413ff77fe29353f3ee72dc295` | `d4181c9f046aafc3fb326b381baac809d9e38d16` | Asimov, `Apple II ROMs.zip` (CRC32 `ce7144f6`); where this copy was downloaded is not recorded |
| Disk II sequencer PROM (P6), not a slot | all | `3410028A.bin` (341-0028) | 256 | `c4f38c35eae48ec5416f7c8d670aa068` | `9a6fa10cd238772d3a64cf80288d6d364b9bb46f` | Asimov, `Apple II ROMs.zip` (listed by Cortland as `3420028A.bin`, CRC32 `9796a238`); `DiskIISequencer.cs` names Christer Ericson's P6 dump on retro.co.za, which could not be opened to compare |

Notes:

- The //e (not enhanced) also gets the Enhanced //e ROM: no unenhanced ROM is under a name the
  slot accepts. `allroms/apple_2e_unenhanced_rom.zip` in the folder holds one (`apple2eu.rom`).
- The Disk II PROMs are looked for under `3410027A.bin`, `341-0027A.bin`, `341-0027.bin`,
  `3410027.bin`, `DISK2.ROM`, `disk2.rom`, `diskii.rom` (P5) and `3410028A.bin`, `341-0028A.bin`,
  `341-0028.bin`, `3410028.bin` (P6), 256 bytes each.
- `allroms/ROMS.ZIP` holds a second `3410027A.BIN` that is a scrambled read of the chip (its
  `ROMS.ZIP.TXT` says so) and a `3420028A.BIN` with its bytes in another order. Neither may be
  used in place of the files above.

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.AppleII
```

## Usage

```csharp
using RetroCore.Machines.AppleII;

// Usage examples to be added.
// See the API reference (linked at the top) for the full type surface.
```

<!-- END nuget-template-sections -->

<!-- BEGIN docfx-pages-setup (auto-managed by src/eng/scripts/sync-package-readme-pages-setup.ps1) -->

## Publishing docs to GitHub Pages

This package ships a dormant `.github/workflows/docs.yml` that auto-publishes
the [DocFX](https://dotnet.github.io/docfx/) site to GitHub Pages on every push
to `master`. Once the package lives in its own GitHub repository, run this
one-time setup (requires `gh auth login`):

```bash
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.AppleII/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.AppleII/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.AppleII/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

Game I/O: one controller port, `gameport` (a joystick on PDL0 and PDL1, 0 to 150K ohms each, and three buttons), through the shared controller code. Any access to $C070-$C07F fires the four timers of the shared NE558 (`Ne558QuadTimer`), each running R x 0.022 uF counted in CPU cycles (Apple IIe Technical Reference Manual, pages 41-42 and 190); PDL2 and PDL3 have nothing connected and stay 1 once fired. See `src/docs/architecture/controller-input-design.md`.

`machine.screen.text` prints the 40 x 24 text page (page 1 or 2, as shown).

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\AppleII\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\AppleII\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../docs/OS-Test-Reports.md).
