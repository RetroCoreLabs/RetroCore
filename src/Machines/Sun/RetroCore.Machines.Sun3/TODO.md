# Sun-3 machine port — TODO

```status
package: RetroCore.Machines.Sun3
phase: 9 -- SunOS 4.1.1 boots to multi-user login
boots: YES -- Sun-3/60 boots SunOS 4.1.1 all the way to multi-user `login:` prompt (verified 2026-05-22, hostname "italy")
tests: 246 passing, 0 skipped (+ 4 new in Devices.SCSI = 165 there; bwtwo1 phantom fixed at 079821888)
blocker: none for keyboard. Keyboard input verified reaching guest at `login:` (2026-05-27); F11/Stop-A (L1-A) wired end-to-end and locked by `Sun3MachineInputTests.KeyDown_F11_QueuesSunL1Scancode_ForStopAAbort` (2026-06-05). Keyboard default flipped to ASCII (Typewriter); `kb.queue` works in both modes via mode-independent `InjectText` (2026-05-28).
```

**Status:** **SUNOS 4.1.1 MULTI-USER LOGIN REACHED.** Sun-3/60 + the 1 GiB SunOS 4.1.1 root image at `test-fixtures/HD0.sun360.sunos-4-1-1.img` autoboot all the way through PROM cold boot, bootblock load, vmunix relocation + locore.s init, device probe (sd0-sd6, zs0-zs1, le0, bwtwo0+bwtwo1), root mount on sd0a, fsck, rc.boot, rc.local. Kernel runs to multi-user `login:` prompt under hostname "italy".

**Wave:** PROM cold boot ✅ (2026-05-18). SCC console adapter extracted to `Adapters.Console.Zilog` ✅ (2026-05-19). Sun keyboard reset-response handler (Type-4 ident) ✅ (2026-05-22) — PROM no longer prints "no keyboard found". SCSI hdd storage slot wired (FileBackedScsiStorage + StorageSlotRegistry) ✅ (2026-05-22). **INTS_ENAB gate fix on IPL-7 clock NMI** ✅ (2026-05-22, commit e8d447fb2) — unblocked vmunix from NMI storm. **MC68881 FPU attached to CPU** ✅ (2026-05-22, commit 2935c50e6) — unblocked vmunix trap-entry's fsave/fmovem context save. With both fixes in place SunOS 4.1.1 boots to multi-user. Next: keyboard input wiring from multi-user prompt, bwtwo1 phantom suppression, then SunView smoke test.
**Wave (cont):** **Z8530 RR2 "no interrupt pending" fix** ✅ (2026-05-27) — `Z8530SCC.ReadRegister2` now returns status code `011` (special-receive/no-int) instead of `000` (Ch B Tx) when nothing is pending, matching real silicon + MAME `do_sccreg_rr2`; also dropped the IP-clear-on-RR2-read. Plus `Sun3Machine.OnCpuInterruptAcknowledged` no longer fabricates a console `InterruptAck` (Sun-3 IPL-6 is autovectored). Fixes the IPL-6 interrupt storm that hung the keyboard after `console.show ttya → type → console.hide` (SunOS `zslevel6intr` was serviceing a phantom Ch B Tx forever and never polling for the real console-RX interrupter). Validated end-to-end via retrocore-cli MCP (keyboard echoes after the cycle; IPL-6 acks 30-80K→~10); regression test `Z8530SCCTests.ReadRR2_OnChannelB_NoInterruptPending_ReturnsSpecialReceiveNullCode`.
**Briefing:** `src/docs/architecture/sun3-machine-port-briefing.md`
**Boot reference:** `src/docs/sun3-prom-boot-reference.md`
**CPU dependency:** `RetroCore.CPU.MC68K` ✅ on master
**Owner:** unassigned
**Last update:** 2026-05-19

> **The prose below this line was stale and has been corrected (2026-09-02).** It described
> a package that could not boot, which has not been true for months, and it contradicted the
> status fence directly above it. Everything it called a blocker is done:
>
> - the FC=3 chip wrappers exist (`src/Mmu/Sun3{Segmap,Pagemap,Context,Enable}Register.cs`,
>   `Sun3IdpromChip.cs`);
> - the PROM is real, not a `0xFF` placeholder — it comes from the checked-in
>   `test-fixtures/sun3-media.zip` and from the machine ROM folder at runtime;
> - `Sun3_60BootTests` is a plain `[Test]`, not `[Ignore]`d.
>
> **Measured 2026-09-02:** 264 tests pass, 0 fail, 0 skipped (5 further `[Explicit]`
> diagnostics are not run by default). Through the Avalonia host the machine paints its
> PROM banner — 1 026 569 of 1 036 800 pixels lit in 6.9 s, dark text on white.
>
> **Two real things remain, both recorded below.**

The Sun-3 package is structurally complete — `Sun3Machine` with 7 configIds, the `Sun3MMU`
plug-in from `Chips.Sun`, variant tests, perf gate, README + CHANGELOG, umbrella sln
integration.

## Open, and worth knowing

- [ ] **The multi-user `login:` claim has no test.** The status fence and `PORT-STATUS.md`
      both headline "boots SunOS 4.1.1 all the way to multi-user `login:`". Grepping the whole
      tests folder, `login` appears only in comments inside two diagnostic fixtures. What IS
      locked is the PROM anchor: `Sun3_60BootTests.Sun3_60_Boot_ReachesNormalEnableMode`
      asserts `EnableRegister.Register == 0xA8` after up to 100 M instructions. The SunOS claim
      is currently unguarded — if it matters, it needs a regression test, and until then the
      headline should be read as unverified by CI.
- [ ] **A test-host crash, seen once and not diagnosed.** A fresh-build run aborted with
      "Test host process crashed" after 83 tests; a `--no-build` rerun completed all 264 clean
      in 33 minutes. Reproducible risk, cause unknown.
- [ ] **`display=color` / `cgfour` cannot work today.** The option only patches the EEPROM
      console byte (`Sun3Machine.cs:1823`); no `SunCgFour` is ever instantiated, so it cannot
      produce a colour screen.
- [ ] **Perf regression on the CPU loop.** The perf test PASSES while reporting
      `TightLoopNOP: Regression (15,999,053 instr/sec vs baseline 59,033,968)` — roughly a
      quarter of baseline. A gate that reports a 4x regression and still passes is worth a look.

2. **FC=3 boot-mode redirect chip wrappers not yet on master in `Chips.Sun`.** Without them the Sun-3 PROM can't redirect supervisor instruction fetches to the PROM region until `Enable.NOTBOOT` is set; the legacy emulator relies on this redirect to bring the kernel up from a cold reset.
   - Briefing §"The four FC=3 chip wrappers — Sun-3 only" specifies exactly: `Sun3SegmapRegister`, `Sun3PagemapRegister`, `Sun3ContextRegister`, `Sun3EnableRegister`. Each is 15-40 lines of `IMemoryDevice` wrapping the existing `Sun3MMU` public helpers.
   - Plus a `Sun3IdpromChip` for the IDPROM bytes (type 0x0 in the FC=3 address map).
   - Boot-mode redirect approach: briefing §"Option (a)" — install PROM at its real physical location, preload page-table entries that translate the PC range to PROM during boot mode, gate via `Sun3EnableRegister.NOTBOOT`.

3. **Add `Sun3Machine` ctor overload that accepts the PROM byte array** and wires it into the bus composition (both the flat-bus surface and the OBIO memory-space surface).

4. **Remove the `[Ignore]` from `Sun3_60BootTests`, run it, debug.** Compare PC trace to legacy if it doesn't reach `print_banner` at `0x0FEF0C58`.

## Sun-3x (sibling class, separate scope)

The brief covers `Sun3xMachine` (MC68030 + integrated PMMU, 2 configIds: 3x80 Hydra, 3x460 Pegasus). Status:

- [ ] `Sun3xMachine` class doesn't exist yet — needs to land in this same package.
- Sun-3x is known to stop at 15/33 POST tests; that limitation can persist — don't burn the schedule trying to fix it during the port (briefing hard rule).

## Chip dependencies (status check)

Per the briefing's chip prereq list — all should be on master:
- [x] `Sun3MMU` ✅
- [x] `SunBwTwo` ✅
- [x] `SunKeyboardMapper` ✅
- [x] `SunSerialMouse` ✅
- [x] `Sun3SIBoard` (NCR5380) ✅
- [x] `SunLance` ✅
- [x] Intersil 7170 clock (Sun-3) — verify in `Chips.Intersil`
- [x] Mostek 48T02 clock (Sun-3x) — verify in `Chips.Mostek`
- [ ] FC=3 chip wrappers — NOT yet on master (blocker #2 above)

## OBIO PROM mirror — refactor to side-channel VA (deferred, Option B)

**Status:** Option A landed 2026-05-18. The OBIO PROM mirror chip
(`src/Devices/Sun3ObioPromMirror.cs`) currently consults
`Sun3MMU.LastTranslatedVA` on every `ReadByte`, mirroring legacy
`MachineSun3Memory._lastTranslatedVA`. This unblocked the
`mmu_init_segments` boot blocker (LED 0x0D → VBR set + framebuffer
enabled). See commit `<TBD>` for the root-cause writeup.

**Why a follow-up is worth it.** Option A introduces a back-reference
from a chip to the MMU instance — a layering inversion. Chips in the
RetroCore model are *bus citizens*; they shouldn't need to know which
MMU sits upstream. The current coupling:

- Forces `Sun3ObioPromMirror` to take a `Sun3MMU` ctor arg, even though
  it's installed on the bus the same way every other OBIO chip is.
- Breaks if the bus is exercised without going through `Sun3MMU.Translate`
  first (tests have to call `Translate` for side effects before
  `ReadPhysical`, see `Sun3MachineVectorOverlayTests`).
- Makes the chip useless for any future Sun-2 / Sun-3x derivative that
  doesn't share the same MMU class.
- Stores per-request transient state (the VA) on a long-lived chip
  instance — single-threaded today, but a foot-gun if any code path
  ever re-enters the bus during a translation.

**Option B (the better long-term fix): plumb VA via the bus side-channel.**

`IAddressTranslator.Translate` already produces a `space` + `physicalAddr`
pair that the bus dispatcher uses to pick the target chip. Extend that
side-channel to include the pre-translation VA, and let `IMemoryDevice`
implementations that care (currently just the PROM mirror) read it from
a per-access context object instead of querying the MMU directly.

Sketch (subject to refinement):

1. Add a new abstraction-tier struct, e.g.
   `readonly struct BusAccessContext { uint VirtualAddr; int Space; int SideChannel; }`,
   in `RetroCore.Abstractions.Bus`.
2. Extend `IMemoryDevice` with optional `byte ReadByte(uint pa, in BusAccessContext ctx)` /
   `void WriteByte(uint pa, byte value, in BusAccessContext ctx)` defaults
   that forward to the existing `ReadByte(pa)` / `WriteByte(pa, val)` —
   keeps the surface backwards-compatible for chips that don't care.
3. `SystemBus.ReadPhysical` / `WritePhysical` accept a context (cheap
   `default` for direct callers) and forward it to the device.
4. The CPU's MemoryAccess path constructs the context with the VA before
   calling Translate, then passes it through the bus dispatch.
5. `Sun3ObioPromMirror` drops the `Sun3MMU` ctor arg, reads
   `ctx.VirtualAddr` instead. The chip becomes pure again.

**Why defer.** Option B touches `IMemoryDevice` (an Abstractions-tier
contract) and every bus call site — affects all CPU ports, not just
Sun-3. Option A is a 10-line per-machine workaround that solves the
immediate boot blocker. Do Option B when another machine hits the
same shape (Sun-2 PROM mirror, Mac IIci ROM overlay) and the
generalisation is justified.

**Action items when Option B happens:**
- [ ] Audit other chips that might want the VA side-channel (Sun-2 PROM
  mirror, anything that emulates a "mirror window" backed by a
  larger image).
- [ ] Land `BusAccessContext` + default `IMemoryDevice` extension method.
- [ ] Migrate `Sun3ObioPromMirror` to the side-channel; remove the
  `Sun3MMU` ctor arg.
- [ ] Drop `Sun3MMU.LastTranslatedVA` (kept only as a stop-gap).
- [ ] Re-run Sun-3 boot test to confirm no regression.

## Cross-references

- Briefing: `E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\sun3-machine-port-briefing.md`
- Master index: `E:\Dev\Repos\Ronny\RetroCore\src\PORT-STATUS.md`
- Boot test: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun3\tests\Sun3_60BootTests.cs`
- Sister TODO (same blocker shape): `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Sun\RetroCore.Machines.Sun4c\TODO.md`
