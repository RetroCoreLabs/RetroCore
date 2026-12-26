# Atari ST — Feature Test Plan

End-to-end validation checklist for the Atari ST machine
(`RetroCore.Machines.AtariST`). Every feature has a **manual**
procedure (drive the live machine), the **expected result**, and the
**automated test(s)** that lock the behaviour so a regression fails in CI.

Two ways to drive the machine for the manual steps:

- **SDL2 host (visual + audio):** run `src\UI\RetroCore.UI.Sdl2\start-atarist.bat`
  (builds Release, auto-mounts a floppy + ACSI image, opens the window). Type
  CLI commands by pressing `F12` to open the overlay.
- **MCP / headless:** start `src\Apps\RetroCore.Cli` with `dotnet run -c Release --mcp`,
  then issue the same commands through the `retrocore` MCP (`cli_run`).

Run the full automated suites first; they must be green before any manual pass:

```
dotnet test src\Machines\Atari\RetroCore.Machines.AtariST\tests   -c Release
dotnet test src\Chips\RetroCore.Chips.Atari\tests        -c Release
dotnet test src\Chips\RetroCore.Chips.GeneralInstruments\tests -c Release
dotnet test src\Chips\RetroCore.Chips.WesternDigital\tests -c Release
dotnet test src\Chips\RetroCore.Chips.Motorola\tests     -c Release
```

---

## 0. Prerequisites / media staging

Stage media under `%MyDocuments%\RetroCore\Machines\AtariST\`:

| Folder | File | Purpose |
|---|---|---|
| `ROMs\` | `emutos.img` (256 KB) | default OS ROM (free GPL EmuTOS) |
| `ROMs\` | `tos.img` / `tos206.img` (optional) | original Atari TOS (for `--rom=tos`) |
| `Media\Disks\` | a `.st` / `.msa` image | floppy for drive A: |
| `HardDisks\` | `sdcard-acsi.img` | ACSI hard disk for drive C: |

**Expected:** `machine.info atarist` lists the resolved ROM and the media
directories. Without `emutos.img`/`tos.img` the machine still constructs but
will not boot.

---

## 1. Boot

| # | Steps | Expected | Automated |
|---|---|---|---|
| 1.1 | `machine.start atarist` | Boots EmuTOS to the **GEM desktop in 640×400 mono** (menu bar Desk/File/View/Options, Trash/Printer icons, dithered work area). | `AtariSTEmuTosBootProgressTests`, `AtariSTScreenshotDiagnostic.EmuTos_*_NoFloppy` |
| 1.2 | `machine.start atarist --args "--monitor=color"` | Boots to the **320×200×16 colour** GEM desktop. | `AtariSTEmuTosBootDiagnostic.ProbeFill` (colour fill) |
| 1.3 | `machine.start atarist --args "--rom=tos"` (with a floppy mounted) | Original **TOS 2.06** reaches the GEM desktop from the `.st` floppy. | `AtariSTBootProgressTests` |
| 1.4 | `cpu.pc` after boot | PC sits in ROM (`$E0xxxx` EmuTOS / `$FCxxxx` TOS 1.x) in the idle desktop loop — no Bus Error, no Sad Mac. | boot-progress fixtures |

---

## 2. Display modes + runtime resolution switching

| # | Steps | Expected | Automated |
|---|---|---|---|
| 2.1 | Boot mono → `display.info` | Resolution **640×400**, colour depth **1 bpp**, mode "640×400 High", refresh 50 Hz. | `Capabilities_HighRes_*` |
| 2.2 | Boot `--monitor=color` → `display.info` | Resolution **320×200**, **16** colours, mode "320×200 Low". | `Capabilities_LowRes_*` |
| 2.3 | In colour, GEM **Options → change resolution** to medium | Switches to **640×200×4** (`$FF8260`=1); the desktop redraws at medium res, no stripes/garbage. | `MedRes_*`, `ResolutionRegister_RoundTrip`, `Render_RuntimeSwitch_LowToMed_*` |
| 2.4 | Watch the picture aspect on each mode | Each mode fills the SAME logical 640×400 area (low 2×2, med 1×2, high 1×1 scaling). | `LogicalScreen_*`, `Capabilities_*_Scale*` |

---

## 3. Keyboard

| # | Steps | Expected | Automated |
|---|---|---|---|
| 3.1 | Open a GEM dialog / desktop rename, type text | Characters appear; the IKBD scancodes reach EmuTOS. | `AtariSTKeyboardInputTests` |
| 3.2 | `kb.paste "HELLO"` (CLI) | The text is injected and appears. | keyboard-input tests |

---

## 4. Mouse

| # | Steps | Expected | Automated |
|---|---|---|---|
| 4.1 | Move the host mouse over the window | The GEM arrow tracks **1:1** and reaches **all four corners** (no runaway to a corner, no inverted axis). | `AtariSTMachineTests.MovePointer_ForwardsToIkbd_*` |
| 4.2 | Click desktop icons / menus | Left button selects; the click registers. | IKBD mouse-packet tests |
| 4.3 | Move fast / slow | Smooth motion; no flooding/lag (accumulate-and-report). | `IKBDControllerTests.AccumulateMouse_*` |

---

## 5. Joystick

> The ST reads joysticks via the IKBD. The host's first gamepad maps to **ST
> joystick 1** (the game port); a second gamepad maps to **joystick 0** (mouse port).

| # | Steps | Expected | Automated |
|---|---|---|---|
| 5.1 | In a joystick-aware program/game, push **up/down/left/right** | The on-screen object moves in the matching direction. | `IKBDControllerTests.Joystick_AutoReport_*`, `AtariSTMachineTests.RaiseJoystick_ForwardsToIkbd_EmitsJoystickPacket` |
| 5.2 | Press **fire** | Fire action triggers. | `Joystick_AutoReport_EmitsPacketOnStateChange` (bit 0x80) |
| 5.3 | Hold a direction steadily | Exactly one packet on change, none while unchanged (no flood). | `Joystick_AutoReport_OnlyEmitsOnChange` |
| 5.4 | A program that polls (cmd 0x16) | Interrogate returns the live state on demand. | `Cmd_0x16_Interrogate_ReturnsCurrentJoystickState` |

---

## 6. Sound (YM2149 PSG)

| # | Steps | Expected | Automated |
|---|---|---|---|
| 6.1 | **Bell**: click an empty drive / trigger a GEM alert | A short **"ding"** (~0.1–0.2 s) — NOT a multi-second drone (envelope timing). | `YM2149SoundTests.Render_Envelope_CompletesInExpectedTime_NotThirtyTwoTimesTooSlow` |
| 6.2 | A game/demo with music | Tones at the right pitch; chords sound fuller but not 3× louder (resistor-divider mix); no aliasing whine on high notes. | `Render_ToneA/B/C_*`, `Render_ThreeChannels_MixSubLinearly`, `Psg_NearNyquistTone_IsSuppressed_NotAliased` |
| 6.3 | After a sound ends | Silence — no stuck note, no DC thump at start. | `Render_AfterReset_IsSilent`, `Psg_LiveOutput_IsDcBlocked` |
| 6.4 | Volume / stereo | Audible at a sensible level; pan centred. | `Render_PanCentre_*`, `Render_FixedVolume_MonotonicAcrossAll16Levels` |
| 6.5 | End-to-end through the mixer | The PSG actually feeds the host audio (not silent). | `AtariSTMachineTests.Psg_LiveTickPath_FeedsMixer_ProducesSquareWave` |

---

## 7. Floppy disk — drive A:

| # | Steps | Expected | Automated |
|---|---|---|---|
| 7.1 | Boot with a `.st` mounted (`machine.mount floppy0 <file>.st`) | **Drive A:** icon appears on the desktop; **drive B: does NOT** (single-drive ST). | `AtariSTEmuTosBootDiagnostic.EmuTos_FloppyDriveADetected` (drvbits `$4C2` = 0x01) |
| 7.2 | Open drive A: | The floppy's files/folders list; sectors read correctly. | WD1772 sector-read tests (`Chips.WesternDigital`) |
| 7.3 | Boot a bootable `.st` with `--rom=tos` | TOS boots from the floppy to the desktop. | `AtariSTBootProgressTests` |
| 7.4 | Click drive A: with **no disk** mounted | EmuTOS reports "drive not responding" / a short bell — **no crash, no 5-second drone** (see 6.1). | bell timing test |

---

## 8. Hard disk — ACSI (drive C:)

| # | Steps | Expected | Automated |
|---|---|---|---|
| 8.1 | Boot with `sdcard-acsi.img` mounted (`machine.mount acsi0 <file>.img`) | **Drive C:** icon appears (EmuTOS mounted the ACSI partition). | `AtariSTEmuTosBootDiagnostic.EmuTos_AcsiHardDiskBoot` (drvbits `$4C2` bit 2; `ExecutedCommandCount > 0`) |
| 8.2 | Open drive C: | The partition's files list; READ(6)/READ CAPACITY succeed. | `AtariSTAcsiControllerTests` (SCSI command decode + block read) |
| 8.3 | `machine.controllers` / `machine.slots` | `acsi0` shows mounted; `floppy0` shows its mount state. | storage-slot wiring |
| 8.4 | No ACSI image mounted | No drive C:; the boot still reaches the desktop (diskless). | ACSI bus-scan times out cleanly (GPIP5) |

---

## 9. Performance / frame rate

| # | Steps | Expected | Automated |
|---|---|---|---|
| 9.1 | `display.info` while running | **FPS (measured) ≈ 50** (real-time PAL field rate), single-counted. | `FrameRateTracker` (wall-clock); Shifter double-count fix |
| 9.2 | Boot-throughput probe | `MeasureBootMips` reports ≥ ~30 MIPS unthrottled (machine is several × faster than real-time). | `AtariSTEmuTosBootDiagnostic.MeasureBootMips` (explicit) |
| 9.3 | Sustained run | The SDL window holds its frame rate; no stutter / audio underrun. | — (manual) |

---

## 10. `display.info` command

| # | Steps | Expected | Automated |
|---|---|---|---|
| 10.1 | `display.info` | One table: machine, surface, display chip, **resolution, scale, colour depth, video mode, refresh, measured FPS, frames rendered/dropped, last frame time**, supported modes. | `CliCommandMatrixTests.Tiki_display_info_returns_consolidated_display_table` |
| 10.2 | After a resolution change | The table reflects the **new** mode + colour depth + FPS. | `MedRes_GetDisplayBuffer_LivePath_*` |

---

## Sign-off

| Area | Manual pass | Automated |
|---|---|---|
| Boot (mono / colour / TOS) | ☐ | ☐ |
| Display modes + runtime switch | ☐ | ☐ |
| Keyboard | ☐ | ☐ |
| Mouse | ☐ | ☐ |
| Joystick | ☐ | ☐ |
| Sound (bell / music / silence) | ☐ | ☐ |
| Floppy drive A: | ☐ | ☐ |
| ACSI hard disk C: | ☐ | ☐ |
| Performance / 50 fps | ☐ | ☐ |
| `display.info` | ☐ | ☐ |

Reference sources used to validate hardware behaviour are recorded in the
project memory `reference_atarist_code` (EmuTOS source, Hatari, MAME).
