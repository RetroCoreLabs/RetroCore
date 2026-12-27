# RetroCore.Chips.Sun

📖 **[Read the full API docs on GitHub Pages](https://retrocorelabs.github.io/RetroCore.Chips.Sun/)** — auto-generated from the package XML docs by the workflow in `.github/workflows/docs.yml` (lights up after the package moves to its own GitHub repo and Pages is enabled).

Sun-vendor ASICs and Sun-specific glue chips for the Sun-2, Sun-3,
Sun-4c, and Sun-4m workstation families. Everything Sun-shaped that
isn't a stock NCR / AMD / Mostek part lives here, plus the Sun-side
wrappers that bolt those generic chips onto a Sun bus.

## What's in the package

### Memory management & DMA

| Class              | File                  | Family   | Role                                                  |
|--------------------|-----------------------|----------|-------------------------------------------------------|
| `Sun2MMU`          | `src/Sun2MMU.cs`      | Sun-2    | Segment + page-map MMU.                               |
| `Sun3MMU`          | `src/Sun3MMU.cs`      | Sun-3    | Segment + page-map MMU.                               |
| `Sun4cMMU`         | `src/Sun4cMMU.cs`     | Sun-4c   | 3-level page-mapped MMU (SPARC v7 + external).        |
| `Srmmu`            | `src/Srmmu.cs`        | Sun-4m   | SPARC Reference MMU (3-level walk, 36-bit PA).        |
| `Sun4mIommu`       | `src/Sun4mIommu.cs`   | Sun-4m   | SBus IOMMU between DMA masters and RAM.               |

### Interrupt / timing / glue

| Class                       | Family   | Role                                          |
|-----------------------------|----------|-----------------------------------------------|
| `Sun4cInterruptRegister`    | Sun-4c   | IPL aggregator.                               |
| `Sun4cCounterTimer`         | Sun-4c   | System + per-CPU counter/timer.               |
| `Sun4cSystemEnable`         | Sun-4c   | System-enable bits (NOTBOOT, SDVMA, …).       |
| `Sun4cAuxIO`                | Sun-4c   | Front-panel / LED / floppy aux.               |
| `SlavioIntCtl`              | Sun-4m   | LSI L64804 interrupt controller.              |
| `SlavioTimer`               | Sun-4m   | LSI L64804 timer block.                       |
| `SlavioMisc`                | Sun-4m   | LSI L64804 misc / sysctrl / front panel.      |
| `Sun4mFwCfg`                | Sun-4m   | fw_cfg adapter (PA `0xD0000_0510`).      |
| `Sun4mNvramLayout`          | Sun-4m   | CHRP partition + IDPROM + env-var layout.     |
| `Sun4mBus/*BusAdapter`      | Sun-4m   | `MmioRegisterAdapter` wrappers for each chip. |

### Storage / Network / I/O

| Class                | Role                                                 |
|----------------------|------------------------------------------------------|
| `SunEspBoard`        | NCR 53C90 + DMA gate; block-device controller `scsi0` (`IStorageCallbackReceiver`). |
| `SunLance`           | AMD Am7990 + Sun DMA wrapper.                        |
| `SunOBIE`            | OBIO Ethernet for older Suns (Multibus).             |
| `EthernetE3C400`     | 3Com E3C400 Multibus Ethernet (Sun-2).               |
| `Sun2SCSI*`          | Sun-2 Multibus SCSI controller + board.              |
| `Sun3SIBoard`        | Sun-3 SI (SCSI interface) board.                     |
| `SunKeyboardMapper`  | Host PC keyboard → Sun Type-4 / Type-5 scan codes.   |
| `SunSerialMouse`     | Sun three-byte serial mouse.                         |

### Display

| Class            | Family                | Resolution / Depth                |
|------------------|-----------------------|-----------------------------------|
| `SunBwTwo`       | Sun-2/3/3x/4 mono     | 1152×900 × 1 bpp                  |
| `SunCgTwoBoard`  | Sun-2 colour          | 1152×900 × 8 bpp (Multibus)       |
| `SunCgThree`     | Sun-3 colour          | 1024×768 × 8 bpp (cgthree FCode)  |
| `SunCgFour`      | Sun-3 colour + overlay| 1152×900 × 8 bpp + mono overlay   |
| `SunCgSix`       | Sun-4c colour (GX)    | 1152×900 × 8 bpp + accel          |

### Helpers

| Helper              | Role                                                |
|---------------------|-----------------------------------------------------|
| `SunIdpromBlob`     | Format the 32-byte Sun IDPROM blob (used by Mostek).|

## ROM data

The package loads no ROM file: `BytewideEprom` holds whatever image the machine hands it, and
`SunIdpromBlob` builds the 32-byte ID PROM in code. The one piece of ROM data in the source is the
48-byte identification FCode of the DBRI audio chip in `SunDbri.cs`, typed in from the AT&T T5900FC
data sheet (pages 17 and 53); `Nuget/BUGS.md` records it as Brent Baccala's transcription
(`dbrispec.pdf`) with the FCode checksum 0x09EA. Licence: not known. The boot PROMs are described
in the Sun machine READMEs.

## Consumers

- `RetroCore.Machines.Sun2`
- `RetroCore.Machines.Sun3`
- `RetroCore.Machines.Sun4c`
- `RetroCore.Machines.Sun4m`

## Status

Bulk of the silicon is ported and unit-tested. Outstanding
boot-blocking work is enumerated in [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Chips/RetroCore.Chips.Sun/TODO.md):

- **S2** — NVRAM CHRP partition checksum (Sun4m active).
- **S3** — NVRAM default `boot-device` entry.
- **S4** — Bt458 CMAP fast-path cache (perf, not boot-blocking).

Plus the standing chip-metadata decoration audit (`SupportedVideoModes`,
`CrystalHz`, `RecordFrameRendered`, `[ChipRegisterMap]` per the
`retrocore-chip-cli-decoration` skill) — also tracked in `TODO.md`.

## Standards

- No LINQ / `foreach` / closures on hot paths.
- Chip metadata follows the `retrocore-chip-cli-decoration` skill.
- VRAM-shadow rule: when a memory-mapped framebuffer shares address
  space with RAM, the RAM region MUST use `useFastPath:false`.
- Reference emulators (see `docs/sun-reference-emulators.md`)
  — see that document for the Sun-4m and Sun-4c references.

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Chips.Sun
```

## Usage

```csharp
using RetroCore.Chips.Sun;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Chips.Sun/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Chips.Sun/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Chips.Sun/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->
