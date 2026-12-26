# IBM PC/XT — Handoff

Last updated: 2026-06-26. Reference commit: `73ac1b5de`
(*"PC/XT: floppy+HDD via block-device manager, HLE/ROM HDD BIOS, full keyboard"*).

---

## 0. READ THIS FIRST — verify before you trust anything below

This package moves fast and is touched by **multiple agents in parallel** (a separate
286/386 cycle-accuracy effort + an 8042 keyboard-controller effort share the CPU
package). **A lot may have changed since this doc was written. Do NOT assume the state
below is current.** Before acting, verify:

```
# 1. What landed since this doc's reference commit?
git -C E:\Dev\Repos\Ronny\RetroCore log --oneline 73ac1b5de..HEAD -- src/Machines/IbmPc/RetroCore.Machines.PCXT src/CPU/RetroCore.CPU.Intelx86

# 2. Does it build? (run from the Nuget folder)
dotnet build src/Machines/IbmPc/RetroCore.Machines.PCXT/src/RetroCore.Machines.PCXT.csproj -c Debug

# 3. Do the tests pass? (boot tests need ROM+floppy on disk — see §5)
dotnet test src/Machines/IbmPc/RetroCore.Machines.PCXT/tests/RetroCore.Machines.PCXT.Tests.csproj -c Debug
```

If a feature listed under "Open items" (§4) already has code + a green test, it was
finished after this doc — update this file, don't redo it. If something listed as
"Done" (§3) no longer builds or passes, that's your first task.

---

## 1. What this is

First x86 machine in the RetroCore NuGet ecosystem. An IBM PC/XT-class box that boots
GLaBIOS + PC-DOS 3.30, with MDA/CGA video, floppy + XT-IDE hard disk, PC speaker, and
a full interactive keyboard. Package: `RetroCore.Machines.PCXT`,
machine id **`pcxt`**.

Built on the canonical `SystemBus` + `MachineBuilder`. Chips: Intel 8259 PIC / 8253
PIT / 8255 PPI / 8237A DMA (`Chips.Intel`), uPD765 FDC (`Chips.Nec`), MDA/CGA card +
PC speaker + POST port-80h (`Chips.Ibm`), MC6845 CRTC (`Chips.Motorola`), XT-IDE over
`Buses.ATA` / `Devices.ATA`. CPU = `CPU.Intelx86` (`Cpu8086`).

---

## 2. Key files

- `src/PcXtMachine.cs` — the machine. Bus wiring, chips, scheduler, capability
  interfaces (IGraphics/IInput/IAudio/IConfigurable), storage slots, keyboard, HDD-BIOS
  mode, `ConfigureFromArgs`.
- `src/PcXtHardDiskBios.cs` — HLE INT 13h fixed-disk servicer (Approach B).
- `src/XtIdeAdapter.cs` — XT-IDE (8-bit, port 0x300) over `AtaBus` (Approach A, rom mode).
- `src/HddBiosMode.cs` — `HddBiosMode { Hle, Rom }`.
- `docs/xt-hdd-boot-analysis.md` — XT HDD boot design (HLE trap, synthetic option ROM,
  INT 19h revector). `docs/xt-hdd-install-test-procedure.md` — manual FDISK/FORMAT/boot.
- `../RetroCore.UI.Sdl2/start-xt.bat` — launcher (mounts A: + C:, creates a
  blank 10 MB HD if missing, boots).

---

## 3. Done + verified (as of the reference commit)

- **Boots** GLaBIOS POST → banner + "640 KB OK"; boots **PC-DOS 3.30** from floppy to `A>`.
- **MDA + CGA** both selectable: `--video=mda|cga` (dual card, DIP-switch driven).
- **Floppy** (uPD765) + **XT-IDE hard disk** routed through MachineBase `StorageManager`
  (block-device manager). Slots: `floppy`, `hdd`.
- **HDD boot two ways**: HLE INT 13h trap (default, `--hdd-bios=hle`) and a real XT-IDE
  option ROM driving the controller (`--hdd-bios=rom`). Boot order floppy-first (A:→C:).
- **HDD persistence**: `MountHardDiskFile` is file-backed (write-through), so FDISK +
  FORMAT survive stop/restart. `--storage=ram|disk` selects scratch vs persistent.
- **Full keyboard** (interactive DOS): all letters/digits, every US symbol incl. shifted,
  Nordic/accented via ALT+numpad, F1–F10, navigation cluster (Home/End/PgUp/PgDn/Ins/Del
  + arrows), Shift/Ctrl/Alt/CapsLock. Verified end-to-end against real GLaBIOS+PC-DOS.
- Tests: boot, floppy boot, HDD boot (HLE+ROM), CGA, storage block round-trip +
  file-backed persistence, TextInput symbol/case echo, Nordic ALT+numpad echo, nav-key
  scan-code mapping. (~35 tests; boot tests self-skip if ROM/floppy absent.)

---

## 4. Open items (verify §0 first — some may be done)

**Real gaps**
1. **Build-standalone blocker (commit-scoping, not a code defect):** the HLE HDD BIOS
   calls `cpu.OnSoftwareInterrupt`. That CPU hook lives in `CPU.Intelx86/src/Cpu8086.cs`
   + `Instructions/InstructionsInterrupts.cs`, which at commit `73ac1b5de` were left
   UNCOMMITTED (entangled with the parallel 286/386 cycle-accuracy effort in the same
   files). The working tree builds; a clean checkout of `73ac1b5de` does NOT until that
   hook is committed. **First check `git log`/`git blame` on those files — it may already
   be committed.**
2. **Floppy writes don't persist** — floppy is still in-memory (`MountFromData`); changes
   are lost on restart. Give it the same file-backed path the HDD got (`MountFloppyFile`)
   + a SAVE path. Highest-value remaining real gap.
3. **rom-mode HDD not fully exercised** — `--hdd-bios=rom` is proven only with the small
   in-repo MIT XT-IDE test ROM; a full DOS install via a real XTIDE Universal BIOS build
   is unverified.

**Nice-to-have / low priority**
4. CGA graphics modes (320×200 / 640×200): renderers + unit tests exist, but not verified
   end-to-end through the BIOS with a real CGA graphics program.
5. Unmapped keys (deliberate): NumLock, ScrollLock, PrintScreen, keypad `+ - * /`. Left
   out so NumLock-off keeps the nav keys producing navigation. Trivial to add on request.
6. Flaky full-suite run: running ALL boot tests in one host process occasionally aborts
   with a test-host crash; they pass in smaller groups. Isolate if it recurs.

**Separate efforts (NOT this machine)**
7. 286/386 cycle-accuracy + 8042 AT keyboard controller — owned by other agents; don't
   commit their entangled CPU/Chips changes under PC/XT work.

---

## 5. How to run / test

**Launch (Windows):** `src\UI\RetroCore.UI.Sdl2\start-xt.bat`
- Needs `glabios.rom` in `<Documents>\RetroCore\Machines\PCXT\ROMs\`.
- Floppy from `…\Media\Disks\pcdos330.img`; HD `…\Media\HardDisks\hd10.img` (auto-created
  blank 10 MB). F12 toggles the CLI overlay. `start-xt.bat --dap` for the debugger.
- First HD install (one session): `A>FDISK` → overlay `machine.reset` → `A>FORMAT C: /S`
  → `machine.unmount floppy` → `machine.reset` (boots C:).

**ROM/disk files are local-only, NOT in the repo** (GPLv3/proprietary): glabios.rom +
pcdos330.img under the per-user machine home. CI without them → boot tests self-skip.

**Tests** (from `Nuget`): `dotnet test RetroCore.Machines.PCXT\tests\...csproj -c Debug`.
Boot/keyboard tests live in `tests/BootDiagnosticTests.cs`; they boot real GLaBIOS+PC-DOS
and read the MDA text page (and raw video bytes for the Nordic test).

---

## 6. Gotchas the next LLM WILL hit (hard-won)

- **XT keyboard is SERIAL, ack via port 61h — NOT the AT read-driven model.** GLaBIOS
  clears the keyboard latch+IRQ1 with the port-61h bit-7 strobe, *not* by reading port
  0x60. We tried DOSBox-X's `read_p60` read-driven model — it leaves IRQ1 stuck and POST
  hangs (blank screen). Keep the port-61h-strobe clear; only borrow DOSBox-X's serial
  **KEYDELAY gap** (`KbScanDelayUs = 300µs`): release the next queued code AFTER the ack,
  never instantly inside it (instant = inside INT 09h → Shift desyncs from the key →
  uppercase/symbol corruption, BDA 40:17h stuck). This was THE keyboard bug.
- **Synthetic Shift must be RIGHT shift (0x36/0xB6), not left (0x2A/0xAA):** 0xAA is also
  the XT keyboard BAT self-test byte; the BIOS won't treat it as Shift-release → shift
  sticks on.
- **Non-ASCII chars (æøå, accented) → BIOS ALT+numpad** from their CP437 code
  (`TryMapToCp437` + `SendAltNumpadCode`). Works with the stock US BIOS table, no KEYB
  driver. Verified GLaBIOS supports it.
- **Navigation keys share the numeric-keypad scan codes** (Home=0x47 … Del=0x53). They
  work because NumLock stays OFF — that's why NumLock is intentionally unmapped.
- **HDD geometry is derived purely from file size** (`AtaDiskConfig.FromBytes`), so a
  re-mounted already-FDISK'd image gets the same C/H/S — don't "fix" it to store geometry.
- **`machine.reset` is in-place** (reflection-invokes `Reset()`), mounts survive. Storage
  is in-memory unless file-backed; `machine.stop` loses in-memory changes.
- **PORT-STATUS rule:** any change under `Machines.*` must keep `src/PORT-STATUS.md` in
  sync — run `pwsh src/eng/scripts/sync-port-status.ps1` before reporting done.
- **Commits:** never mention Claude/AI; commit to master, no branch; don't push unless
  asked; never sweep the parallel CPU/8042 efforts into a PC/XT commit.

---

## 7. Authoritative references

- Reference emulator: **DOSBox-X** at `E:\Dev\Emulators\x86\dosbox-x`
  (`src/hardware/keyboard.cpp` = the keyboard model; note it's AT-oriented, see §6).
- Memory file: `…\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\project_generic8086_port.md`
  (full chronological detail — read it for the why behind each fix).
