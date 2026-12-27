# RetroCore.Machines.MacIIci

Macintosh IIci emulator (MC68030 @ 25 MHz + 68882 FPU, RBV video,
NCR5380 SCSI, ASC sound, IWM floppy, ADB Modem).

## 📖 Where to start

| Document | What it is |
|----------|------------|
| [`DOCS/MacIIci_BIOS_POST_BootFlow.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/DOCS/MacIIci_BIOS_POST_BootFlow.md) | **Read first** — comprehensive boot/POST flow with mermaid diagrams, the banked memory map, the machine-classifier flow, the VIA1 per-pin bit tables, the CPU-ID + monitor-type tables, and a key-ROM-symbol index (matches the Ghidra database). |
| [`TODO.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/TODO.md) | Status fence + next-session task list. |
| [`DOCS/BIOS_POST_Walkthrough.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/DOCS/BIOS_POST_Walkthrough.md) | Earlier BIOS POST walkthrough with mermaid flowcharts, Phases 1-6, hardware memory map, and a 35-landmark master table. |
| [`DOCS/HANDOFF.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/DOCS/HANDOFF.md) | Historical session handoff (predates the banked-RAM fix; see the boot-flow doc for current state). |

## Boot status

**The IIci boots System 7 and runs the Mac OS to the "Welcome to Macintosh"
startup screen** (with the real ADB firmware + a bootable disk attached — see
[Running the IIci](#running-the-iici-live) below). The full chain works:

```
POST (no corruption) → machine classifier → MMU init → InitADB (ADB firmware) →
SCSI boot-device scan → floppy GCR read (.Sony driver) → System 7 loads →
Mac OS runs (desktop + menu bar) → "Welcome to Macintosh."
```

Key fixes that unblocked this (in order): the banked-RAM layout (video aperture
vs system kept apart by the 68030 page table); the SWIM1 Sony disk-register
decode + 800K GCR data-field (`MacGcrCodec`); the **ADB Manager init** (`InitADB`,
the `ROM+0xA8E6` wait loop) which needs the real **342S0440-B PIC firmware** to
complete the VIA1 CB1/CB2 shift handshake (the HLE modem never does); and the
**68882 `FSAVE` predecrement** fix (it was writing the FPU IDLE frame upward over
the caller's stack, corrupting a return address → an `RTS` to null → a "bad
F-Line" bomb).

**Boot patches are DISABLED** per the project-wide hard rule in
`feedback_no_rom_bypass_hacks`: no boot patches, no ROM bypass hacks. Hardware
emulation satisfies POST and the OS load naturally.

## Running the IIci (live)

The IIci runs in `retrocore-cli`. Three things are needed: the ROM, the proprietary
**342S0440-B ADB-modem firmware**, and a bootable disk.

1. **ADB firmware (required to boot past `InitADB`).** The `342S0440-B` PIC
   firmware is Apple-copyright and is **NOT bundled**. Place `342s0440-b.bin`
   **next to the ROM** (the machine's `Roms` media folder, or any of `Roms/`,
   `Firmware/`, `Adb/` beside it). `TryLoadRomFromDirectory` auto-detects it and
   swaps the HLE ADB modem for the real PIC firmware in place. Without it the boot
   parks forever in `InitADB` (`ROM+0xA8E6`) on a blank gray screen.

2. **Start paused, mount the disk, then run** — so the media is present before
   the boot-device scan (`machine.create` attaches paused; `machine.run` releases
   the CPU). The ROM scans **SCSI first, then the floppy**, so a SCSI boot disk
   wins if both are mounted. Use `machine.slots` to see the live slots and mount
   status at any time. Pick ONE of the two recipes below (or mount both).

   ### A) Boot from a floppy (slot `floppy` — SWIM1)

   ```
   machine.create macIIci
   machine.mount floppy "System 7.0 Install 1.img"
   machine.run
   ```

   - **Bare filename, no path:** when the argument is not an existing path it is
     resolved against this machine's **calculated media folder** for the slot —
     `…\RetroCore\Machines\Macintosh\Media\Disks\` for `floppy`. Drop the image
     there and mount it by name (a full absolute path still works too).
   - **Units:** `--unit=0` = internal SuperDrive (default), `--unit=1` = external drive.
   - **Image:** raw `.img` / `.dsk`, 400K / 800K / 1.44M. Must be **bootable** —
     HFS volume with valid boot blocks at logical sector 0 (e.g. a System 7
     install/system floppy). The `.Sony` driver reads it via the SWIM1 GCR path.
   - Because SCSI is scanned first, a floppy boots only after the SCSI scan finds
     no startup disk and times out (~20 s of emulated time).

   ### B) Boot from a SCSI hard disk (slot `scsi` — NCR5380)

   ```
   machine.create macIIci
   machine.mount scsi "macos.img" --unit=0
   machine.run
   ```

   - **Bare filename, no path:** same rule as the floppy slot, but the SCSI slot's
     media folder is `…\RetroCore\Machines\Macintosh\Media\HardDisks\`. Drop the
     image there and mount it by name (a full absolute path still works too).
   - **Units:** `--unit=` is the SCSI **target ID 0–6** (ID 7 is the host adapter,
     reserved). The IIci's internal disk is usually ID 0.
   - **Image:** `.img` / `.hfv`. Mounting always creates a real SCSI target on the
     bus, but to **boot** the disk must be a **bootable Mac SCSI disk** — an Apple
     partition map (block 1) with a driver partition **and** an HFS partition that
     has valid boot blocks. A bare HFS image with no partition map mounts fine but
     will NOT boot (the SCSI Manager reads the partition map first).
   - Add `--readonly` to mount read-only so the guest can't write back to the host
     file.

   (You can also `machine.start macIIci` — which auto-runs — and mount within the
   first ~20 s before the floppy/SCSI scan, but `machine.create → mount → run` is
   cleaner and race-free.)

3. **Mouse + keyboard.** With the CLI overlay **closed**, the host forwards the
   mouse to the emulated **ADB mouse** (`IPointerInputMachine` →
   `ADBBus.SetMouseDelta`): move to drive the cursor, left-click = button 1.
   Keyboard goes to the ADB keyboard the same way. (The host does not yet
   capture/hide the pointer, so the host cursor stays visible and motion stops at
   the window edge — a relative-capture mode is a planned refinement.)

### Auto-run startup script (`startup-macIIci.cli`)

To boot in one step instead of typing the recipe every time, put a CLI script in
the machine home, named after the machine id, and the host runs it automatically
right after `machine.create` (the desktop app runs the same file when the machine
starts):

```
…\RetroCore\Machines\Macintosh\startup-macIIci.cli
```

The script is ONE PER MACHINE: the Macintosh folder also serves the 128K, 512K,
Plus and SE, and each has its own (`startup-mac128.cli`, `startup-mac512.cli`,
`startup-macclassic.cli`, `startup-macse.cli`). A shared file put a System 7 floppy
into a 512K, whose ROM cannot read it. Each line is a normal CLI command. A
complete floppy **and** hard-disk boot — with bare filenames resolved against the
media folders described above — is just:

```
machine.mount floppy "System 7.0 Install 1.img"
machine.mount scsi "MacDisk.img"
machine.run
```

The host prints `Running startup script: …\startup-macIIci.cli` and each mount result. You
can also point at an explicit script with `--script <path>` on the `retrocore-cli`
command line. (The ROM and `342s0440-b.bin` firmware still live under
`…\Machines\Macintosh\Roms\` as in step 1; only disk images go under `Media\`.)

## Configuration — CPU model ID & monitor

The machine is configured through `MacIIciMachineConfig` (or at runtime before boot,
or from the `retrocore-cli` command line). Two strongly-typed enums select the VIA1
Port A model-ID strap and the built-in-video monitor; every value is cited against
MAME 0.244 and the Apple "Guide to Macintosh Family Hardware". Full tables and the
per-pin bit layout are in
[`DOCS/MacIIci_BIOS_POST_BootFlow.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/DOCS/MacIIci_BIOS_POST_BootFlow.md) §4–§5b.

```csharp
using RetroCore.Machines.MacIIci;

var cfg = new MacIIciMachineConfig
{
    RamBytes    = 8u * 1024u * 1024u,
    ModelId     = MacModelId.MacIIci,      // VIA1 Port A strap (0xC7)
    MonitorType = MacMonitorType.Rgb13,    // 13" RGB, 640x480 (default)
};
var machine = new MacIIciMachine(cfg);

// …or change them at runtime before the CPU runs:
machine.SetModel(MacModelId.MacIIfx);
machine.SetMonitorType(MacMonitorType.Portrait15Mono);
```

**`MacModelId`** (VIA1 Port A strap; the 4-bit CPU.ID is on PA6/PA4/PA2/PA1):

| Model | Strap | Model | Strap |
|-------|-------|-------|-------|
| `MacII` / `MacIIx` | `0x81` | `MacIIfx` | `0xD3` |
| `MacIIcx` / `MacSE30` | `0xC1` | `MacLC` / `MacLCII` / `MacIIvx` | `0xD5` |
| **`MacIIci`** (default) | **`0xC7`** | `MacClassicII` | `0x93` |
| `MacIIciParity` | `0xD7` | `MacColorClassic` | `0x83` |
| `MacIIsi` | `0x97` | `MacTV` | `0x84` |
| `MacLCIII` | `0x80` | `Quadra700`/`900`/`950` | `0xC1`/`0xD1`/`0x91` |

**`MacMonitorType`** (RBV monitor sense → resolution / color):

| Value | Sense | Color | Resolution | Depths |
|-------|-------|-------|------------|--------|
| `Portrait15Mono` | 1 | mono | 640×870 | 1/2/4 bpp |
| `Rgb12` | 2 | RGB | 512×384 | 1/2/4/8 bpp |
| `Rgb13` (default) | 6 | RGB | 640×480 | 1/2/4/8 bpp |

**As a machine option** (the config window of the desktop app, the `config-macIIci.json`
file, or `--monitor=<value>` on any host's command line; `machine.options` lists it with its
help text) — added 2026-11-02:

| `--monitor=` | Monitor | Size | Colour |
|---|---|---|---|
| `13-inch-colour` (default) | Apple High-Resolution RGB 13" | 640 x 480 | 1 to 256 colours |
| `12-inch-colour` | Apple 12" RGB | 512 x 384 | 1 to 256 colours |
| `15-inch-portrait-mono` | Apple Portrait Display 15" | 640 x 870 | 1 to 16 greys |

Changing it resets the machine: the ROM reads the monitor's sense lines once at start-up.
How many colours per pixel is the System's own choice (Monitors control panel), kept in the
Mac's parameter RAM; the chip reports the depth it is rendering in its video mode text
(`display.list`). Tests: `MacIIciMonitorOptionTests`.

**Colour depth at start-up** is not a host option: it is what the Monitors control panel last
chose, kept in the parameter RAM. The ROM keeps the built-in video (pseudo-slot $B) record at
bytes $56-$5D of the 256-byte PRAM: board id `00 1F`, then the depth mode id (`80` = 1 bit,
`81` = 2, `82` = 4, `83` = 8 bits per pixel), then the video resource the ROM picked for the
monitor (`86` for the 13" RGB) and a flags byte (ROM 368CADFE: `ReadSlotPRAM` at ROM+$63D2,
`GetDefVidMode` at ROM+$DE0; Designing Cards and Drivers for the Macintosh Family, 2nd ed.,
pp. 164, 191). A fresh PRAM starts at 1 bit; the ROM resets the PRAM when its validity marks
(`NuMc` at $0C-$0F, `A8` at $10) are missing. Gate `RealRom_BootsFromFloppy_In256Colours_WhenTheParameterRamSaysSo`
writes mode `83` after one boot and boots System 6.0.7 to the Finder at 8 bits per pixel;
screenshot `screenshots/maciici-stock-rom-floppy-finder-256-colours.png`.

**From either program** (`retrocore-cli` or the desktop app `retrocore`, the same start options since 2026-12-04; `MacIIciStartOptions` checks and applies them) — names (case-insensitive) or raw hex/decimal; a wrong value stops the program before it starts:

```text
--machine macIIci --mac-model=MacIIci    --mac-monitor=Rgb13
--machine macIIci --mac-model=0xD3       --mac-monitor=6
--machine macIIci --mac-model=MacIIfx    --mac-monitor=Portrait15Mono
```

**Printer port** (2026-11-18): the modem port (SCC channel A) and the printer port (channel B) can each
be a terminal, a serial printer or offered by the machine's shared serial server (`console.mux`, since
2026-11-18): `--modem-port=terminal|shared|printer` and `--printer-port=terminal|shared|printer`,
also as .ini lines, on the Printers tab and as console ports. The printer to choose is the Apple
ImageWriter II (`machine.print.setup printer-port model=imagewriter2 pdf=on`), the printer Mac software
writes for; it drops CTS (HSKi) while it is deselected.

## Build / Test

```
dotnet build RetroCore.Machines.MacIIci.csproj
dotnet test  tests/RetroCore.Machines.MacIIci.Tests.csproj
```

📋 **[`Tests.md`](https://github.com/RetroCoreLabs/RetroCore/blob/main/src/Machines/Apple/RetroCore.Machines.MacIIci/Tests.md)** documents the full test suite — the boot/POST regression
gates, the sound/ASC chord tests (incl. the WAV capture + reference comparison), the
real-time performance gates, the ADB/input + mouse bring-up diagnostics, and PRAM
persistence — with what each test checks and how to run the `[Explicit]` diagnostics.

Boot regression tests (Release mode, ~2 sec each, 200M instruction budget):

```pwsh
dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_FindFirstNonRomPc" `
    --configuration Release --nologo --logger "console;verbosity=detailed"

dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_CompositeBootProgressLandmarks" `
    --configuration Release --nologo --logger "console;verbosity=detailed"
```

## Real-Time Clock (Apple 343-0042-B)

The IIci uses Apple's **343-0042-B** RTC + 256-byte PRAM chip, driven
bit-serially by VIA1 Port B:

| VIA1 PB | Direction | RTC pin | Notes                                       |
|---------|-----------|---------|---------------------------------------------|
| PB0     | bi-dir    | DATA    | one data bit per CLK pulse                  |
| PB1     | out       | CLK     | rising-edge shifts a bit in/out             |
| PB2     | out       | CE      | **ACTIVE LOW** — chip selected when PB2=0   |

Implementation lives in
`RetroCore.Chips.Apple.RTC.MacRTC` and is wired in
`MacIIciMachine.cs` (search for `_rtc`).

### Host-clock pass-through (default)

`MacRTC.UseHostClock` defaults to **true**. When set, every read of the
seconds register returns the current host wall-clock time, converted
to the Mac epoch (1904-01-01) via the constant
`MacEpochOffsetFromUnix = 2_082_844_800`. This is what a Mac user
almost always wants — boot the IIci and the Finder clock shows the
real date and time of the host machine.

Writes to the seconds register still update the internal deterministic
counter (so the original Mac "set the date" control panel does not
crash), but subsequent reads continue to come from the host clock. The
internal counter is preserved verbatim and resurfaces the moment
`UseHostClock` is toggled back to `false`.

### Deterministic mode (replay / unit tests)

Set `rtc.UseHostClock = false` before the first read to pin the chip
to the legacy behaviour: counter starts at `DefaultSeconds` (= the
Mac-epoch value for roughly 2000-01-01) and advances one tick per CPU
clock pulse. Use this whenever a test needs a stable, reproducible
clock value.

```csharp
MacRTC rtc = new MacRTC();
rtc.UseHostClock = false;   // opt out of the new default
```

The two modes are covered by the `UseHostClock_*` tests in
`src/Chips/RetroCore.Chips.Apple/tests/MacRTCTests.cs`.

### PRAM defaults

`InitDefaultPram()` pre-populates the 256-byte PRAM with Apple's
factory defaults (16-bit checksum stored big-endian at offsets
0xFE/0xFF over bytes 0x00-0xFD). Without this, the IIci ROM treats
the chip as a dead battery and retries forever.

## ROMs

The user supplies both files; neither is in the repository. The machine reads the `Macintosh/ROMs`
folder under the RetroCore machines folder (the same folder as the compact Macs). Licence of both:
not known (Apple's copyright).

| ROM | Files | Size | MD5 | SHA-1 | Where it came from |
|---|---|---|---|---|---|
| Mac IIci main ROM (slot `rom`, required) | any name: the machine scans the folder for the checksum `368CADFE` in the first four bytes; the slot also names `MacIIci.ROM`, `maciici.rom`, `368CADFE.ROM`, `MacIIci.bin`; the file present is `368CADFE - Mac IIci.ROM` | 524,288 | `aaca403bed2b3870b2327b42d298b5a3` | `b54f9d2ed16b63c49ed55adbe4685ebe73eb6e80` | the Macintosh ROM Archive on the Internet Archive, <https://archive.org/details/mac_rom_archive_-_as_of_8-19-2011>, which lists this file name |
| ADB transceiver chip firmware | `342s0440-b.bin`, looked for in the machine home and its `ROMs`, `Firmware` and `Adb` folders | 1,024 | `862b8598cecdbc934658c4cb599a8142` | `4a35a44605073ae6076a0292e2056ee4d938d1bd` | **source not recorded** (checked this README, the MacClassic README, `TODO.md`, the Chips.Apple docs and test folder, and the code comments); its bytes match the CRC32 `cffb33eb` named in `Chips.Apple/DOCS/ADB_Transceiver_Protocol.md` |

Checksums measured 2026-11-16 on the files in the machines folder. A copy of the main ROM in a
`MacIIci/Roms` folder is never read. No video card ROM is needed.

## License

MIT License — see [LICENSE](LICENSE).

<!-- BEGIN nuget-template-sections (auto-managed by src/eng/scripts/sync-package-readme-template-sections.ps1) -->

## Installation

```bash
dotnet add package RetroCore.Machines.MacIIci
```

## Usage

```csharp
using RetroCore.Machines.MacIIci;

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
gh api -X POST /repos/RetroCoreLabs/RetroCore.Machines.MacIIci/pages -f build_type=workflow
```

If Pages is already enabled on the repo (HTTP 409), switch the source to
Actions instead:

```bash
gh api -X PUT /repos/RetroCoreLabs/RetroCore.Machines.MacIIci/pages -f build_type=workflow
```

Equivalent UI path: **Settings → Pages → Source = "GitHub Actions"**.

After the next push to `master`, the site is live at:

```
https://retrocorelabs.github.io/RetroCore.Machines.MacIIci/
```

Design + migration plan: `src/docs/docfx-publish-plan.md`
(monorepo-relative path; reference the repo's own copy after extraction).

<!-- END docfx-pages-setup -->

## Test reports

Every long `[Explicit]` test of this package (a boot, an install, a ROM start-up) writes a Markdown report of its last run, passed or failed, to `Machines\Macintosh\Reports\<test name>.md` in the RetroCore media folder, with its settings, steps, measurements, the reason it passed or failed, and links to its pictures (`Machines\Macintosh\Screenshots\`), recordings and logs. See [OS-Test-Reports.md](../../../docs/OS-Test-Reports.md).
