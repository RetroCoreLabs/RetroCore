# Handoff — CoCo 3 / NitrOS-9 gshell: desktop renders + mouse works; keyboard is flaky

**Date:** 2026-06-18
**Audience:** a fresh LLM (or human) picking up the CoCo 3 GIME / NitrOS-9 work.
**Full path of this file:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Tandy\RetroCore.Machines.Coco\HANDOFF.md`
**Supersedes:** `HANDOFF-gshell-video.md` (its "renders blank" blocker is now FIXED — kept for history).

---

## TL;DR

CoCo 3 boots NitrOS-9 Level 2 (EOU) from the Glenside IDE, and **`gshell` (the MultiVue GUI)
now boots to the FULL desktop, renders correctly, and has a working mouse.** The long-running
crash and the wrong/blank-screen were the **same single bug** and are fixed. The one remaining
problem is **keyboard read reliability** — NitrOS-9 drops keystrokes at random.

**87/87 Coco tests pass. Chips.Motorola 125/125. Dragon 113/113. Code clean, PORT-STATUS in sync.**

---

## What got fixed this session (all four were on the plan)

### 1. The crash + the wrong/blank desktop — 6809 16-bit overflow (V) flag ★ root cause
Both symptoms were one bug. The 6809 computed the **16-bit signed-overflow V flag with an 8-bit
test** (masked bit 7 / shifted `>>8`) for `ADDD`, `SUBD`, and the `CMPD/CMPX/CMPY/CMPU/CMPS`
group (`DoCMPW`). Wrong V → every **signed 16-bit branch** (`BGT/BLE/BGE/BLT` + long forms) could
go the wrong way. NitrOS-9 / grfdrv use signed 16-bit compares everywhere → a wrong branch
corrupted a pointer/saved-SP (**the crash**) and selected the wrong screen / mis-placed the
desktop block (**the blank/wrong screen**).
- **Fix:** branch-free carry-chain form on **bit 15**:
  `((a ^ b ^ result ^ (result >> 1)) & 0x8000)` in
  `RetroCore.CPU.MC6809\src\MC6809Instructionset.Index.cs` (`DoCMPW`) and
  `...\MC6809Instructionset.Accumulator16.cs` (`ADDD`, `SUBD`).
- **Tests:** `MC6809Overflow16Tests.cs` (16 cases vs MAME + a `CMPX`/`BGT` end-to-end).
- **How found:** 4 parallel agents diffed our 6809 vs VCC+MAME; only the flags agent (brute-force
  vs MAME) caught it. The 8-bit V was already correct, so the 142 per-instruction tests missed it.

### 2. Colour — composite palette
The desktop was bright RED; reference is gray. Added the GIME **composite-monitor palette** to
`src\Gime\GimeVideo.cs` (`CmpRed/Green/Blue[64]` + gamma 1.4/1.1/1.0, transcribed from VCC
`tcc1014graphics.cpp` `MakeCMPpalette`) + a `CompositeMonitor` toggle (default **true**) and
`ToArgb()` choosing composite vs the RGB `PaletteToArgb`.

### 3. Resolution — fills the window
The blitter does **integer-only** upscaling. Coco3 had `XFactor=YFactor=2` → natural 640×400 →
only 1× fits the 960×600 window (letter-boxed). Changed the `[Machine]` attribute to
**`XFactor=YFactor=1`** → natural 320×200 → 3× = 960×600 fills exactly.

### 4. Mouse — CoCo right-joystick mouse + host pointer
gshell's mouse **is** the analog joystick (port 0). Implemented:
- **Reuse:** promoted the Dragon's `DragonJoystick` → shared **`AnalogJoystick`** in
  `RetroCore.Chips.Motorola\src\Input\AnalogJoystick.cs` (the 4529-mux + DAC-
  comparator model). `DragonJoystick` is now a 1-line subclass — **nothing deleted**, Dragon
  unchanged.
- **CoCo3 wiring** (`Coco3Machine.cs`, mirrors Dragon): PIA0 PA read overlay
  (`OverlayPortAByte` → PA0/PA1 fire + **PA7 comparator**), PIA1 PA write → `SetDacValue((v>>2)
  &0x3F)` (**DAC is PIA1 PA bits 7..2**), PIA0 CA2/CB2 (`OnControlLine2Update`) →
  SelectAxis/SelectPort, + `MachineBase` JoystickAxis/Pressed/Released for physical pads.
- **Host mouse:** `Coco3Machine : IPointerInputMachine`. `MovePointer` integrates the host's
  relative guest-pixel deltas into an absolute screen position (clamped to
  `GimeVideo.Capabilities`), scales to 0..63, drives the right joystick; left button = fire. The
  SDL host already routes the mouse to any `IPointerInputMachine`, so **no host change**.
- **Tests:** `AnalogJoystickTests` (11) + `Coco3JoystickTests` (7).
- **Caveat:** the live NitrOS-9 `joydrv` ramp sequence is not verified end-to-end (unit tests
  prove the model + wiring). The mouse is the authentic **coarse** 64-step joystick-mouse.

---

## THE OPEN ITEM — Phase 12: keyboard read reliability (start here)

**Symptom:** NitrOS-9 reads keystrokes **non-deterministically** — typing `gshell` or `DOS`
often drops characters and needs re-typing. It works fine in Color BASIC (3 passing matrix tests),
so the matrix model is roughly right, but NitrOS-9's `keydrv` polls with its own cadence/debounce
and our path drops events under it.

**Where to look:**
- `src\Keyboard\CocoKeyboardMatrix.cs` — `SetKeyboardColumn` / `ReadKeyboardRow`.
- `Coco3Machine.cs` `WirePia0Keyboard` — PIA0 **PORT_B = columns (out)**, **PORT_A = rows (in)**;
  the read now also applies the **PA7 joystick overlay** (`OverlayPortAByte`). Make sure that
  overlay can't corrupt a row read (PA7 comparator / PA0-PA1 fire vs a real key on those bits).

**Validate against reference (do NOT assume):**
- VCC CoCo keyboard, MAME `coco_state` keyboard, XRoar — column-strobe polarity, the all-columns-
  low full scan, ghosting/roll-over.
- `QueueChar` hold-duration vs the OS scan rate: a key present for too few scans → missed; too
  many → repeated. Align to a real key-down/up cadence the NitrOS-9 debounce expects.
- NitrOS-9 `keydrv` / `SysGo` polling (source: WSL `\\wsl.localhost\Ubuntu\home\ronny\repos\nitros9`)
  — how many consecutive identical scans it needs and the inter-scan interval.

**Anchor:** add a test that drives a multi-char line through the NitrOS-9 shell and asserts every
character is received (no drops).

**Hypothesis worth checking first:** because the joystick/mouse PIA read shares PIA0 PORT_A with
the keyboard rows, whatever ails the keyboard read may also affect the live joystick read — fixing
the PA read path could resolve both (Phase 11b live verification is tied to this).

---

## How to run it

`E:\Dev\Repos\Ronny\RetroCore\src\UI\RetroCore.UI.Sdl2\start-coco3.bat`
(Release build + boot from the Glenside IDE `68IDE.VHD`; `--mcp` on). Launch it from a **Windows**
shell (cmd/PowerShell), **not** Git Bash — the bat's `reg query ... | find` hits Git Bash's Unix
`find` and resolves the wrong Documents folder (media lives under the OneDrive Documents).

At the `OK` prompt type `DOS` ⏎ to boot NitrOS-9, then `gshell` ⏎ for the desktop. F12 toggles the
CLI overlay; move the mouse over the window with the overlay **closed**. retrocore MCP is up for
`cpu.pc` / `chip.dump` / `display.save` / `kb.queue`.

---

## Regression
- `RetroCore.Machines.Coco` — **87/87**
- `RetroCore.Chips.Motorola` — **125/125**
- `RetroCore.Machines.Dragon` — **113/113** (the `AnalogJoystick` refactor)
- `RetroCore.CPU.MC6809` — **158/158** (the V-flag fix)
