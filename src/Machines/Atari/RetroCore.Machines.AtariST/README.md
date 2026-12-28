# RetroCore.Machines.AtariST

Atari ST family emulation (520ST / 1040ST / Mega ST 2 / Mega ST 4) — MC68000 @ 8 MHz, 512 KB / 1 MB / 2 MB / 4 MB RAM, TOS 1.x or 2.x / EmuTOS ROM, Shifter video (320×200×16 / 640×200×4 / 640×400×2), YM2149 PSG, MC68901 MFP, two MC6850 ACIAs (keyboard + MIDI), WD1772 floppy + custom DMA, IKBD keyboard / mouse / joystick controller. Built on the canonical SystemBus + MachineBuilder.

It boots EmuTOS (the free GPL TOS) straight to the GEM desktop at real-time 50 fps, with working mouse, joystick, keyboard, sound, floppy (drive A:) and ACSI hard disk.

See the [API reference](https://retrocorelabs.github.io/RetroCore/api/RetroCore.Machines.AtariST.html) for the full surface area exposed by this NuGet package.

## Hardware emulated

| Component | Part | Notes |
|---|---|---|
| CPU | MC68000 @ 8 MHz | via `RetroCore.CPU.MC68K` |
| Video | Shifter | 3 modes selected by `$FF8260`: Low 320×200×16, Medium 640×200×4, High 640×400 mono; runtime switchable; per-mode pixel-aspect scaling; drawn along with the beam at 50, 60 or 71 Hz (`$FF820A`), video address counter at `$FF8205/07/09`. The borders are not shown |
| Sound | YM2149 PSG | 3 tone channels + noise + hardware envelope; resistor-divider 3-voice mix, DC-blocking + asymmetric STF output filters, 250 kHz oversampled then anti-alias decimated |
| Timers / IRQ | MC68901 MFP | timers, GPIP, vectored interrupts |
| Serial | 2 × MC6850 ACIA | keyboard (IKBD, 7812.5 baud) + MIDI (31250 baud), RS = A1 board decode |
| Keyboard/mouse/joystick | IKBD (HD6301) | scancode keyboard, relative mouse, two digital joystick ports (every joystick mode of the ikbd protocol document) |
| Floppy | WD1772 + custom DMA | drive A: (PSG port-A drive-select), `/INTRQ` → MFP GPIP5 |
| Hard disk | ACSI (DMA) | EmuTOS mounts the partition as drive C: |
| MMU / glue | ST memory-config gate array | `$FF8001` RAM sizing, $FF82xx Shifter, $FF8800 PSG |

## Features / status

- **Boots to the GEM desktop** — EmuTOS (default) diskless, and original TOS 2.06 from a mounted floppy.
- **All three display modes** + runtime resolution switching (GEM "change resolution").
- **Mouse + joystick + keyboard** through the IKBD.
- **Sound** — full YM2149 synthesis, aligned to the Hatari reference (no measured GPL data copied).
- **Floppy drive A:** detection + boot, and **ACSI hard disk** (drive C:).
  A host puts `HardDisks/sdcard-acsi.img` (or the first `.img` there) in at power-on. What a program saves stays in the file.
  When another machine or program is writing to the file, drive C: is write-protected and the Storage window says so.
- **Floppy images:** `.st`, `.img`, `.msa` (unpacked with RetroIO's `MsaImage`) and `.stx`. What a program
  writes goes into the file at once; the first write to an `.msa` file stores its tracks unpacked, so the
  file grows. A file marked read-only is a write-protected
  disk. An `.stx` disk cannot be written: the drive reports an error.
- **Real-time 50 fps** (PAL field rate); the emulator is several × faster than real-time unthrottled.
- **Mega ST (`megast`)** — the ST plus the **BLiTTER** block-transfer coprocessor
  (`$FF8A00-$FF8A3D`): full HOP/LOP/halftone/skew/FXSR/NFSR/endmask block copy
  ported from the Hatari reference, decoded on the bus (so TOS detects it) and
  wired to MFP GPIP3 (GPU-done) — **plus the RP5C15 real-time clock**
  (`$FFFC21-$FFFC3F`), which EmuTOS reads at boot to set the GEMDOS date/time.
  2 MB default.
- Capability interfaces: `IGraphicsMachine`, `IInputMachine`, `IPointerInputMachine`, `IAudioMachine`, `IConfigurableMachine`.
- **Printer port** (2026-11-18): a Centronics printer on the ST and Mega ST, data on YM2149
  port B, strobe on port A bit 5, the printer's busy line on MFP GPIP0; port `parallel` on the
  Printers tab.

## Running

From a host that loads this assembly (e.g. `retrocore-cli`):

```
machine.start atarist                         # boots EmuTOS in 640×400 mono
machine.start megast                          # Mega ST (2 MB) with the BLiTTER fitted
machine.start atarist --args "--monitor=color"  # 320×200×16 colour desktop
machine.start atarist --args "--rom=tos"        # original Atari TOS instead of EmuTOS
machine.mount floppy0 <path>.st               # mount a floppy on drive A:
machine.mount acsi0   <path>.img              # mount an ACSI hard disk (drive C:)
display.info                                  # resolution, colours, refresh + measured FPS
```

Media lives under `%MyDocuments%\RetroCore\Machines\AtariST\` (`ROMs\`, `Media\Disks\`,
`HardDisks\`). The `start-atarist.bat` helper auto-mounts a floppy + ACSI image and launches the SDL2 host.

## ROM / OS firmware

The Atari ST needs an operating-system ROM (TOS) to boot. The machine loads it
from its media folder —
`%MyDocuments%\RetroCore\Machines\AtariST\ROMs\`. Image size selects the layout
automatically:

- **256 KB** image → TOS 2.x layout, mapped at `$E00000` (reset PC `$E00030`).
- **192 KB** image → TOS 1.x layout, mapped at `$FC0000`.

### What is EmuTOS?

**EmuTOS** is a free, open-source operating system for Atari ST-compatible
computers and emulators. It is a from-scratch, GPL-licensed reimplementation of
the Atari TOS ROM — providing the BIOS, the XBIOS, GEMDOS (the disk/file/process
layer), the VDI (the graphics primitives), and the AES + EmuDesk desktop — so it
boots straight to a usable GEM desktop just like the original Atari TOS, but
without any of Atari's copyrighted code. It supports the whole Atari hardware
line (ST, STe, Mega ST/STe, TT, Falcon) as well as several emulators and clone
machines, runs the great majority of GEM software, and is actively maintained.

Because EmuTOS is built entirely from clean-room, GPL-v2 sources it is **legally
redistributable** — unlike Atari's original copyrighted TOS ROMs. That is why
this package can ship it as a ready-to-boot default ROM.

The EmuTOS project home, downloads, documentation, and source are at:

- Homepage: <https://emutos.sourceforge.io/>
- Releases (prebuilt ROM images): <https://sourceforge.net/projects/emutos/files/emutos/>
- Source repository: <https://github.com/emutos/emutos>

### EmuTOS is the default ROM (free, redistributable)

Atari's original TOS ROMs are copyrighted and are **not** distributed with this
package. The default ROM is therefore **EmuTOS** (described above) — a free,
open-source, GPL-licensed single-user single-tasking OS that is binary-compatible
with the Atari ST/STe/TT/Falcon and runs GEM. Because EmuTOS is GPL-licensed it
is **legally redistributable** (no copyright restriction, unlike Atari TOS). It is
not in this repository, though: no EmuTOS image has ever been committed, so you
download it yourself (see below) and put it in the `ROMs` folder.

Once an EmuTOS image is in the `ROMs` folder, `machine.start atarist` boots it: the machine resolves the
ROM image in this priority order, falling back to the next when a file is
absent so it always boots whatever you have on disk —

1. EmuTOS: `emutos.img`, `etos256us.img`, `etos256uk.img`, `etos256.img`
2. Original Atari TOS: `tos.img`, `tos206.img`, `tos.rom`, `tos206.rom`

To boot an **original Atari TOS** image instead, drop it in the `ROMs` folder
under one of the `tos*` names above and start with the `--rom=tos` switch:

```
machine.start atarist --args "--rom=tos"
```

`--rom=emutos` (the default) selects EmuTOS explicitly. The switch re-resolves,
reinstalls, and resets the machine when the family changes. Combine with the
monitor switch, e.g. `--args "--rom=tos --monitor=color"`. Run `machine.info
atarist` to see every `--args` knob.

- Homepage: <https://emutos.sourceforge.io/>
- Source (a behaviour oracle for GEM / VDI / desktop internals): <https://github.com/emutos/emutos>
- Releases: <https://sourceforge.net/projects/emutos/files/emutos/>

Use the **256 KB** English build (`etos256us.img` / `etos256uk.img`) to match the
`$E00000` TOS 2.x layout above — keep it under one of the EmuTOS names in the
`ROMs` folder. See `docs/emutos-1.4-evaluation.md` for the exact variant,
download steps, licensing notes, and boot-test results.

### Which TOS for which model

Each Atari model normally pairs with a matching TOS version (TOS 1.x → ST/Mega ST,
2.06 → STE/Mega STE, 3.x → TT030, 4.x → Falcon); EmuTOS works on all of them. For
a rundown of the TOS versions and how they map to the ST/STE/Mega hardware (and
how TOS is changed/flashed on real machines), see:

- Atari Wiki — Changing the TOS of an Atari (STF/STE/Mega):
  <https://www.atari-wiki.com/index.php?title=Changing_the_TOS_of_an_Atari_(STF/STE/Mega)>

### The ROM files and where they came from

No ROM image is in this repository, EmuTOS included: no image file has ever been committed. The user puts the file in the `AtariST/ROMs` folder under the
RetroCore machines folder (slot `os`, or `--rom:os=PATH`). The machine finds it by name and size
(256 KB or 192 KB); it checks no checksum. The keyboard controller (HD6301) runs no ROM: it is
modelled at the level of its commands.

| ROM | File | Size | MD5 | SHA-1 | Where it came from | Licence |
|---|---|---|---|---|---|---|
| EmuTOS 1.4, 256 KB, English (UK, PAL) | `emutos.img` (a copy of `etos256uk.img`) | 262,144 | `bbed709ea0828284ab1e9d8b23c89a53` | `b9dba5346cdd237fe4ba8d89d04bc4d82e4eec72` | `emutos-256k-1.4.zip` from <https://downloads.sourceforge.net/project/emutos/emutos/1.4/emutos-256k-1.4.zip> (recorded in `docs/emutos-1.4-evaluation.md`) | GPL version 2 (`doc/license.txt` in the zip) |
| EmuTOS 1.4, 256 KB, US (NTSC) | `emutos-us.img` (a copy of `etos256us.img`); only used under one of the slot's names, e.g. `etos256us.img` | 262,144 | `c99f94cf706047e3e4966aad3fa0f434` | `2e0a0160d14e5340913b330aa7fe817adcf62365` | the same zip | GPL version 2 |
| Atari TOS 2.06 (UK) | `tos.img` | 262,144 | `e690bec90d902024beed549d22150755` | `2400ea95f547d6ea754a99d05d8530c03f8b28e3` | source not recorded (checked this README, `TODO.md`, `docs/` and the code comments) | not known; Atari's copyright, so it is never shipped |

The checksums are of the files in the RetroCore machines folder, measured 2026-11-16; they were
not compared with the files inside the upstream zip.

## Where to find software (disk images)

Disk images go under `%MyDocuments%\RetroCore\Machines\AtariST\Media\Disks\` and
are mounted on drive A: (see **Running** above). Use plain `.st` / `.msa` images
for normal/unprotected software; copy-protected commercial games may need a PASTI
`.stx` dump (not yet supported by this package — `.st`/`.img`/`.msa`-raw only).

| Site | Description | URL |
|---|---|---|
| Planet Emulation | Largest online archive of Atari ST disk images. Free, no registration required. Recommended first stop. | <https://planetemu.net> |
| Atarimania | Comprehensive ST/TT/Falcon games database with many PASTI (`.stx`) dumps for copy-protected titles. | <https://atarimania.com> |
| DopeROMs | Over 6,000 Atari ST disk images available for download. | <https://doperoms.org> |
| Internet Archive | Preserved flux/SCP dumps from real original disks. Great for rare or historically accurate images. | <https://archive.org> |
| Atari Legend | Huge games database with info and emulator compatibility notes. No direct downloads but useful for research. | <https://atarilegend.com> |
| Atari-Forum | Active community forum with dedicated threads listing where to find menu disks and game images. | <https://atari-forum.com> |

Respect copyright: download only software you are legally entitled to (public-domain,
freeware, abandonware where permitted, or images of disks you own).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.AtariST
```

## Usage

```csharp
using RetroCore.Machines.AtariST;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.AtariST/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.AtariST/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.AtariST/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Controller ports

Joysticks: controller ports `joystick0` (the mouse socket) and `joystick1`, through the shared controller code. Pad 1 and the numeric keypad go to `joystick1` by default, because the IKBD reports joystick 1 after a reset and reads port 0 as the mouse until a program sends a joystick command; until then joystick 1's fire button is the right mouse button (Atari ikbd protocol document, section 8). See `src/docs/architecture/controller-input-design.md`.

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\AtariST\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\AtariST\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
