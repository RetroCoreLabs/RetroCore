# RetroCore.Commands.BuiltIn

Optional starter command modules for the RetroCoreLabs CLI framework: help,
exit, echo, version, script management, diagnostics. Consumers can reference
this package for a working baseline CLI without writing any modules
themselves, or skip it and ship their own.

## License

MIT — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Commands.BuiltIn
```

## Machine speed

`machine.speed` works in every host whose run control also offers `IMachineSpeedControl`
(the desktop app and retrocore-cli both do):

- `machine.speed`: show the setting, the rated clock and the clock it gives, in MHz.
- `machine.speed 150` or `machine.speed 150%`: 150 % of the rated clock (10-1000).
- `machine.speed normal`: back to 100 %.
- `machine.speed full`: as fast as the host can.

## Files on disk images

`disk.*` puts files onto and takes them off disk image files, in both hosts and with or without
a machine: a floppy image, or a FAT partition of a PC hard-disk image with an MBR partition
table (package `RetroCore.Media.DiskFiles`, on RetroIO's FAT code).

- `disk.parts <image>`: the partition table.
- `disk.dir <image> [folder]`, `disk.get <image> <path> <host file>`: read.
- `disk.put <image> <host file> [target]`, `disk.del <image> <path>`, `disk.mkdir <image> <path>`:
  change. Refused when the disk is full (nothing is written), the partition is not FAT, or the
  image is in use: open in another program, or mounted in the attached machine.
- `--part=0..3` picks the partition by its place in the table; without it, the first FAT one.
- `disk.convert <image> <new file> [--chs=c/h/s]`: a hard disk from raw (`.img`, `.hdd`) to fixed
  VHD (`.vhd`), or a fixed VHD back to raw, chosen by what the file holds. Always a new file; the
  source is not changed and an existing file is not overwritten. For raw to VHD the disk shape is
  read from the partition table or boot sector, or given with `--chs`.

A fixed VHD works with every `disk.*` command: it is found by the 512-byte footer at its end (not
by its name), and the commands see only the disk bytes before it, so the footer is never changed.

In a startup script (.ini): `disk.put path/to/data.img path/to/file.txt \FOLDER --part=0`
before the disk is mounted, or `disk.convert path/to/hd.img path/to/hd.vhd` to make a VHD copy.

## Usage

```csharp
using RetroCore.Commands.BuiltIn;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Commands.BuiltIn/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Commands.BuiltIn/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Commands.BuiltIn/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

`machine.controller.setup [PORT [SETTINGS]]` shows or changes a controller port (where its input comes from, what moves the stick, which pad button is which fire button, the keyboard keys) and `machine.controller.keyboard on|off` turns the keyboard joystick on or off. Both are `.ini` lines. See `src/docs/architecture/controller-input-design.md`.

`machine.controller.ports` lists the machine's ports, their settings and what each sees now. The `controller.*` commands list the pads (`controller.pads`) and drive virtual pads: `controller.virtual.plug`, `.unplug`, `.press`, `.release`, `.stick`, `.trigger`, `.state` (`help controller.virtual.press` and so on). `machine.cartridge.press [BUTTON]` presses a button on the inserted cartridge, such as Freeze on a C64 Action Replay, or lists its buttons. `machine.screen.text` prints the screen as text on a machine that can read it back (C64, C128, ZX Spectrum, Dragon 32 and 64, CoCo 1 and 2, Apple II, BBC Micro in MODE 7). All of them run through MCP's `cli_run` tool.
