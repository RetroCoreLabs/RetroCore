# Open bug reports

Reported by Ronny, 2026-09-04. Newest reports get appended — this is the tracked list, so
nothing gets lost while they are worked one at a time.

Status values: `reported` (not looked at) · `diagnosed` (root cause known, not fixed) ·
`fixed` (with the test that proves it).

---

## B1 — C128: `SPRDEF` draws a garbled screen

**Status:** NOT A BUG — the editor draws correctly. Proved 2026-09-11 by reading the picture.
**Reported:** "commodore 128 basic command sprdef shows totally messed up screen. I assume its
related to memory or mmu config failure"

Measured headlessly: the command echoes at the prompt, and the sprite editor then draws
**nothing into the text page** — the screen is unchanged apart from the echoed `SPRDEF`. On
the real UI it appears as garbage, which fits the VIC being pointed at memory that is not the
editor's screen.

**The MMU hypothesis is disproved, and so is the "drawn to a page the VIC is not showing"
follow-up.** Measured 2026-09-11 with the full output:

  - `$D011` goes `$1B` -> `$3B` across the command. Bit 5 is BMM, so **SPRDEF switches the VIC
    into BITMAP MODE**. `$D018` goes `$15` -> `$79`: video matrix `$1C00`, bitmap `$2000` -
    which is exactly BASIC 7.0's hi-res screen.
  - The earlier reading of "VIC screen base = $1C00, NOT $0400" was a MISREADING. In bitmap
    mode that page holds colour nibbles, not characters, so dumping it as text shows nonsense
    whatever the machine is doing. The diagnostic now checks BMM first and refuses to dump a
    bitmap screen as characters.
  - There IS a picture: 2978 of 8000 bitmap bytes non-zero, all 1000 colour cells set.
  - The VIC renders it: 106 624 pixels, 3 distinct colours - light green border (45 792),
    with the 320x200 area split purple (32 256) and grey (28 576). Structured, not flat.
  - The VIC is the PRIMARY display; the VDC (`MOS8563`) is entirely black. So the host is
    showing the chip that has the picture, and this is not the host-side mix-up that B4 and
    B5 turned out to be.
  - The text page at `$0400` is intact throughout - banner, `READY.`, the echoed `SPRDEF`.
  - MMU CR `$00`, MCR `$B7`, RCR `$04`, IoMode `Io`, Mode `Native` - nothing unusual.

**Settled by rendering the bitmap and looking at it.** Every measurement above only said that
something was drawn; none could tell an editor grid from garbage, which was the whole question.
Printed one character per 8x8 cell, the bitmap at `$2000` is:

```
........................@
........................@          (21 rows)
........................@
@@@@@@@@@@@@@@@@@@@@@@@@@

  +++..+ ++++++.
```

A grid exactly **24 cells wide and 21 tall** - one cell per sprite pixel, which is precisely the
size of a C64/C128 sprite - closed by a solid column down its right edge and a solid rule along
its bottom, with the prompt line beneath. That is the SPRDEF sprite editor, drawn correctly.
A renderer producing a mess would not land on 24 by 21 by accident.

The legacy VIC was compared too, and it is not the difference: `MemoryUnit.cs` in
`Emulated.HW/MOS/Video/VIC-II/` and in `Chips.MOS/src/Video/VICII/` compute the c-access and
g-access addresses with identical arithmetic, including the BMM path's `CB13`-only masking.

Locked in by `Machines.C128/tests/C128SprdefEditorTests.Sprdef_DrawsTheSpriteEditorGrid`, which
asserts the grid's dimensions and borders rather than a register or a byte count.

REMAINING: if the UI still shows something wrong, the fault is in the host, not the machine -
same shape as B4 and B5. That needs Ronny's eyes on the window; there is nothing further to
measure from inside the emulator.

Diagnostic: `Machines.C128/tests/C128Go64AndSprdefDiagTests.Report_Sprdef_ScreenAndVideoState`.

---

## B2 — C128: `GO64` leaves a dead C64 (no cursor, no keyboard)

**Status:** FIXED 2026-09-04
**Reported:** "after executing command go64 it starts commodore64, but no blinking cursor, no
keypress is read (all keys ignored). assuming its hanging/crashed"

It is not hanging. Measured: mode goes `Native` → (GO64) `Native` → (Y) `C64` correctly, the
C64 KERNAL boots and prints `READY.`, and the CPU spins between **`$E5CD` and `$E5D1`** — the
KERNAL's wait-for-a-keypress loop, which is exactly where a healthy C64 sits at a prompt.

**Root cause direction: the 60 Hz IRQ is not being delivered to the CPU in C64 mode.** One
cause, both symptoms — the cursor blink and the keyboard scan both live in that handler.
CIA1's interrupt-enable reads `$83` (both timers armed), so the chip is configured; the
delivery path into the C64 personality is what to trace.

NEXT: check whether the jiffy clock at `$A0-$A2` advances after GO64 (it is incremented by the
IRQ handler — if it is frozen the interrupt never arrives), then follow the CIA1 IRQ line
wiring through the C64-mode switch.

Note the existing `C128Go64Tests` pass because they call `EnterC64Mode()` directly and only
check that the banner prints — neither exercises the typed-GO64 path nor interactivity.

Diagnostic: `Machines.C128/tests/C128Go64AndSprdefDiagTests.Report_Go64_TypedAtTheBasicPrompt`.

---

## B3 — Debugger hangs, then crashes, and takes the UI with it

**Status:** FIXED 2026-09-04 (hang). Crash unexplained — no crash log yet.
**Reported:** "loading debugger hangs for a while, then crashes, i assume threading issues with
debugger. i think this is for all machines. and in the end the retrocore ui crashed"

Most severe of the set: it affects every machine and kills the host, so it blocks using
anything else.

---

## B4 — CoCo 3: no display

**Status:** FIXED 2026-09-04
**Reported:** "the coco3 doesnt boot to a display, it hangs or something wrong with the
rendering"

Measured after a 3M-instruction boot: PC `$A7D5` (in ROM), and the active display `GimeVideo`
holds **47690 of 49152 pixels non-black with varied content** — a real picture — with
capabilities 256x192 matching the buffer exactly. The legacy VDG buffer is identical. It
renders, and keeps rendering on a further run.

So the emulation core is healthy and the problem lies between the machine and the window.

Ruled out: the 2026-09-04 scheduler migration. `ProcessTicks(n)` skip-ahead fires an
interval-1 device once per cycle within the batch, so the VDG gets exactly the ticks the old
hand-tick gave it.

Diagnostic: `Machines.Coco/tests/Coco3DisplayDiagTests.Report_Coco3_ActiveDisplayAfterBoot`.

---

## B5 — CP/M 2.2: black display

**Status:** FIXED 2026-09-04 (host-side)
**Reported:** "machine cpm 2.2 doesnt show anything in the display. its black"

`CPM80Machine` has **no display chip**, and its `[Machine]` attribute declares no
`ScreenWidth` / `ScreenHeight`. It is `IConsoleHost` only — a console/serial machine, like a
terminal session. A black framebuffer is the correct output for it.

The bug is that the host presents an empty display surface instead of the machine's console.
Same shape as B4 in that the fix is in the host, not the machine.

---

## B6 — cpuville Z80 (CpmZ80): very slow to show anything, ignores keys for many seconds

**Status:** FIXED 2026-09-04
**Reported:** "cpuville z80 starts but it very slow before something is shown, i dont know why.
and it doesnt care about keyboard input until many many seconds later"

Two candidate causes to separate: the CPU is genuinely being run too slowly (clock/throttle),
or the machine is running fine and the console input is not being drained promptly (a pacing
or threading problem). These have different fixes, so measure before changing anything.

---

## Cross-cutting note

Three of the six — B3, B4, B5 — are host-side rather than emulation-core faults. B4 and B5 are
proven so by measurement. That makes the host display/console layer, and whatever the debugger
does to it, the highest-value area to look at.

---

## B7 — Generic 8080: black screen, "not starting"

**Status:** diagnosed — working as built; UI/catalogue issue (same root as B5)
**Reported:** "generic 8080 is not starting - black screen"

`Generic8080Machine : MachineBase` — no `IGraphicsMachine`, no `IDisplayChip`, no
`IConsoleHost`, and no `ScreenWidth` / `ScreenHeight`. It is a bare CPU-validation harness with
**no output surface at all**, so a black window is the only thing it can produce. It is also
not "not starting": its suite is 17/17 green.

Not caused by the 2026-09-04 canonical-bus change; it never had a display.

---

## Pattern across B5, B7 (and the display half of B4)

**The host lists machines that cannot draw, and shows a blank window rather than saying why.**

- `CPM80` — console machine (`IConsoleHost`), no display chip. Needs its CONSOLE shown.
- `Generic8080` — no display and no console. A CPU harness; arguably should not be offered as a
  bootable "machine" in a graphical catalogue at all, or should show its register/memory state.

The generic fix is in the host: when a machine implements no `IGraphicsMachine`, present its
console (if it is an `IConsoleHost`) or an explanatory panel — never an unexplained black
rectangle that reads as a crash. `[Machine].ScreenWidth == 0` plus no `IGraphicsMachine` is
enough to detect this without instantiating anything.

---

## B6 root cause — FOUND (2026-09-04)

**It is not "CPU frequency too low" and it is not threading. No clock is DECLARED, so the host
guesses, and guesses low.**

`EmulationEngine.ComputeInstructionBudget` reads `machine.DeviceScheduler.CpuClockSpeed`. When a
machine has no DeviceScheduler it returns `FallbackInstructionsPerFrame = 17_000`
(`EmulationEngine.cs:58`) — about **1.0M instructions/sec at 60 fps**. A machine that declares
its clock instead gets `clockHz / 60`: a 4 MHz Z80 would get 66,667 per frame, roughly **4x
more**.

Worse, the cycle-pacing path is skipped entirely for these machines
(`if (clockHz <= 0.0) { TickOnce(); return 1; }` — `EmulationEngine.cs:693-699`), so the engine
cannot catch up after a slow frame either.

Both reported symptoms follow from that one cause: the guest executes several times slower than
real, so it takes several times longer to reach its serial-input poll — which is exactly
"very slow before something is shown" AND "doesn't care about keyboard for many many seconds".
Console input IS drained every frame (`TickOnce` calls `DrainConsoleInput`), so the input path
itself is not at fault.

**12 machines hit this fallback** — Accp, AppleI, AppleII, CPM80, CpmZ80, Generic6502/6809/68K/
8080/Z80, M68000, **Sun4c**. Sun4c is the starkest: a 20 MHz machine paced at ~1M instr/sec.
(AppleII is ~1.02 MHz, so the 17k fallback happens to be about right for it by coincidence —
which is why this has gone unnoticed.)

**Fix direction:** `MachineBase.CpuClockHz` was introduced on 2026-09-04 as the one declared
clock. The engine should prefer it and fall back to the scheduler, not the other way round:

```csharp
double clockHz = machine.CpuClockHz > 0.0
    ? machine.CpuClockHz
    : (machine.DeviceScheduler?.CpuClockSpeed ?? 0.0);
```

That fixes every machine that declares a clock without needing a scheduler. Machines still
declaring nothing (CpmZ80 among them) additionally need a real `CpuClockHz` — the cpuville Z80
board's rated clock, which is not currently anywhere in the source.

---

## B8 — Macintosh IIci: not booting to Finder

**Status:** DIAGNOSED 2026-09-04 — the machine is healthy; it has no boot disk and needs ~16 s

Worth noting it shows NONE of the three normal outcomes — not a happy Mac, not a sad Mac, not
the blinking floppy. That is itself information: the ROM is not reaching its boot-screen draw
at all, rather than booting and failing.

---

## B3 root cause — FOUND (2026-09-04): the UI thread waits on the emulation lock

**It IS a threading problem, as suspected — but a lock-contention one, not a race.**

The chain, all verified in source:

1. **Emulation thread.** `EmulationEngine.TickOnce()` takes `lock (_stateLock)` and calls
   `machine.Run(budget)` INSIDE it (`EmulationEngine.cs:879-911`). The engine lock is therefore
   held for the whole duration of a CPU slice — up to `MaxInstructionsPerFrame = 2_000_000`
   instructions.

2. **UI thread, 6-7 times a second.** Opening the debugger starts a 150 ms `DispatcherTimer`
   (`DebuggerWindowViewModel.cs:83-85`) whose tick calls `DapSession.Refresh()`.

3. **Refresh blocks on that same lock.** It wraps its snapshot in `_engine.Invoke(...)`
   (`DapSession.cs:216`), and `EmulationEngine.Invoke` is literally
   `lock (_stateLock) { action(); }` (`EmulationEngine.cs:371-382`).

So the thread that paints the window and handles input is made to WAIT on a lock held across
CPU execution, several times a second — and then, once it wins the lock, it holds it while
building registers, disassembly, breakpoints, stack, memory rows and a trace snapshot, which
blocks the emulation thread in turn. The two threads take turns stalling each other.

That is the hang, and it explains "for all machines" — nothing here is machine-specific.

**The crash is NOT yet explained.** No crash log exists (`CrashLog.FilePath` =
`%TEMP%\retrocore-crash.log`, absent), so I have no evidence for it and will not guess. Two
candidates to test: an unhandled exception on the UI thread inside the refresh (disassembling
at an odd PC, or a collection mutated while bound), or the OS killing an app whose UI thread
has been unresponsive too long. **Get a crash log first.**

Note "not working ANY MORE": this window is a recent rewrite — `MainWindow.axaml.cs:30-32`
describes it as "The new MVVM + Dock DAP debugger window (replaces the legacy code-behind
DebuggerWindow) ... during cutover". The legacy window polled at the same 150 ms but did less
work per tick, so the regression most likely arrived with the cutover.

**Fix direction — do not just shorten the timer.** The real defect is that a UI thread ever
takes the emulation lock. Either:
 - have the emulation thread publish an immutable snapshot at the end of its slice and let the
   UI read that lock-free, or
 - narrow the lock so `machine.Run()` is outside it and only state handover is inside.

The first is the smaller change and matches how the display already gets its frame.

---

# Fixes applied 2026-09-04

## B6 — FIXED: the host now paces from the machine's declared clock

Two changes:

1. **`MachineBase` seeds `CpuClockHz` from its own `[Machine(CpuClockHz = ...)]`** at
   construction. A machine that advertises a clock no longer has to ALSO assign the property.
   This alone fixed Sun4c, which declared 20 MHz on the attribute while nothing copied it into
   the property — so it was paced at the ~1.0M instr/sec fallback, about a twentieth speed.
2. **`EmulationEngine` prefers `machine.CpuClockHz`** and falls back to the scheduler, via a new
   `MachineClockHz(machine)` helper used by BOTH the cycle-pacing path and
   `ComputeInstructionBudget`. A machine with a declared clock but no scheduler now gets a real
   per-frame budget instead of the fixed 17_000.

Plus the two machines that declared nothing at all and are user-facing:
`CpmZ80` = 2 MHz (the cpuville board's rated clock — noted in the source as coming from the
board spec, not from this tree) and `CPM80` = 2 MHz nominal 8080.

Regression: `Machines.Base/tests/MachineClockDeclarationTests` — an attribute-declared clock is
reported; a machine declaring nothing still reports 0 (so the fallback stays reachable and the
gap stays visible); `EnableDeviceScheduler` keeps property and scheduler in step. 154 green.

Still on the fallback by choice: the pure CPU harnesses (Generic6502/6809/68K/8080/Z80, M68000,
AppleI, Accp). Giving those a clock would be inventing a number.

## B3 — FIXED (the hang): the UI thread no longer blocks on the emulation lock

New `EmulationEngine.TryInvoke(action, timeoutMs)` — `Monitor.TryEnter` instead of `lock` — and
`DapSession.Refresh` now uses it with a 30 ms budget, keeping the previous snapshot on screen
when the emulation thread is busy rather than blanking the panels.

The MUTATING calls in `DapSession` deliberately still use blocking `Invoke`: a dropped reset or
breakpoint would be a real bug, whereas a dropped observation is invisible.

Regression: `Hosting/tests/EngineTryInvokeTests` — runs when the lock is free; **reports failure
promptly when a thread is holding the lock** (the test hogs it for 5 s and requires TryInvoke to
return in under 1.5 s, so a blocking implementation fails loudly); ignores a null action.
57 green.

**The CRASH is still unexplained.** The hang is fixed, and it is plausible the crash was a
consequence of it (an unresponsive UI thread), but that is a guess and is not claimed. If it
recurs, `%TEMP%\retrocore-crash.log` should name the exception.

## B4 — FIXED: GimeVideo never signalled a new frame, so the host published none

`GimeVideo.RendersOnBufferRead` now returns `true`.

`GimeVideo` is a WRAPPER around the MC6847 VDG. In legacy mode it returns the VDG's
framebuffer, and the VDG sets ITS OWN new-frame latch — nothing ever set GimeVideo's. Since
`EmulationEngine.PublishOne` gates on `!RendersOnBufferRead && !HasNewFrame`, and `HasNewFrame`
on the wrapper was false on every read, the engine returned early **every single frame and
published nothing**. The machine rendered perfectly the whole time; the picture never left it.

Declaring `RendersOnBufferRead` is not a workaround, it is the truth: native mode calls
`RenderNative()` inside `GetDisplayBuffer`, and legacy mode delegates to a VDG that renders on
its own read.

The SDL host was unaffected because its blitter pulls every frame without consulting the latch
— the same reason this class of bug previously hid on the Mac Classic's MacVDC, as the comment
in `PublishOne` already recorded. **Two machines have now hit it; it is a trap, not a one-off.**

**Coverage gap this exposed:** `AvaloniaHostMachineBootTests` covered macclassic, macIIci,
macse, mac128, mac512, sun2, sun3 and tdv2215 — but NOT coco3, which is why this went unseen.
Pulling a chip's buffer directly proves the CHIP renders and proves nothing about whether the
host ever receives it. Only driving the real host path can.

`Coco3_DrawsThroughTheAvaloniaHost` added: coco3 now draws **9216/49152 px (18.8%) in 94 ms**.
Gate is 9/9; Coco suite 89/89.

**Worth doing next:** add the remaining machines to that gate. It is the only test that proves
a picture reaches the window, and most machines are still outside it.

## B5 / B7 — FIXED (host-side): a console machine now names itself instead of showing nothing

`ConsoleAutoAttach.AttachRenderer` writes one line into the VT100 terminal when it stands a
console surface in for a missing framebuffer — the machine's `DisplayName` and `Description`
from its own `[Machine]` metadata. CP/M 2.2 therefore opens with

```
[CP/M 2.2 — Minimal CP/M 2.2 machine for running 8080 diagnostic .COM files — no disk, no FCB, no CCP.]
```

which both proves the console is alive and explains why it is otherwise empty.

Measured through the real host: cpm80 went from **lit=0/215040** to **lit=1368/215040,
content=True**.

**A wrong first attempt is worth recording.** The banner was first emitted from the MACHINE, via
its console port. That broke `PrimaryConsole_EmitsEveryByteEmitted`, which asserts the console
carries exactly what the guest printed — and the test was right: injecting host text into the
guest's output stream would equally have corrupted any transport or script capturing a
diagnostic run. **The host may annotate its own window; it may not put words in the machine's
mouth.** Reverted, and done in the renderer instead.

Also note the timing trap found on the way: emitting from `Reset()` reaches nobody, because the
host attaches its console renderer AFTER resetting the machine.

B7 (Generic 8080) is only partly addressed by this. It is not an `IConsoleHost` either — it has
no output surface of any kind — so it still shows a blank window. It is a CPU-validation
harness; the real question is whether it belongs in a graphical machine catalogue at all.

Suites: CPM80 41/41, Cli.Hosts 72/72, CpmZ80 13/13.

## B8 — Mac IIci: diagnosed, and the machine is fine

Measured with `Diag_FullBoot_PicFirmware_WithScsi`, 850M steps, `hd1.img` mounted at SCSI ID 0:

```
SCSI block reads        = 2,543
highest LBA byte offset = 0x6FE600 (block 14323)
display                 = 59.50% non-black, 2 colours
first NON-GRAY display  = 400,000,000 steps  <-- a boot icon appeared
final PC                = 0x0006D240   (System code in RAM, not ROM)
no F-Line trap, no low-memory derail
```

So with a disk it boots: it reads the drive, loads System, leaves ROM and runs from RAM.

**Two things explain the report, and neither is a fault.**

1. **Nothing mounts a disk.** Neither `MacIIciMachine` nor the host calls
   `AutoMountFromDirectory` — verified, zero call sites. Starting the IIci from the UI gives it
   NO boot device, so it cannot reach Finder. `hd1.img` and `hd2.img` are sitting unused in
   `…\Machines\Macintosh\Media\HardDisks\`.
2. **It needs ~16 seconds of grey first.** The trajectory shows exactly 50.00% grey and ZERO
   SCSI reads until 400M steps; only then does an icon appear. At 25 MHz / 60 fps that is
   ~960 frames. `AvaloniaHostMachineBootTests` already carries the note "the Mac IIci genuinely
   needs ~16 s to draw".

That also explains "no happy Mac, no sad Mac, no floppy": all three are drawn AFTER the phase
the user was watching. A uniform 50% grey field is the pre-boot screen, not a crash — and it is
indistinguishable from one if you do not know to wait.

**What to change is host behaviour, not the machine.** A machine whose only boot path is a
mounted medium should say so rather than showing grey: either auto-mount the conventional image
from the declared `[MediaDirectory]` (the `AutoMountFromDirectory` convention already exists and
nothing calls it), or surface "no boot device mounted" the way the notice screen already can.

**Do NOT "fix" the 16 seconds by pacing it faster.** That is the machine doing real work —
memory test, MMU page-table build, ADB enumeration at the real 921.6 kHz PIC rate. See §7: the
Commodore LCD broke in exactly that way when correct-looking pacing was imposed on a machine
tuned around the old one.

## B2 — FIXED: IRQ is a wired-OR, and we were not treating it as one

`C128Machine.SetIrqSource` now keeps a per-source mask and drives the CPU from the OR.

CIA 1 and the VIC each called `SetCpuIrq` directly, which clears the CPU's IRQ
UNCONDITIONALLY — so whichever chip reported "not asserted" last wiped an interrupt the other
was still asserting. The 60 Hz interrupt never reached the 8502, and the cursor blink and the
keyboard scan BOTH live in that handler: one cause, both reported symptoms.

VICE models the same thing as a count — `interrupt_set_irq` keeps `pending_int[int_num]` per
source and clears the global IRQ only when `--nirq == 0` (`src/interrupt.h`).

Evidence, measured not inferred:
 - CIA1 register $0D went **$83 -> $00**. (That register is the interrupt FLAGS, not the mask —
   my diagnostic mislabelled it at first. $83 meant Timer A + Timer B latched and NEVER
   acknowledged; $00 means the handler now runs and acknowledges them.)
 - The jiffy clock at $A0-$A2 advances **33 -> 183**. That counter is incremented BY the IRQ
   handler, so it is proof of delivery rather than inference.
 - Typing PRINT after GO64 now echoes on the C64 screen.

Regression: `C128Go64Tests.C64Mode_IsInteractive_TakesInterruptsAndAcceptsKeys` asserts the
jiffy clock advances AND a key echoes. The pre-existing GO64 tests could not catch this: they
call `EnterC64Mode()` directly and only check the banner, which prints before any of it matters.

**The C64 carried the identical pattern** and has had the same fix applied (`C64Machine`). It
was latent there — a second source has to toggle for it to bite, which needs a raster interrupt
in use — so that is a closed latent fault, not a reported one.

## B1 — SPRDEF: root cause found, fix applied, VISUAL CHECK STILL NEEDED

`VicFetch` applied the C64's character-ROM shadow — `(addr & 0x7000) == 0x1000` — in BOTH modes.
SPRDEF puts its editor screen at **$1C00** with a redefined character set (measured after the
command: `$D018 = $79` -> screen base $1C00, char base $2000, and it sticks). That lands inside
the window, so every screen-matrix fetch returned FONT BYTES instead of screen codes and the VIC
drew the character generator as if it were text — "totally messed up screen".

VICE treats the window as a per-machine option, not a constant
(`vicii_set_chargen_addr_options`), and its C128 chooses per mode (`src/c128/c128mem.c`,
`mem_update_config`):
 - C64 mode: mask $7000, value $1000 — the familiar C64 shadow.
 - native, CHAREN set: mask $FFFF value $FFFF — a pair that can NEVER match, so no shadow.
 - native, CHAREN clear: the narrower mask $3000, value $1000.

`C128Machine.IsCharGenWindow` now implements exactly that. In the real SPRDEF scenario CHAREN is
set (`$01 = $35`), so the no-shadow branch is the one that fires.

**Measured effect:** SPRDEF repaints **35,895** pixels with the fix versus **59,351** without —
the change is real and in the expected direction (the buggy version churns more of the screen
because it is rendering font bytes as noise).

**NOT yet confirmed to LOOK right.** A pixel count cannot tell a sprite grid from tidy-looking
garbage and there is no reference image here. Ronny needs to open SPRDEF in the UI.

### Two testing traps hit while verifying this — both worth remembering

1. **The first regression test passed WITH THE BUG STILL PRESENT.** It asserted only "some
   pixels changed", and the blinking cursor satisfied that on its own. A check that cannot fail
   is worse than no check. The rewritten version needs more than 20 character cells' worth of
   change, which separates a cursor (64 px) from a repaint.
2. **Poking `$D018` directly does not stick.** The KERNAL's 60 Hz IRQ rewrites it every frame —
   read back `$15`, not the poked `$79` — so a synthetic test that moves the VIC by hand is
   measuring nothing. Only running the real `SPRDEF` command puts the VIC where SPRDEF puts it.

---

# Host draw gate — extended 2026-09-05

The gate (`UI.RetroCore.Tests/AvaloniaHostMachineBootTests`) went from **9 machines to 39**.
Everything below is measured through the real Avalonia host, not through a chip buffer.

## The gate's content test was wrong, and had to be fixed first

It required 500 pixels lit AND 500 dark, where "lit" meant any non-black pixel. That silently
assumed **light on a black ground** — true of the Macs, the Suns and the TDV-2215, which were
the only machines it covered, and false in both directions elsewhere:

 - a booted **C64** lights 89-100% of its pixels, because its background is BLUE. It read as a
   uniform field and would have been rejected.
 - a booted **Apple IIe** shows 114-127 lit pixels — a blinking cursor, nothing else. Under the
   500 floor it would have been rejected too.
 - a booted **Commodore LCD** is 100% lit with 2 780 darker pixels of text. Rejected as uniform.

Three working machines thrown away by a palette assumption. This is the same mistake the file
already recorded one layer up, where a 2%-98% lit RATIO threw away the Sun-3's dark-on-white
PROM banner.

**Now:** `CountNonModal` counts pixels differing from the frame's most common colour. A uniform
field scores zero whatever colour it is, and no assumption about polarity or palette is needed.
The bar is 64 pixels — one character cell — chosen because a booted Apple IIe legitimately shows
only 114.

**Also added: a 1 s settle window.** Every Apple II variant publishes 19 200 pixels of structured
POWER-ON RAM GARBAGE on its first frame and only then settles to its real screen. Without the
window a machine whose CPU never ran could pass on the contents of uninitialised memory.

## What the gate does and does not prove

It proves **a picture reaches the window** — the bug class that hid the CoCo 3 and the Mac
Classic's MacVDC. It does **not** prove a machine booted: it stops at the first frame with
content. The Atari ST is the clearest case (below).

## Newly covered and drawing (25)

appleii, appleii-clone, appleii-jplus, appleiie, appleiie-enhanced, appleiiplus, applei, atarist,
megast, bbcmicro, bbcmicroa, bbcmicrobplus64, bbcmicrobplus128, bbcmaster128, c64, c128,
commodorelcd, coco1, coco2, dragon32, dragon64, pcat286, tiki100, zxspectrum, zxspectrum128,
zxspectrumplus.

**Atari ST — Ronny was right and my first measurement was wrong.** I recorded it as an almost
uniform white screen. It was mid-boot: solid white (255 408 lit) until **18 s**, stepping to
242 580, then 232 249, then **134 296 at 26 s** where it stays — the GEM desktop. Mega ST gets
there in **8 s**. My 25 s survey budget plus the gate's stop-at-first-content hid the whole
thing. The lesson is the survey's, not the machine's: **a budget shorter than the boot cannot
tell "does not boot" from "not finished yet"**, and stopping at the first content-bearing frame
means the reported number is the START of the boot, not the end of it.

## Newly covered and FAILING on purpose

Left red rather than skipped, so the gap stays visible.

 - **sun4c — publishes NO FRAME AT ALL.** Not a black frame; none. Same class as the CoCo 3
   fault (`GimeVideo` never signalled a new frame, so `PublishOne` returned early every time).
   **This is the third machine in this class and the reason the gate was worth extending.**
 - **sun4m** — 786 432-pixel frames arrive and are entirely black. Publish path fine; the
   machine is not drawing. A different fault from the Sun-4c despite looking alike.
 - **pcat386** — 128 000-pixel frames, entirely black. The 286 draws its POST on the same
   display path, so the wiring works and this is the 386 machine. (Resolved 2026-09-06: the
   Bochs rombios needs `CPUID`, so it moved to the new `pcat486`, which boots DOS; `pcat386`
   now ships without a BIOS until a real 386 BIOS is staged, so black is expected there.)
 - **appleii-original** — host raises a missing-ROM notice: no `apple2o.rom` / `apple2.rom` /
   `appleII.rom` / `intbasic.rom` in the AppleII ROMs folder. Not an emulation fault.

## Two machines flipped when the metric changed — both had to be chased down

A metric change that moves machines in BOTH directions cannot be accepted on a green count.

**TDV-2215 went red, and that one was mine.** Its true steady state after 1.1 s is a blinking
cursor of **8 pixels**, alternating 8 and 0 for as long as you watch. It had been passing on the
55 530-lit flash from its power-on self-test at 571 ms — which the new 1 s settle window
(correctly) skips. So the machine was always fine and the old pass was accidental.

Fixed by accepting **a picture that MOVES** as content, alongside the pixel count. That is
stronger evidence than any threshold: a screen that changes proves the guest is running AND that
its output reaches the host. It costs nothing, because a static garbage field still cannot pass
through it.

**mac128 / mac512 went green, and that one is NOT a regression — it is a question.** They used
to fail on a missing-ROM NOTICE. Measured now: `notice=False`. No notice is raised any more, so
whatever the host does about their ROM has changed. What they draw is a field of **58 368 pixels
that never changes across 20 s** — the raw-RAM stripes this file already predicted for them.
Compare `macclassic`, which really does boot: it oscillates 87 767 / 87 806 / 87 815 continuously.

**The gate now passes them, and cannot tell that field from a boot.** It was never a boot gate —
it stops at the first qualifying frame. Their notes say exactly what was measured. Whether the
vanished ROM notice is itself a bug is OPEN and is Ronny's call.

## Final state

**35 pass, 4 fail** (39 tests). The four are `appleii-original` (ROM genuinely absent),
`pcat386`, `sun4c` and `sun4m`.

`applei` and `tdv2215` both pass through the moving-picture clause with 23 and 8 pixels
respectively — blinking cursors. Under pixel count alone BOTH would be red, and both are working
machines. That clause earned its place.

## Runtime

A failing machine spends the full 90 s budget, so the fixture is slow — it is `[NonParallelizable]`
and now has 7 deliberate failures (these 5 plus the pre-existing mac128 / mac512 missing-ROM
pair). Worth knowing before running it casually.

---

# B9 — Macintosh SE: white screen, and RetroCore becomes unusable

**Status:** FIXED 2026-09-06
**Reported:** "The macintosh SE just crashes (white screen) so that is even a bigger bug - and it
also seem to have crashed retrocore (i cant power off htis se machine or load another machine or
even quit retrocore)"

Two separate faults wearing one coat, and the second was the serious one.

## The freeze

Reproduced in a test: driving `macse` through `RetroCoreHost` aborted the test host
("Test host process crashed" — actually a hang that vstest eventually killed). A new lock-free
phase counter said where:

```
phase=cpu-slice phaseMs=3014
phase=cpu-slice phaseMs=6020  ...  21047
```

`machine.Run()` was entered and NEVER returned, and it ignored a stop request — so it was not in
the Run loop's own batch loop, it was stuck inside a single instruction. The engine holds its
state lock across a tick, so power off / machine swap / quit all waited on that lock for ever.

**Root cause: `DiskEmu.is_drive_number_free`.** It walks the Mac drive queue at `$0308` — a linked
list in GUEST memory whose links are whatever the guest wrote — with `while (e != 0)` and no
bound. A corrupt or circular chain spins for ever. `FindFreeDriveNumber` had the same shape,
counting upwards with no bound while the walk kept answering "taken". Both are bounded at 64 now.

With the bound the SE completes cleanly AND its screen advances: 175 104 lit (white) → 145 920 →
114 912 with 60 192 pixels of content, where before it sat frozen on white.

**Two wrong theories were measured and discarded first**, both recorded because they looked right:
 - "the slice runs long and starves the UI lock." The SE's slice is 25 to 42 ms standalone —
   normal. The fairness hardening added for it PASSES with the fix removed, so it is kept as
   correct bounded fairness and is NOT claimed to have fixed anything.
 - "the machine faults every tick." It does not fault at all; 1200 slices ran clean standalone.

## The host fail-safe (asked for separately)

"even a fucked up emulated machine needs to be able to be killed. or turn itself off and we gain
control of the UI"

 - a **watchdog thread** supervises the emulation thread, reads lock-free counters only, and past
   two seconds in one tick phase asks the machine to stop. Checking for an overrun AFTER a slice
   returns cannot catch this, because the slice never returns.
 - **`RequestMachineStop()` takes no lock.** The one operation whose job is rescuing a stuck
   machine must not wait on the thing that is stuck.
 - **`CurrentTickPhase` / `CurrentTickPhaseMs` / `CurrentRunSliceMs`** report where the emulation
   thread is, lock-free, so a frozen UI can still answer "stuck where". This is what found the bug.

**Honest limit, recorded in the code:** the watchdog cannot rescue a machine stuck inside a single
instruction, because nothing there tests the flag — it can only report it. That is exactly why the
SE ALSO needed the real fix in DiskEmu. A guest must never be able to make host code loop for ever.

Regression: `Hosting/tests/EngineControlFailSafeTests`. Each test was checked to FAIL without its
fix; `AMachineWhoseSliceNeverReturns_IsRescuedByTheWatchdog` hangs for ever with the watchdog
disabled, which is the reported bug exactly.

---

# B6 REVISITED — the real cause was a sleep in the guest's own console poll

**Status:** FIXED 2026-09-06
**Reported (again):** "CpuVille Z 80 runbs the cpu at 15Khz ?? is that for real ? its fucking slow"

It was real, and worse than reported. Measured with no host and no threads:

```
slices=1  wallSeconds=172.08  instructions=33333
instructions/sec = 194
effective clock  = 1.8 kHz   (rated 2000.0 kHz)
```

ONE 33 333-instruction frame slice took **172 seconds**.

"Machine is slow" and "gauge is broken" need opposite fixes, so the readout was checked first:
`CpuZ80` calls `AccountInstruction` on every path, so the cycle counter the engine reads was
honest. The machine really was that slow.

**Cause: `Thread.Sleep(1)` on the 8251 status-read path** (port `0x03`), added with the comment
"yield so RxRDY-poll loops don't peg the host CPU". CP/M polls console status continuously while
waiting for a key — at the `A>` prompt that is essentially all the time — and a poll loop is a
handful of instructions, so the guest paid a millisecond every few instructions. `Thread.Sleep(1)`
on Windows is really 1 to 15 ms.

Removing it: **194 → 7 845 999 instructions per second.** Nothing gets pegged, because
`EmulationEngine`'s run loop already sleeps out the remainder of every frame. **Pacing belongs to
the host loop; a device register read is the wrong place for it.**

**CPM80 carried the identical idiom, comment and all**, in BDOS `C_STAT` and in the non-blocking
half of `C_RAWIO`. Fixed there too rather than left for the next report.

**This corrects the earlier B6 entry above.** That one answered the same machine's "very slow /
ignores keyboard" report by declaring its clock so the host stopped guessing a low budget. That
was a real fix, but it was not THIS one, and it left the dominant cause in place. A plausible fix
that improves the symptom is the easiest way to stop looking too early.

Both blocking console reads now test `StopRequested` as well as their shutdown flag — they block
inside `Run`, and no watchdog can rescue a loop that never checks.

Regression: `CpmZ80ThroughputTests` requires more than 200 000 instructions per second, a floor
between the broken 194 and the fixed 7.8 million.

## Related: the blank "— MHz" readout

`EmulationEngine.RatedClockHz` read the `DeviceScheduler` alone and returned 0 whenever a machine
had none — the normal shape for CpmZ80 and CPM80, which declare `CpuClockHz` on their `[Machine]`
attribute and enable no scheduler. It now uses the same precedence the pacing path already used:
declared clock first, scheduler as fallback. Separate from the throttling above: that was the
machine really running slowly, this is only the gauge.

---

# Still open, and needing Ronny

 - **B1 SPRDEF** — fix applied and measured; a pixel count cannot tell a sprite grid from tidy
   garbage. Needs a look in the UI.
 - **mac128 / mac512 run the Mac PLUS ROM.** `MacRomLoader.GetExpectedChecksum` maps both to
   `CHECKSUM_MAC_PLUS_V3`. That explains the reports exactly: mac512 reaches the 50% grey and
   stops, mac128 sits at a different 33.3% pattern and never moves, because a Plus ROM sizing RAM
   on a 128 KB machine has no configuration it can accept. They also no longer raise the
   missing-ROM notice that used to fail them in the draw gate. Whether to source real 64 KB ROMs,
   or to stop offering these two models, is a decision.
 - **sun4c publishes no frame at all** — and it is THREE stacked faults, not one. Diagnosed
   2026-09-06:
   1. `Sun4cMachine` did not implement `IGraphicsMachine`, so the host — which finds a display
      via `machine as IGraphicsMachine` — never asked for one, and `_display` cached null at
      attach. FIXED: the machine builds a real bwtwo / cgthree / cgsix for every catalogued
      variant and now exposes it.
   2. The display chip is NEVER TICKED. `SunCgThree.Tick()` is what sets `_hasNewFrame`, and
      `Sun4cMachine` has no `RegisterDevice` call for the display, so the latch is never set,
      `PublishOne` returns early every frame, and no frame is ever published. STILL OPEN — and
      fixing (1) alone changes nothing, which is why the gate test is still red.
   3. `Sun4cMachine` calls `EnableDeviceScheduler` nowhere at all, so there is no scheduler to
      register the display with. That is the actual blocker for (2), and it is a structural
      change to a machine with its own port status — Ronny's call, not one to make in passing.
 - **sun4m** publishes 786 432-pixel frames that are entirely black. Checked 2026-09-06: it
   ALREADY implements `IGraphicsMachine`, so its frames genuinely arrive and the host wiring is
   fine — this is the machine not drawing, i.e. a boot problem. A different fault from sun4c
   despite looking identical from the gate.
 - **pcat386** publishes entirely black frames. It shares `PcAtMachineBase` with pcat286, which
   draws its POST on the same display path, so the display wiring is fine and the fault is in the
   386 itself. RESOLVED 2026-09-06 by the CPU.Intelx86 session: three CPU fixes (32-bit EIP fetch,
   cached segment base in real mode, IDT fault escalation) and a new `pcat486` for the Bochs
   rombios (it needs `CPUID`). `pcat486` boots PC-DOS; `pcat386` has no BIOS until a real 386
   BIOS is staged. See `src\docs\pcat386-boot-plan.md`.
 - **Mac IIci is compute-bound, not mis-clocked.** It declares 25 MHz on both the attribute and
   the property; 25 MHz / 60 fps = 417k instructions per frame, which lands at about 12 fps —
   the reported 13. The grey phase before the floppy icon is real work, not a stall.

---

## B9 — TDV-2215: Backspace acts like the left arrow, Insert and the Page keys do nothing

**Status:** two fixed, one is the real machine's behaviour, 2026-09-06
**Reported:** "it seems that key backspace sends left arrow and insert key does nothing. page up
or down doesnt send anything"

Settled against the manufacturer's own key table: layout code **129903**, in "Keyboard
Layout-Definitions 961299 -3-.txt" beside the keyboard ROM in the TDV-2200 hardware archive at
`$RETRO_HARDWARE\Tandberg\TDV-2200\ROM-Files\TDV-2200 Keyboard 4076\`.

 - **Page Up / Page Down: FIXED.** Neither was in the table, because this keyboard has no Page
   keys. It has C47 ROLL UP (key code 0x0C) and C49 ROLL DOWN (0x17), and the firmware passes both
   straight to the host; the two PC keys now press those.
 - **Backspace: not a bug.** The keyboard sends 0x08 for E13 Backspace and 0xB4 for B47 Left, and
   the FIRMWARE puts 0x08 on the line for both. Measured one key at a time on an online terminal:
   Back 08, Left 08, Right 18, Up 1C, Down 0B. The other three arrows keeping distinct codes is
   what shows this is a translation in the ROM and not a mapping accident. A real TDV-2215 cannot
   tell a host the difference either.
 - **Insert / End: no such key.** Layout 129903 has DEL CHAR, ER LINE and ER PAGE and no insert
   key at all. The other TDV-2215 keyboard (layout 129221 on keyboard 961292) does have INSCHAR,
   INSLINE, DELLINE and DELCHAR — and pressing those codes through this firmware produces nothing
   on the host line, and nothing on the screen of a local terminal either. Fitting that layout
   would buy a dead key with a new code, so both keys stay silent.

Two things fell out of the verification and are also fixed:

 - **Ctrl sent one byte too many.** Bit 4 of a key's flags was read as "prefix this control code
   with 0xFF", so Ctrl+P1 went out as `FF 81`. On the 961299 keyboard that carries layout 129903
   bit 4 is the CAPS bit, and its ROM's `ProcessKeyWithCTRL` reads the control table and transmits
   the single byte. The 0xFF-prefixed codes belong to the later ND-320 layout 531300, on a
   keyboard this terminal does not have. Affected Ctrl with P1-P8, BREAK and PRINT.
 - **U67 was a bad paste** — 4096 bytes copied from the character generator U63, where the real
   74S471 holds 256. Nothing read it, so nothing failed, and it had sat there for months looking
   like data to trust. Every ROM image in the package is now pinned to its dump by size and
   checksum (`Tdv2215RomImageTests`); all seven match, U63 included, which also settles the
   underscore: glyph 0x5F is lit on all sixteen rows **on the real chip**, so the solid block the
   terminal draws is the hardware's and there is nothing on our side to patch.

Tests: `Tdv2215SpecialKeyDiagTests` (2 regression + 3 diagnostics),
`CtrlWithAFunctionKey_SendsOneByte_WithNoPrefix`, `Tdv2215RomImageTests`. Suite 86/86.

---

## B10 — TDV-2215: "ERROR NO.:13" whenever the serial port is connected at switch-on

**Status:** FIXED 2026-09-06
**Reported:** "if i connect the serial port and boot the tdv it failes with error 13. I assume the
self test - loopback or some shit fails because loop back is not working correct then"

Right on both counts. The power-on line self test at ROM 0x0C38 clears /BAC (control port 2 bit 6)
to loop the line interface back on itself, writes WR5 with DTR and then RTS and reads the status
port back (a miss is error 0x12 at ROM 0x0CA4), then transmits 0x55 and 0x2A on channel A and reads
each one back. Nothing coming back is error 0x14 at 0x0CA9; **the wrong byte coming back is error
0x13 at 0x0CAE**. The number is shown in hex.

Our /BAC fed the transmitter into the receiver and left the outside line connected to both, so a
host that was already talking had a character of its own in the receiver when the firmware read
back what it had just sent.

The fix is in the adapter, where it belongs: `Z80Sio2ChannelConsole.LineLoopback` disconnects the
line in both directions — the host's bytes wait in the port's ring rather than reaching the chip,
and the test's own bytes do not go out on the line. The machine drives it from a new
`TdvControlPorts.OnLineLoopbackChanged`. Nothing the host sent is lost: it is delivered when the
test lets go.

**Worth remembering:** the error number was first read as decimal, which pointed at the setup-table
walk at ROM 0x0B63 (its number is the failing record's address less 0x50, so 13 would be the record
at 0x5D). Reading RAM 0x5E03 after a reproduction settled it — that cell held 0, so the table walk
had not run, and the number was hex. The claim "0x19 shows as ERROR NO.: 25" in
`DOCS/TDV2215_ER3400_EAROM_ANALYSIS_2026-09-02.md` section 6 is wrong for the same reason.

Regression: `Tdv2215LineSelfTestTests` (a host talking through the whole power-on test, the held
bytes arriving afterwards, and the no-host case beside it), plus
`LineLoopback_holds_host_bytes_out_of_the_chip_and_releases_them_afterwards` and
`LineLoopback_keeps_transmitted_bytes_off_the_line` on the adapter.

---

# Session of 2026-09-06 — what was fixed, and two things I got wrong

## Fixed

**Mac SE was booting a Mac II ROM.** `TryLoadRomFromDirectory` chose by SIZE, and the ROM folder
holds two 256 KB images — `97221136 - Mac II FDHD…` sorts before `B2E362A8 - Mac SE.ROM`. A ROM
for different silicon does not fail loudly, it hangs the CPU. The SE retired **zero** instructions
through the host while running 39 M clean standalone. Checksum now decides; SE went 0 → 901,080
instructions and 0% → 100% of its rated clock.

**The draw gate could not tell.** It asked only whether a picture had content, and the SE's frozen
power-on pattern carries 29,184 such pixels — a machine that never executed passed cleanly. It now
requires **retired instructions**. A first version also accepted "the picture moved"; the SE went
straight back through, because its `changed` flag came out False one run and True the next. An
escape hatch a dead machine can take at random is worse than no check.

**Compact Macs had no mouse at all.** `IPointerInputMachine` was never implemented, so the host had
nothing to call. Legacy's quadrature path is restored exactly: PB4/PB5 lines, PB3 active-low button,
DCD phase carrying direction, one step per 2000 ticks, ±40 clamp. A stepper that returned early when
idle also swallowed the BUTTON — that reads as "the OS ignores the mouse", not as a mouse fault.

**Most of the catalogue ran several times too fast.** The frame budget was computed in CYCLES and
spent as INSTRUCTIONS. cpmz80 932%→99%, atarist 523%→100%, appleiie 400%→99%, Macs ~300%→~99%. The
engine now measures cycles retired per unit requested and scales the next frame by it. **Side
effect: pcat386 started drawing** — gate 35/4 → 36/3.

**68K counted no cycles.** `FastMode` defaulted true while its own comment said false, so
`CYCLE_ACCURATE` was never defined and every 68K machine had no speed reading (also the "— MHz").
Cost of switching it on, measured back-to-back on the same load: ~4–7%.

**Watchdog parked machines silently** — auto-run cleared, one line in the log, nothing on screen.
It now raises a notice and exposes `WatchdogTripped`.

**VDC rendered 985 frames a second** instead of the 60 it advertises (ticked at the CPU clock). Real,
and fixed — but see below.

## Two things I got wrong, kept here on purpose

**"The C128 runs at 15% of real time" was a Debug build.** I reported it four times and hunted it.
In Release the C128 reaches **215%** of its rated clock (C64: 352%). There was never a bug. Every
"% of real time" figure from that survey is Debug-pessimistic; ratios between machines still hold,
which is why the pacing fix stands — no build configuration makes a machine outrun its own clock.
The VDC fix above came out of that hunt and did NOT move the number.

**My first pacing fix was backwards** — it topped frames UP when the machines were running OVER.
Re-measuring caught it; re-reading the code would not have.

## Still open

 - **sun4c publishes no frame at all.** Three stacked faults: `IGraphicsMachine` (fixed), the
   display chip is never ticked, and the machine has no `DeviceScheduler` to tick it with. The
   third is structural and is Ronny's call.
 - **sun4m draws pure black while retiring 266 M instructions.** It runs hard and renders nothing,
   so this is the machine, not the wiring. Its own `Sun4mDisplayDiagnosticTests` crashes the test
   host after ten minutes, so this needs a session of its own.
 - **Mac SE boots none of the four disk images**, even with the correct ROM now loading. That is
   the unfinished bring-up at `MacClassic/TODO.md:90`, not the ROM bug.
 - **Mac IIci boot-to-Finder** never answered — the run was interrupted.
 - **Do the Macs boot in the real UI?** `Machines\Macintosh\config.json` now mounts
   `SystemTools.img` on floppy:0 and `hd1.img` on scsi:0. Unverified: the headless harness cannot
   paint the emulator surface (its 60 Hz `DispatcherTimer` never fires under the headless clock),
   and a control capture of the C64 came out just as black as the Macs, which is what proved the
   harness rather than the machines was at fault.
