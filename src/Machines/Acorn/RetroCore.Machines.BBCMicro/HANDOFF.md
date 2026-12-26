# BBC Micro — Handoff

State as of 2026-06-18. The **Model B is playable**: it boots, renders MODE 7
**and the bitmap MODES 0-6**, takes keyboard input (physical + on-screen virtual
keyboard with live LEDs), reads an **analogue joystick**, plays sound, and reads +
writes real DFS floppy discs (single + double-sided) end-to-end. Read this before
touching the machine so you don't re-fight the subtle bugs.

- **Architecture / diagrams:** [`ARCHITECTURE.md`](ARCHITECTURE.md)
- **Overview + ROM requirements:** [`README.md`](README.md)
- **Status + next work:** [`TODO.md`](TODO.md)

## What works

| Subsystem | Status | Locked by |
|---|---|---|
| Boot to BASIC (MODE 7) | ✅ | `BBCMicroBootTests` |
| Host render (no explicit Reset) | ✅ | `HostIntegrationTests.Host_ParameterlessCtor_...` |
| Bitmap MODES 0-6 (Video ULA) | ✅ | `BbcVideoUlaTests`, `BbcBitmapVideoTests` |
| Per-scanline raster splits (palette/mode/screen-size) | ✅ | `BbcBitmapVideoTests.BitmapMode_MidFieldPaletteChange_RendersRasterSplit` |
| Keyboard (typed text echoes) | ✅ | `BbcKeyboardEchoTests` |
| Virtual keyboard + caps/shift/cassette LEDs + BREAK | ✅ | `BbcVirtualKeyboardTests` |
| Analogue joystick + fire (uPD7002) | ✅ | `BbcJoystickAdcTests` |
| Sound (PSG → mixer) | ✅ | `HostIntegrationTests.Audio_...` |
| DFS floppy (`*DISC` + `*CAT`) | ✅ | `BbcFloppyTests.StarCat_OnExileDisc_...` |
| Double-sided disc (read/write, `*DRIVE 2`) | ✅ | `BbcDoubleSidedDiscTests` |

126 BBCMicro tests green. Tests that need real ROMs / the Exile disc **auto-skip**
when those are absent (CI stays green); they run on a dev box with the ROMs in
`<MyDocuments>/RetroCore/Machines/BBCMicro/ROMs` and the disc in `Media/Disks`.

## Hard-won fixes — DO NOT re-introduce these

These were each a multi-hour dig. The fixes are validated against **b-em**
(`E:\Dev\Emulators\BBC\BBC-EM\B-emV2.2Win\src`), the authoritative reference.

1. **Ctor must call `Reset()`.** The host builds the machine via
   `Activator.CreateInstance` and never calls `Reset()`. Without it the CPU runs
   garbage from PC=0 → black screen *and* dead keyboard (looks like missing IO
   interfaces). The last line of the ctor is `Reset()`.

2. **IRQ is level-sensitive, re-asserted every instruction.** The 6502 clears its
   IRQ latch on service. A second source (held keyboard CA2) asserting while
   vsync/T1 is pending is dropped unless the merged level is re-asserted each
   instruction (see `Run`). Removing that re-assertion breaks the keyboard.

3. **Keyboard auto-scan latch polarity:** addressable-latch bit 3 **= 1 means
   auto-scan ON** (the OS waits at the prompt with it set). CA2 comes from the
   matrix rows **1-7** (row 0 = SHIFT/CTRL/DIP links is excluded) and is recomputed
   on every Port A access so it re-edges per column as MOS walks 9..0.

4. **10-column matrix needs per-cell `PeekKey`.** The BBC matrix is 10 wide; a
   byte-wide row read can't hold columns 8-9, so RETURN/cursor/symbol keys read as
   a stuck phantom (jammed the OS scan; RETURN stuck = endless new-line loop). The
   momentary key-**release** pass in `MatrixKeyboardBase.NotifyScanned` was also
   capped at 8 columns — fixed to walk all columns.

5. **No `TextInput` override.** The BBC is a scanned-matrix keyboard
   (`IMatrixKeyboardMachine`), so live text comes through `QueueChar`, not
   `TextInput`. Overriding `TextInput` made shifted symbols arrive twice (the
   positional key *and* the queued char) — `*` and RETURN misbehaved.

6. **Floppy NMI is UNGATED.** The Acorn 1770 board wires /INTRQ | /DRQ straight to
   NMI. An earlier version invented "bit 4 = interrupt enable" / "bit 5 = reset"
   control bits that silently killed the NMI / reset the FDC mid-command.

7. **Control latch ($FE80) reads return `0xFE`, not the latched value.** The latch
   is write-only; reads return the floating SHEILA bus (`0xFE`). DFS reads `$FE80`
   to detect the disc interface — returning `0x00` made DFS conclude "no board" and
   silently refuse to initialise (no banner, `*DISC` = Bad command).

8. **DFS ROM must be the Model B build.** A "DFS 2.24" can be the **Master 128**
   build that drives the 1770 at `$FE24/$FE28` (= the Video ULA on a Model B) and
   hangs. Verify the ROM references `$FE84` (`84 FE` bytes as `LDA/STA`), not
   `$FE28`. The shipped `dfs.rom` is a Model B **DFS 2.26**.

9. **The display is the `BbcVideoOutput` composite, NOT the SAA5050.** The host reads
   `IGraphicsMachine.Display` once and renders from it forever, and at power-on the
   Video ULA control register is 0 → bitmap, not teletext. So `Display` MUST be a
   single stable composite that routes between the SAA5050 (MODE 7) and the ULA
   bitmap path each frame — a "return whichever chip is active" property can never
   match a host that caches the reference. The run loop calls `_video.RenderFrame()`
   (not `_teletext.RenderFrame()`).

10. **Video ULA palette stores the ONE'S COMPLEMENT of the physical colour.** A
    palette write `$FE21` stores `(value & 7)` but the displayed physical colour is
    `(value & 7) ^ 7`. Flashing entries (bit 3) swap to the un-complemented colour
    while the control flash bit is set. Don't "simplify" the XOR away — it inverts
    every colour. The decode table + flash logic are a faithful port of b-em
    `videoula_write` + `table4bpp`; verify against b-em, not intuition.

11. **The bitmap screen-address wrap is real hardware.** A display byte's address is
    `((ma << 3) | (sc & 7)) & 0xFFFF`, and if bit 15 is set the hardware subtracts
    `screenlen[scrsize]` (`{0x4000,0x5000,0x2000,0x2800}` indexed by system-VIA latch
    bits 4-5). Dropping the wrap corrupts the bottom of every scrolled screen.

12. **`SetSide` must be forwarded for double-sided discs.** The 28-pin WD1770 has no
    side-select pin, so `BbcAcorn1770Interface` drives the FDC head side from `$FE80`
    bit 2 via `WD17XXFDC.SetSide` (b-em `wd1770.c`: `curside = (ctrl & 4) ? 1 : 0`).
    Without it `.dsd`/`.adl` only ever read side 0. (Test-helper gotcha: the FDC clocks
    DRQ on a *monotonic* clock — a test that resets emulated-ns per command sends time
    backwards and the second command's DRQ never comes due; keep one rising clock.)

13. **Virtual-keyboard LED/decoration state is PUSHED from chip signals, not polled.**
    The caps/shift lamps come from the system-VIA addressable-latch outputs 6/7 (MAME
    `bbcb.cpp`) and the cassette lamp from `BbcCassette.OnMotorChanged`; the machine
    calls `SetIndicatorState` when those change. NEVER poll chip registers inside
    `TryGetIndicatorState`. The indicator/decoration plumbing lives on the SHARED
    `MatrixKeyboardBase` (`AddIndicator` / `AddDecorationKey`) — do not fork it per
    machine, and letter keys show ONE uppercase legend (no shifted-top duplicate). Do
    not run a formatter/reverter that rewrites `MatrixKeyboardBase.cs` mid-edit.

14. **Per-scanline capture: scanline 0 is SEEDED in `OnFrameComplete`, not `OnDisplayEnable`.**
    The CRTC fires the line-0 DISPEN rising edge INSIDE `StartNewFrame` (via `SetVDisplay(true)`)
    BEFORE it raises `OnFrameComplete`. At that instant the video's capture is still pinned at the
    previous field's max line, so the edge is bounds-ignored — then `OnFrameComplete` resets the
    capture and snapshots line 0 itself. If you "simplify" by capturing line 0 on `OnDisplayEnable`
    you either lose line 0 or shift the whole field down by one scanline. Equally: the
    `MC6845CRTC` presents a STALE `MemoryAddress`/`RowAddress` at the DISPEN edge (it refreshes on
    the next `Tick`), which is why the renderer derives `row`/`sc` from the captured line index and
    geometry, NOT from the live CRTC counters. Don't switch it back to reading `MemoryAddress` in
    the handler.

16. **BREAK (Pause) is a CPU-only SOFT reset, NOT the full `Reset()`.** A real BBC BREAK pulses only
    the 6502 RESET line; main RAM (and the resident BASIC program) survive, so the MOS takes its
    soft-break path (the program is unlinked but `OLD`-recoverable). Calling the machine's full
    `Reset()` (which resets every chip) makes the MOS run its POWER-ON init and `NEW` the program —
    that was the "BREAK deleted my code" bug (verified: full reset → `&028D`=01 + `0D FF` at PAGE;
    CPU-only → `&028D`=00 + `OLD` recovers). `SoftBreak()` clears only the machine-side keyboard
    latch + lamps (the 74LS259 RST behaviour) then pulses the CPU. CTRL/SHIFT+BREAK go through
    `ColdReset()` (full power-on, RAM cleared). b-em models F12 the same way (`m6502_reset`, not
    `main_reset`). Don't route Pause back through `Reset()`. Locked by `BbcBreakResetTests`.

18. **The per-scanline snapshot is only valid while the CRTC geometry is stable; on a geometry
    change it must fall back to the live full-frame path.** The snapshot latches geometry (columns,
    scanlines-per-row, screen-start `R12/R13`) once at the field top but reads screen RAM LIVE at
    render time. When a program changes mode / geometry / screen-start between the captured field and
    the render, the stale geometry decodes the freshly-rewritten RAM as garbage. Exile showed this
    "just when the game starts": the clean Superior/Acornsoft title (image 1) then a full-screen
    noise frame with the banner intact (image 2) as it cleared the title to build the f0-f7 menu.
    Confirmed by an A/B: at the transition frame the live (cold) path renders clean black, the
    snapshot path renders noise. FIX (`BbcVideoOutput.RenderBitmap`): use the snapshot only when
    `_readyCols/_readyScan/_readyDispStart` still match the live CRTC, else `RenderBitmapCold()`.
    Stable gameplay (constant geometry) keeps the per-scanline raster splits; transitions render
    cleanly. Locked by `BbcBitmapVideoTests.GeometryChangeAfterCapture_FallsBackToLiveState_NotGarbage`.

17. **MOS6522 Timer 1 one-shot/continuous is decided LIVE from ACR bit 6, not latched at arm.**
    Exile's water-line raster split rolled slowly down the screen because the OS armed System-VIA
    T1 in continuous mode (ACR `&60`) for the 100 Hz clock, Exile switched ACR to one-shot (`&00`)
    without re-arming, and the old `Timer` kept the latched continuous flag → T1 free-ran at 100 Hz,
    beating the 50.08 Hz field (2×20000 vs 39936 = 64 cyc/field). The game does its `$FE21` split on
    every T1 fire, so it drifted. FIX: `Timer.SetFreeRunning(bool)` called from the VIA `ACR` write
    so the mode tracks ACR live (matches MAME `6522via.cpp`). Only became visible after the
    per-scanline renderer (old final-state render hid all splits). Locked by
    `MOS6522TimerValidationTests.T1_AcrSwitchedToOneShotWhileRunning_StopsReloading`. CONFIRMED in
    real gameplay (2026-06-24): the roll is gone and Exile's water is steady. See
    `reference_mos6522_t1_live_acr` memory for the full cycle-level diagnosis.

15. **The CRTC character clock is gated on the Video ULA clock-rate bit (`$FE20` bit 4).** The run
    loop ticks the 6845 at 2 MHz in the high-frequency 80-column bitmap/text modes and 1 MHz in the
    40-column modes + MODE 7 (b-em gates its counter the same way with `ula_ctrl & 0x10`). This is
    required for the per-scanline capture: an 80-column field must complete ONE field per 50 Hz
    frame, or only half the scanlines get captured. The VIAs / ADC / sound stay at 1 MHz — don't
    fold the CRTC back into the 1 MHz `_chipCycleAccum` loop.

## Source layout

- `src/BBCMicroMachine.cs` — the machine: bus build, SHEILA wiring, IRQ merge,
  keyboard scan (`UpdateKeyboardScan` / `KeyUpdate` / `UpdateAddressableLatch`),
  run loop. Heavily commented.
- `src/BbcVideoUla.cs` — the Video ULA (`$FE20` control + `$FE21` palette): mode
  decode, 16-colour palette + flash, the b-em-faithful pixel de-interleave table.
- `src/BbcVideoOutput.cs` — the composite `IDisplayChip` (the machine's `Display`):
  MODE 7 via the SAA5050 + the CRTC-driven bitmap renderer, into one 640x500 buffer.
  Captures the Video ULA state per displayed scanline (off `MC6845CRTC.OnFrameComplete` +
  `OnDisplayEnable`) for raster splits; folds in the hardware cursor + R8 interlace
  addressing; cold force-renders fall back to a full-frame render (see fixes 14-15).
- `src/Upd7002Adc.cs` — the analogue-joystick ADC (`$FEC0`); the machine feeds it from
  the `MachineBase` joystick events and routes its EOC to system VIA CB1.
- `src/Sheila.cs` — `$FE00-$FEFF` I/O dispatcher (routes `$FE20-$FE2F` → ULA, `$FEC0-$FEDF` → ADC).
- `src/SidewaysRomBank.cs` — `$8000-$BFFF` paged ROM (ROMSEL `$FE30`).
- `src/BbcKeyboardMatrix.cs` — the 10×8 matrix (C64-style, display coords) + the
  virtual-keyboard layout: 3 standalone lamps (cassette / caps / shift-lock), exact
  key widths, the function-strip indent and SPACE/cursor placement. The shared
  indicator/decoration framework lives on `Chips.Base/MatrixKeyboardBase.cs` — keep
  it there (see rule 13).
- `src/BbcAcorn1770Interface.cs` — the WD1770 disc interface (control latch + NMI + `SetSide`).
- `src/BbcCassette.cs` + `src/UefParser.cs` — UEF tape.
- `src/BBCMicroMachineConfig.cs` — Model A/B (and the deferred B+/Master) config table.

## Where to pick up (priority order)

1. **Successors** — Model B+ 64K (shadow screen / ANDY), B+ 128K (sideways RAM),
   Master 128 (65C02 + ACCCON + CMOS RTC; note the Master 1770 is at `$FE24`).
2. **Econet** — 68B54 ADLC (`$FEA0`) + Econet-over-TCP (ANFS 4.21 already staged in `ROMs/`).

**DONE — cartridge insert.** `ICartridgeMachine` on `BBCMicroMachine` loads a `.rom` into the
highest free sideways socket (16 KB direct / 8 KB mirrored) and cold-reboots so the OS ROM scan
detects it (verified: a real boot records the service ROM's type at `&02A1+slot`). No built-ins
(DFS/ADFS arrive as `[MachineRom]` slots). The host (CartridgeWindow + drop router) is generic
over the declared `[CartridgeSupport]`, so no host changes were needed. `BbcCartridgeTests`.

**DONE — BREAK soft/hard reset** (see fix 16 below). **DONE — per-scanline bitmap rendering.** The bitmap path now captures the live Video ULA
state (control + 16 physical-colour palette + screen-size index) per displayed scanline as the
CRTC walks the field, so mid-frame raster splits (palette / mode / screen-size changes — status
panels, colour bars, smooth scroll) render on the right scanlines. See the hard-won-fix notes 14-15
below before touching it.

Smaller open items: Tube (`$FEE0`), serial ULA (`$FE10`) and the user/printer port are
stubs; DFS `SAVE` through the OS isn't explicitly tested (raw FDC writes are); the ADC
conversion latency is deliberately shortened (cosmetic — does not affect ADVAL).

## Reference material

- **b-em** sources (authoritative): `E:\Dev\Emulators\BBC\BBC-EM\B-emV2.2Win\src`
  (`6502.c` memory map, `sysvia.c` + `keyboard.c` keyboard, `wd1770.c` floppy).
- **tobylobster** MOS disassembly + ROM library: <https://tobylobster.github.io/>.
- SHEILA layout: <https://tobylobster.github.io/mos/mos/S-s3.html>.
