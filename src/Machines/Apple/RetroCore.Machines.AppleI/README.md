# RetroCore.Machines.AppleI

Apple I (1976) machine package. See [src/docs/README.md](src/docs/README.md).

## Build + test

```
dotnet build RetroCore.Machines.AppleI.sln
dotnet test  RetroCore.Machines.AppleI.sln
```

## Run

```
..\Apps\GraphicsMachineRunner\bin\Debug\net9.0\graphicsmachinerun.exe ^
  --dll src\bin\Debug\net9.0\RetroCore.Machines.AppleI.dll
```

## ROMs

**No ROM is built in.** The machine needs one 8 KB ROM file, loaded at `$E000-$FFFF`: Integer
BASIC at `$E000`, the Krusader assembler/monitor at `$F000`, and WozMon at `$FF00` (the reset
vector). Put it in `<data folder>/Machines/AppleI/ROMs` as `apple1.rom` (see slot `system` below).
Without it the machine does not start and the program says which file is missing.

The image this package was written and tested with (until the ROM bytes were taken out of the
source code it was a byte array in this package):

- Size 8,192 bytes, MD5 `e9f588cb81aa771b6fa3feb70653e392`, SHA-1
  `86e8eb7bc6598ca05a111defc3ee59eb839cd567`. The Integer BASIC part (4,096 bytes
  at `$E000`) has MD5 `2e1caf028cbfca8f3fbecc9098f058e9`, SHA-1
  `3ab34d5bcd79b44c42efe20f85b100b23ecfa5c2`.
- Where it came from: `CHANGELOG.md` says the bytes were copied unchanged from the old
  (pre-NuGet) Apple I machine (`Emulated.Machines/Apple/Apple_I/ROMChips/AppleBasic.cs`, first
  committed 2022-11-12, commit `3d4fa6602`). That machine's code cites
  <https://github.com/GrantMeStrength/Rust6502> (`main.rs`), which holds an array with the same
  comment and the same first bytes; only the first bytes were compared. That repository states
  no licence and does not say where its ROM came from. The Integer BASIC part is byte for byte the
  `roms/basic.h` of <https://github.com/jscrane/Apple1>. **This exact Krusader version was not
  found anywhere** (searched by name, by SHA-1 and by its first bytes on GitHub); it differs from
  the Krusader images in jscrane/Apple1 and whscullin/apple1js.
- Licence: not known (Integer BASIC and WozMon are Apple's; Krusader is Ken Wessen's, and its
  terms are not clear).

**Slot `system`** (required): an 8 KB file named `apple1.rom`, `appleI.rom`, `applei.rom` or
`apple1.bin`, in `<data folder>/Machines/AppleI/ROMs` (the data folder is the user's RetroCore
folder, `Documents\RetroCore` on Windows unless it was moved). Only the size is checked, not a
checksum, so another 8 KB Apple I ROM set loads too. The user supplies the file.

**Slot `cassette`** (optional): the 256-byte program of the Apple-1 Cassette Interface, named
`aci.rom` or `apple1aci.rom`, in the same folder. Without it the machine runs, but cannot use tapes,
and the program says so when a tape goes in.

## Cassette

The cassette interface card answers at `$C000-$C1FF`; its program starts with `C100R`. Tapes are
recorded sound, `.wav`, in storage slot `tape`:

- A file with something on it is played from its start as soon as it goes in, so start the read first,
  or take the tape out and put it in again.
- A name that does not exist, or an empty file, is a blank tape. What the machine records is written
  to the file one second after the last sound, and when the tape is taken out.
- A tape with something on it is never recorded over.

## License

MIT License.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.AppleI
```

## Usage

```csharp
using RetroCore.Machines.AppleI;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.AppleI/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.AppleI/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.AppleI/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
