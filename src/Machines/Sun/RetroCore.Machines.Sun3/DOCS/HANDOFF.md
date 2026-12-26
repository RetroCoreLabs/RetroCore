# Sun-3 — Handoff for the next session

**As of:** 2026-05-19
**Package:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\`
**Tests:** 224 / 224 passing
**Build:** clean
**Boot status:** Sun-3/60 v3.0.1 PROM cold boot complete — reaches `Enable=0xA8` (NOTBOOT | SDVMA | VIDEO), monitor heartbeat LED, framebuffer drawing pixels, monitor prompt active.

This document is the cold-start brief for whoever picks up Sun-3 next. It assumes nothing about the prior conversation and points at every file, test, and constant by full path so an agent can start work without re-reading the boot archaeology.

---

## What "done" looks like today

The Sun-3 NuGet package is **structurally complete** as a PROM-bootable workstation emulator:

| Surface                       | State                                                                                          |
|-------------------------------|------------------------------------------------------------------------------------------------|
| `Sun3Machine` ctor            | Parameterless + `(configId)` overload. Variants 50, 60, 75, 110, 140, 160, 260. Default = 60.  |
| `IGraphicsMachine`            | `Display => _bwtwo`. 1152x900 mono. `display.show` / `display.status` work.                    |
| `IConsoleHost`                | ttya / ttyb on SCC zs0 (channels A/B). Wrapped by `HistoryBufferedConsole` for late attach.    |
| `IInputMachine`               | `KeyDown` / `KeyUp` (matrix) + `TextInput` (typewriter). Stop-A on `F11+A`.                    |
| `IConfigurableMachine`        | `--display=<bw,color,serial-a>` + `--keyboard=<matrix,typewriter>`. Unknown values throw.      |
| Chips registered for `chip.list` | CPU, MMU, SCC×2, RTC, MemErr, IntReg, LANCE, SCSI, BWTWO, FC=3 registers — 19 total.        |
| Cli `--args` flow             | Patches `eed_console` + checksum, disables bwtwo for serial mode, calls `Reset()`.             |
| Regression tests              | `Sun3_60BootTests` reaches Enable=0xA8 in <200M instructions. Parametric pass.                 |
| Perf gate                     | `tests/Sun3MachinePerfTests.cs` — TightLoopNOP, ~16M instr/sec floor on this processor.        |

Reference for the boot path itself: `src/docs/sun3-prom-boot-reference.md`. Read it before touching `mmu_init_segments`, the OBIO PROM mirror, or the FC=3 helper family.

---

## The next milestone: SunOS / NetBSD installation media boot

This is the **headline next-arc** — what PROM cold boot was last session. Multi-session work. Roughly three blocks:

### Block A — Storage attach (SCSI disk + tape)

The NCR5380 controller already lives at `Chips.Sun.Sun3SIBoard`. What's missing is the boot-block / kernel load path:

1. **SCSI disk image attach** via the `hdd` storage slot (see `src/docs/storage.md` for the slot-ID + CLI conventions). Sun-3 expects a Sun-labeled disk; first 512 bytes = boot block, partition table at the magic offset. Cross-reference: `Emulated.Machines/Sun/Sun3/MachineSun3.cs` legacy `LoadImage` paths and TME's `tme/machine/sun3/sun3-mainbus.c`.
2. **9-track tape image attach** for SunOS / NetBSD distribution tapes (`bootp` boots from tape on first install). Format: `.tap` flat record stream with 4-byte record-length prefix.
3. **Boot-mode redirect verification.** PROM `boot()` opcode reads block 0 of the selected device through the on-chip SCSI controller; that path runs through `Sun3MMU.Translate` with `FC=3` boot-mode active. Must produce real disk bytes, not 0xFF.

### Block B — Kernel-side device drivers

The kernel won't get far past the secondary boot loader if it can't probe:

1. **LANCE Ethernet RX** — the kernel `lance` driver issues a self-test that expects MAC address from IDPROM bytes at `0xFF300000`. Verify against TME `tme/ic/am7990.c`.
2. **Mouse on zs1 channel B** — `SunSerialMouse` is on master in `Chips.Sun` but isn't wired into the Sun-3 machine class today. Add as a chip + register it on the bus.
3. **Real-time clock** — Intersil ICM7170 must return monotonic time across reset for the kernel to set up its time-of-day callouts.

### Block C — Userspace reaches `init`

Once `init` runs you can claim SunOS-boot done. Success criterion: a regression test that boots SunOS 4.1.1 to the login prompt on the framebuffer in under, say, 2 billion instructions. (Comparable to the Sun-4m kernel-boot test that doesn't exist yet either, so this becomes the canonical pattern.)

---

## Files and tests that matter

**Machine class (all paths absolute):**
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Sun3Machine.cs` — the bus composition, chip wiring, capability surfaces, EEPROM patching.
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Devices\Sun3ObioPromMirror.cs` — VA-indexed PROM mirror. **Do not "fix" the back-reference to `Sun3MMU.LastTranslatedVA`** until Option B (BusAccessContext side-channel) lands — see TODO.md "OBIO PROM mirror — refactor to side-channel VA (deferred, Option B)" for the full rationale and migration plan.
- `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\src\Devices\Sun3BwTwoWindowAbsorb.cs` — claims the 2MB BWTWO window so reads return 0xFF instead of bus-erroring during the PROM's display probe.

**Chips already in `RetroCore.Chips.Sun`:**
- `Sun3MMU`, `SunBwTwo`, `SunKeyboardMapper`, `SunSerialMouse`, `Sun3SIBoard` (NCR5380), `SunLance` (Am7990), `Sun3EnableRegister`, `Sun3ContextRegister`, `Sun3SegmapRegister`, `Sun3PagemapRegister`, `Sun3IdpromChip`.
- SCC zs0 (console) and zs1 (keyboard/mouse) are stock `Z8530SCC` from `Chips.Zilog`.

**Adapters in `RetroCore.Adapters.Console.Zilog`** (new, 2026-05-19):
- `Z8530ChannelConsole` — wraps one SCC channel as `IMachineConsole`. Used by both Sun-3 and Sun-4m.

**Tests (all green):**
- `tests/Sun3MachineTests.cs` — variant construction + chip discovery.
- `tests/Sun3MachineInputTests.cs` — IInputMachine matrix + typewriter modes (10 tests).
- `tests/Sun3_60BootTests.cs` — boot to Enable=0xA8 in <200M instructions.
- `tests/Sun3_60_ConsoleOutputDuringBootTests.cs` — regression gate for both `eed_console=BW` (no serial bytes, ~131KB pixels) and `eed_console=TTYA` (450+ bytes on ttya, no pixels).
- `tests/Sun3MachineVectorOverlayTests.cs` — exercises the OBIO PROM mirror via `Translate` + `ReadPhysical`.
- `tests/Sun3MachinePerfTests.cs` — TightLoopNOP perf gate, machine-local median.

**Reference reading before any code change:**
- `src/docs/sun3-prom-boot-reference.md` — PROM boot internals: POST LED progression, MMU init steps, VA-indexed mirror contract, boot-blocker history (which commit fixed what and why).
- `src/docs/architecture/sun3-machine-port-briefing.md` (in repo root `src/docs/architecture/`) — original architectural brief; chip prereq list, FC=3 wrappers, briefing-§-locked hard rules.

---

## Known unknowns (call these out before assuming)

1. **NCR5380 transfer modes.** The chip is on master but I have not verified DMA vs PIO mode at Sun-3 boot under load — TME drives it PIO, the legacy `Emulated.Machines/Sun/Sun3` driver mixes both. Cross-reference NetBSD `sys/dev/ic/ncr5380sbc.c` before claiming boot-from-SCSI works.
2. **IDPROM checksum byte** at offset 30 (Sun convention) — currently zero in the package's IDPROM. The PROM POST does not verify it for cold boot but SunOS's `idprom_init` will, so it must be the XOR of bytes 0..29 before SunOS will trust the host ID / MAC address.
3. **Sun-3x variants (3/80 Hydra, 3/460 Pegasus).** Permanently out of scope for this package. Lands in a sibling `RetroCore.Machines.Sun3x` package. Constructing `new Sun3Machine("3x80")` throws `ArgumentException`.
4. **Color framebuffer (cgfour / cgsix).** `--display=color` accepts the arg and patches `eed_console=0x12` but **the chip is not actually wired** today. Falls through to bwtwo. Real `cgfour` lands when SunOS-boot needs it.

---

## How to run it locally

```text
cd E:\Dev\Repos\Ronny\RetroCore\src\Apps\RetroCore.Cli
dotnet run -c Release

cli> machine.start sun3
# The bwtwo window auto-opens on attach (Sun3 implements IGraphicsMachine).
# Use `display.open` only if you've previously `display.close`d it.
cli> chip.list
cli> chip.info BWTWO
# Hold F11 and tap A to drop into the PROM "ok>" prompt.
# Works even with the Cli overlay open -- F-keys bypass the overlay
# (Sdl2OverlayState passes F1..F24 through except the toggle key).

cli> machine.shutdown
cli> machine.start sun3 --args "--display=serial-a --keyboard=typewriter"
cli> console.show ttya
# Full banner / memory test / monitor prompt on the VT100 console.
```

---

## Recent commit landmarks (oldest → newest)

```
5b8344221  Sun3: per-byte VA-indexing in OBIO PROM mirror + boot reference doc
c091cfd10  Sun3: BWTWO 2MB window absorb + boot test reaches Enable=0xA8
5d07ccf8f  Sun3: PORT-STATUS + TODO — PROM cold boot working, 212/212 tests pass
293044bcb  Sun3: parameterless ctor + wire into retrocore-cli
b1af015fe  Sun3: implement IGraphicsMachine so Sdl2 host renders the bwtwo framebuffer
cc3d4bf68  Sun3: Reset() in ctor + bwtwo at 66 Hz (not cpuHz)
0e08216b1  Sun3: IConsoleHost (ttya / ttyb on SCC zs0) + register chips for chip.list
abd40edce  Sun3: regression test documenting eed_console=BW directs output to framebuffer
c739e7996  Sun3 docs: document eed_console routing (framebuffer vs ttya)
78b90126c  Sun3: --display=serial-a Cli arg routes boot output to ttya
090c73700  Sun3: IInputMachine — SDL keys -> SunKeyboardMapper -> zs1 channel A
8a3bbff36  Sun3: document F11 (not F12) as the L1-A abort key
a9ba2a551  Sun3 README: full keyboard map (alphas / control / punctuation / modifiers / arrows / function / keypad)
79b5d64ca  Sun3: typewriter keyboard mode — --keyboard=typewriter routes TextInput
cecb0caa6  Sun3 README: refresh after typewriter mode — Quickstart + Cli --args reference
(pending)  Adapters.Console.Zilog: extract Z8530ChannelConsole shared between Sun3 + Sun4m
```

---

## When you start: a 60-second sanity check

```text
cd E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\tests
dotnet test -c Release --nologo
```

Expected: `Passed: 224, Failed: 0`. If anything is red, **do not skip past it** — something changed under you. Read the failing test, locate the regression, fix the producer (never the test — `feedback_never_change_unit_tests`).
