# One way to build a machine, one way to clock its devices — where we actually stand

Census of all 29 NuGet machines, taken 2026-09-04 by reading the code, not by sampling.
The goal being measured against: **every machine built the same way, every device clocked by
the `DeviceScheduler`, every device's rate declared on the bus rather than hand-driven.**

**Headline: this is a compliance gap, not a new design.** The rule already exists and is
already written down — `feedback_never_hand_tick_chips`, codified as HARD RULE #0 at the top
of the `retrocore-machine-integration` skill:

> NEVER hand-tick a chip. A chip's `Tick()` / `Clock()` is called **only** by the
> `DeviceScheduler`. Any `_chip.Tick()` / `_chip.Clock()` in `Run()`, `Cpu_OnClockOut`, or a
> per-machine chip-walk loop is a bug, not a style — delete it. There is no "for now /
> for Phase 0" exception.

Roughly half the machines predate that rule and still break it.

---

## 1. The four axes, measured

### Axis A — how the machine is constructed. **Nearly uniform already.**

27 of 29 use `MachineBuilder`. The two that do not are `CPM80` and `Generic8080`. This axis is
close to done and is the least of the problem.

### Axis B — is the `DeviceScheduler` on?

| | Machines |
|---|---|
| **Scheduler on (13)** | AtariST, C128, C64, CommodoreLCD, Dragon, PC/XT, MacClassic, MacIIci, PCAT, Sun2, Sun3, Sun4m, TDV2215 |
| **Scheduler off (16)** | Accp, AppleI, AppleII, BBCMicro, CPM80, Coco, CpmZ80, Generic6502, Generic6809, Generic68K, Generic8080, GenericZ80, M68000, Sun4c, Tiki100, ZXSpectrum |

The "off" column is not 16 equal problems. It splits in two:

- **Skeletons and trainers with no real chips to clock** — Generic6502 / 6809 / 68K / Z80 /
  8080, M68000, CPM80, CpmZ80, AppleI. Turning the scheduler on here is close to a no-op.
  Low value, low risk.
- **Real machines with real chips being hand-driven** — **BBCMicro, Tiki100, ZXSpectrum,
  Coco, AppleII, Sun4c, Accp.** These are the actual violations.

### Axis C — how a device gets clocked. **Five different routes coexist.**

1. **`RegisterDeviceByFrequency(chip, hz, name)`** — the intended route.
   AtariST (8), Sun2 (7), MacIIci (9), Sun3 (6), Sun4m (6), MacClassic (6), PC/XT (5),
   PCAT (5), CommodoreLCD (4), TDV2215 (4).
2. **`RegisterDeviceByInterval(chip, ticks, name)`** — same scheduler, rate expressed as a
   divider instead of a frequency. C128 (5), C64 (4), Dragon (3), Sun3 (1), MacIIci (1).
3. **`[Chip(Frequency = …)]` auto-registration** — the cleanest route, and **effectively dead**.
   See §2.
4. **`Cpu_OnClockOut`** — a per-cycle callback the machine wires itself.
   PC/XT, PCAT, Sun3, TDV2215.
5. **Hand-ticking in the `Run()` loop** — the thing the rule forbids. BBCMicro (11 sites),
   Tiki100 (5), Coco (4), ZXSpectrum (4).

Concrete example of route 5, `Tiki100Machine.cs:341-348`:

```csharp
_ctc.Tick(cycles);
for (int c = 0; c < cycles; c++) _display.Tick();
…
_ay.Tick();
```

and `ZXSpectrumMachine.cs:671-685` — `_ula.Tick(); _beeper.Tick(); _tape!.Tick(1); _ay.Tick();`.

Note routes 1 and 2 are the *same mechanism*, just two spellings of the rate. Route 4 is a
legitimate escape hatch for scanline-accurate display chips — `MachineBuilder.cs:729` even
warns when a display chip is scheduled below 1 kHz and says to "clock directly in
`Cpu_OnClockOut` instead". So route 4 is sanctioned; routes 3 and 5 are the story.

### Axis D — how the machine is paced in wall-clock time. **Four mechanisms, and this one is real.**

1. **CPU throttle** — `_cpu.ClockSpeed = N`; `CpuBase.DelayClockSpeedTicks` sleeps.
   Tiki, C64, C128, AtariST, AppleII, Dragon, PC/AT, TDV2215, ZXSpectrum, CoCo.
2. **Free-run on purpose** — `ClockSpeed = 0`, paced by something else. MacClassic
   (`// Wall-clock paced by VSYNC injection; CPU runs free.`), MacIIci, Sun2.
3. **Device-scheduler base** — `EnableDeviceScheduler(cpuClockHz)`; the clock is a
   scheduling denominator, not a throttle. Sun3, CommodoreLCD.
4. **Frame budget** — BBCMicro: `CpuCyclesPerFrame = CpuClockHz / FrameRateHz` (40000).

Unlike A–C, this variation is not just untidiness: a machine whose timing is genuinely driven
by video refresh cannot be paced by a CPU-cycle sleep. Any unification has to keep group 2.

---

## 2. The most important finding: the clean path exists and is unused

`ChipBuilder`, `IOBuilder`, `MemoryBuilder` and `SpaceMemoryBuilder` all do this when a device
is added through the builder (`IOBuilder.cs:34-37`):

```csharp
ChipAttribute? chipMeta = device.GetChipMetadata();
if (chipMeta != null && chipMeta.Frequency > 0)
{
    _machineBuilder.RegisterScheduledChip(device, chipMeta.Frequency, name, explicitlySet: false);
}
```

That is exactly the target design: **the chip declares its own native rate once, and the
builder schedules it — the machine writes nothing at all.** It works today. Two things keep
it dead:

**(a) ~~Exactly one chip in the whole ecosystem declares a frequency.~~ WRONG — corrected
2026-09-04.** About **65 chips already declare a non-zero frequency**; only ~55 pass zero.
The claim came from grepping for the NAMED form `Frequency = …`, which only `AY38910` uses.
`ChipAttribute`'s constructor takes the frequency POSITIONALLY — `public ChipAttribute(long
frequency = 0)` — so the common spelling is `[Chip(8_000_000, Name = …)]`, and `[Chip(0, …)]`
means "none". The grep never saw those.

The consequence matters: the auto-scheduling path is NOT starved of data, so retiring the raw
registrations (b) really would start scheduling chips from their declared rates.

Care is needed, though, because a declared rate is often not the rate a given board runs the
part at. The same chip type is scheduled very differently by different machines — the Z8530 SCC
at `cpuHz / 64` on Sun4c/Sun4m, at `cpuHz` on Sun-2 and at 7.83 MHz on MacClassic; the VIAs,
CIAs, SID, VIC and VDG simply at `CpuClockHz`. Even the AY's declared 2 MHz is right for the
TIKI-100 and wrong for the ZX Spectrum, which runs it at `ClockHz / 2` = 1.77 MHz. So the
attribute is a FALLBACK, not the truth; the machine's own registration is the truth.

That is safe as of 2026-09-04: registering the same device twice used to append a second entry
and clock the chip twice per tick, silently. `DeviceScheduler.RegisterDeviceByInterval` now
replaces the earlier entry and logs a warning, so the machine's explicit rate wins over the
attribute's default.

**(b) 67 device registrations bypass the builder entirely.** `SystemBus.RegisterDevice(IChip)`
(`SystemBus.cs:694`) is only this:

```csharp
_lifecycleDevices.Add(device);
```

It adds the device to the reset list. It does **not** schedule it and does **not** register it
for discovery. Machines calling it get neither:

| Machine | raw `RegisterDevice` calls |
|---|---|
| Sun3 | 19 |
| BBCMicro | 14 |
| C128 | 7 |
| Accp | 6 |
| C64 | 5 |
| Dragon | 4 |
| TDV2215 | 4 |
| Tiki100 | 4 |
| Coco | 3 |
| ZXSpectrum | 1 |

Tiki is the clearest illustration of both halves at once: it adds the AY with
`_bus.RegisterDevice(_ay)` (line 753), which skips the auto-scheduling the AY's own
`[Chip(Frequency = 2_000_000)]` would have triggered — and then hand-ticks it at line 348.
The one chip that declares its rate is the one being driven by hand.

*(No double-drive bug results, because the bypass and the hand-tick cancel out. A machine that
added the AY through the builder **and** kept the hand-tick would double-drive it silently —
which is the failure mode the rule warns about.)*

---

## 3. Two declaration gaps found on the way

- ~~**There is no declared CPU clock anywhere.**~~ **FIXED 2026-09-04.** It used to exist only
  inside each constructor, in five spellings: literal (`8_000_000f`), private const under three
  competing names (`CpuClockHz` / `CpuSpeedHz` / `CpuHz`), config object, per-variant consts
  (`PalClock` / `FastClock`), and constructor parameter. Now one name: `MachineBase.CpuClockHz`
  as the live value, `[Machine(CpuClockHz = …)]` as the advertised nominal (declared on 39 of
  50 `[Machine]` classes; the 11 skipped are skeletons that model no clock). See §5.
- ~~**`[Machine].Frequency` is not the CPU clock.**~~ **REMOVED 2026-09-04.** It was the display
  vertical refresh rate, no machine ever set it, and the WASM machine card was rendering it
  under the label "Clock MHz" — showing 0 for every machine. The field is gone rather than
  renamed: a refresh rate belongs to the display chip
  (`IDisplayChip.DisplayCapabilities.RefreshRate`, set by 26 chips), because it is per-INSTANCE
  (PAL vs NTSC from the VIC timing table), can change at runtime (the GIME switches with video
  mode), and one machine can drive two displays at different rates (C128: VIC-IIe + VDC).

---

## 4. What uniformity would take, in dependency order

Nothing here requires touching a machine that boots, in the sense that each step is
independently verifiable against the existing boot gates.

1. **Declare `Frequency` on the chips.** Fill in `[Chip(Frequency = …)]` across the chip
   packages. Pure metadata, no behaviour change until a machine adds the chip via the builder.
   This is what makes step 3 free.
2. **Retire raw `_bus.RegisterDevice()` in favour of the builder's `Device` / `Chip` /
   `ScheduledChip`.** 67 call sites, 10 machines. This is the structural change — it buys
   scheduling *and* chip discovery (CLI chip browser, DAP) in the same move.
3. **Delete the hand-ticks.** BBCMicro, Tiki100, ZXSpectrum, Coco first — they have real
   chips on route 5. Per the existing rule: unknown native rate → register at `cpuHz`
   (one tick per instruction, the same cadence the hand-tick gave) and refine later. That
   makes each deletion behaviour-preserving by construction.
4. **Turn the scheduler on everywhere**, skeletons included, so "does this machine schedule?"
   stops being a question.
5. **Collapse `RegisterDeviceByInterval` into `RegisterDeviceByFrequency`** (or keep both but
   pick one as canonical) so a rate has one spelling.
6. **Declare the CPU clock** once, in one place, under one name — which also gives the global
   speed control a baseline to read (see `tiki100-setup-ui-port-plan.md`, Phase 2).
   **DONE 2026-09-04, decided by Ronny.** See §5.

**Ordering note:** 1 and 2 together make 3 nearly mechanical. Doing 3 first, by hand, on each
machine, is the expensive way round.

**Risk note:** step 3 is the one that can silently change timing. Every machine touched has a
boot gate or milestone test (`Tiki100BootMilestoneTests`, the Avalonia 7/7 gate, Sun-3's
suite); those are the check, and each machine should be done and verified on its own rather
than in one sweep.

---

**Full path of this document:**
`E:\Dev\Repos\Ronny\RetroCore\src\docs\architecture\machine-construction-and-clocking-uniformity.md`

---

## 5. The clock declaration — settled 2026-09-04

**Decision (Ronny): a runtime property as the truth, plus an attribute for the nominal value.**
One name everywhere: `CpuClockHz`. This replaced five spellings and three competing const names
(`CpuClockHz`, `CpuSpeedHz`, `CpuHz`).

- **`MachineBase.CpuClockHz`** (`public double`, protected set) is the single live value.
  `EnableDeviceScheduler` sets it automatically, because the scheduler's base rate IS the CPU
  clock — so the two can never drift apart.
- **`[Machine(CpuClockHz = ...)]`** advertises the nominal rate so a catalogue or launcher can
  show a machine's speed without constructing it.

**Why not the attribute alone.** It is per-TYPE, and the clock frequently is not: a C64 is PAL or
NTSC per instance, the CoCo and Sun-3 take theirs from a model config, PC/AT takes a constructor
parameter, and the C128 switches between 1 and 2 MHz while running.

**Why not `Cpu.ClockSpeed` alone.** That is the wall-clock THROTTLE, not the hardware rate, and it
is deliberately `0` on the free-running machines (MacClassic, MacIIci, Sun2 — paced by VSYNC
injection). Those machines would report no clock at all. `CpuClockHz` states what the hardware is;
`Cpu.ClockSpeed` states how it is paced. They are different questions and now have different homes.

### One trap this exposed

Adding the property broke seven machines with `CS0108` — each already had a private member of the
same name that now hid the inherited one. `TreatWarningsAsErrors` turned every one into a build
error, which is the good outcome: nothing could silently keep reading a local shadow while hosts
read a base property that was never set.

- AppleII, BBCMicro, Dragon32, Dragon64, PC/XT, MacIIci — private consts, renamed to
  `NominalCpuClockHz` and assigned to the property. BBCMicro must keep its const as well, because
  `CpuCyclesPerFrame` and `CpuCyclesPerCassetteByte` are compile-time constants derived from it and
  a const cannot be computed from an instance property.
- PCAT had `internal int CpuClockHz => _cpuClockHz;` — exactly what the base property replaces, so
  it was deleted and the property set in the constructor from the same field.

**`[Machine].Frequency` was the DISPLAY refresh rate**, not the CPU clock. It has since been
REMOVED outright — see §3 — because that rate belongs to the display chip.

**Verified:** whole solution builds 0 warnings / 0 errors, and every machine suite passes —
2079 tests, the only failures being PCAT's 3 pre-existing boot tests (386 rombios32 derail and
the 286 DOS-load hang, both documented in its own TODO and both failing identically at HEAD
with none of this work applied).

---

## 6. Hand-ticks: SIX machines migrated 2026-09-04, one deliberately left

Tiki100, ZX Spectrum, CoCo 1/2/3, BBCMicro and Dragon 32 were migrated; all suites green
(38/38, 82/82, 89/89, 183/183, 113/113, plus Zilog chips 85/85).

**Dragon 32 was missed on the first pass** and found later the same day. The violator list was
built by searching for machines with NO scheduler — and the Dragon PACKAGE had one, because
Dragon 64 does. The 32 had neither a scheduler nor a registration, and went on hand-ticking its
VDG from the run loop while being reported as done. The lesson generalises past this one bug:
"does the package schedule?" is not the question. "Does THIS machine schedule?" is. A per-file
check would have caught it; a per-package one could not.

**Accp is NOT done, and stays that way — Ronny, 2026-09-04: "leave the accp".** Do not migrate
it as part of a scheduler sweep. `AccpMachine.cs:636` still calls `_obcon.Tick(1)`.
It is unlike the other five: the tick is issued once per BATCH of up to 1024 instructions, not
per CPU cycle, as a coarse "advance the octobus controller so scheduled auto-replies land". The
NDOBCON pending-reply countdowns are tuned against that cadence, so moving it to the scheduler
means CHOOSING a real octobus frequency — a timing decision, not a mechanical migration, on a
machine that is mid-bring-up. It needs someone who knows what rate the octobus should tick at.

`NDOBCON` also still has trap 1 below (only a batched `Tick(int)`, no `Clock` override), so
whoever schedules it must add one first or it will silently do nothing at all.

### Three traps this uncovered, in the order they will bite anyone else

**1. A batched `Tick(int)` is an OVERLOAD, not an override — and scheduling that chip does
nothing at all.** `ChipBase.Tick()` is a no-op virtual and `ChipBase.Clock(in SchedulerTick)`
forwards to it. A chip declaring only `Tick(int cycles)` therefore gets `Clock()` to the empty
base method: the chip silently stops, with no error. `Z80CTC` had this and would have killed
the TIKI-100's timer interrupt — the machine would simply have looked hung. Fixed by giving it
a real `Clock` override.

**`Chips.NorskData/OBCON/NDOBCON.cs` still has this shape.** Check it before scheduling it.

**2. A chip clocked FASTER than the CPU cannot be scheduled directly.** A scheduler tick is one
CPU cycle and `RegisterDeviceByFrequency` clamps the interval to a minimum of 1, so a request
above the CPU rate rounds down and runs at CPU speed. The BBC's SN76489 is 4 MHz against a
2 MHz CPU — registering it naively would have run it at half speed, every note an octave flat,
no error raised. Use a wrapper that bursts N ticks per fire (`PsgQuadClock`).

**3. A rate the guest changes at runtime cannot be a fixed interval.** The BBC's 6845 character
clock is 1 or 2 MHz depending on a Video ULA bit. Register at the FASTER rate and drop ticks in
the slow mode, re-reading the bit each tick (`CrtcCharacterClock`).

### The general shape

Where the scheduler cannot express something, the answer is a small named `ISchedulableDevice`
in the machine, not a lambda left in the run loop. Cross-chip hand-offs are the other case for
it: the ZX Spectrum's tape has to step one T-state and then push its EAR level into the ULA
(`TapeEarPump`), and ORDER matters there — the scheduler fires due devices in registration
order, and the tape must land after the ULA to preserve the one-tick lag the ROM loader's
edge timing depends on.

### Still open

- **67 raw `_bus.RegisterDevice()` calls across 10 machines** bypass the builder, so they get
  neither scheduling nor chip discovery. Section 2 has the breakdown.
- **`[Chip(Frequency = …)]` is declared by exactly one chip** (`AY38910`), so the builder's
  automatic scheduling path is effectively dead.
- The scheduler is still off on the skeleton/trainer machines (Generic*, M68000, CPM80, CpmZ80,
  AppleI) and on Sun4c and Accp.

---

## 7. CommodoreLCD: do NOT move it to a per-cycle scheduler wheel

Attempted 2026-09-04 and **reverted**. It looks like the obvious cleanup and it is not.

The machine runs `DeviceScheduler?.ProcessTick()` once per RETIRED INSTRUCTION, and separately
hand-clocks the IEC bus once per CPU CYCLE. Two wheels at different rates, which is genuinely
inconsistent — and the declared rates make it look worse: the VIAs are registered at
`BusClockHz` (1 MHz) against a 1 MHz base, i.e. asking for one tick per cycle, while a
per-instruction wheel delivers roughly a quarter of that.

So moving everything onto `ProcessTicks(cycles)` looks like it merely honours the rates the
devices already ask for. **It does not. It multiplies every device's effective rate by the
average cycles-per-instruction (~4x), and 49 of the machine's 70 tests fail.**

The reason is that the machine is TUNED against the per-instruction wheel: the numbers those
devices are registered with were chosen — deliberately or not — to come out right at that
cadence. The declared frequency is therefore not a statement about the hardware here; it is a
number that happens to produce the correct behaviour given the wheel it turns on.

Converting it properly means re-deriving every device's rate for a per-cycle base and
re-validating against the 70 tests, not swapping the call. Until someone does that work, the
per-instruction wheel plus the hand-clocked IEC bus is the CORRECT state for this machine.

**Generalisation worth keeping:** a hand-tick is not always a style violation to be deleted. It
is sometimes load-bearing, because the rest of the machine has been tuned around it. The tests
are the arbiter, and "the declared rate says X" is not evidence that X is what the machine
needs. The C64 and C128 took the same IEC change cleanly (95/95 and 63/64) — the difference is
that they were already on a per-cycle wheel.

---

## 7. IEC bus and DMA onto the scheduler, 2026-09-04 — and the one that would not go

`IECBus` now implements `ISchedulableDevice`, which its own doc comment had always assumed
("a machine that hosts a true LLE drive registers the bus with its scheduler"). The C64 and
C128 register it **last**, because the scheduler fires due devices in registration order and
the run loop clocked the bus immediately after `ProcessTick` — the drive handshake (EOI
window, bit pacing) depends on seeing the chip state of the same cycle.

PC/XT and PCAT do the same for their 8237 DMA controllers: event-driven on DREQ/HLDA,
but their internal counters must advance every tick, so they are registered at the scheduler's
own base rate (interval 1 = one call per tick) and last, where the hand-calls sat. PCAT keeps
DMA1 ahead of DMA2.

### The Commodore LCD needed a VARIABLE burst, not a rewheel

This machine ticks its scheduler once per INSTRUCTION, but the IEC bus must advance once per
CYCLE. No frequency can express "once per instruction" -- an instruction is 2 to 7 cycles -- so
the bus cannot simply be registered at a rate.

The FIRST attempt moved the whole machine to a per-cycle wheel with ProcessTicks(cycles). That
is defensible on paper, and would even make the rates the devices already declare true (the
VIAs ask for 1 MHz against a 1 MHz base, which is one tick per cycle, while the per-instruction
wheel was giving them one per instruction). It failed 49 of 70 tests: the chips are calibrated
against the per-instruction cadence, so making them cycle-accurate retimed them.

The RIGHT fix is the burst wrapper the BBC PSG already uses, with a VARIABLE burst size. The
run loop records the retired instruction length in _cyclesThisInstruction, and a registered
IecCycleBurst replays exactly that many bus cycles, last in registration order. The chips keep
their per-instruction cadence, the bus keeps its per-cycle cadence, and the scheduler owns the
clocking. 70/70.

**The lesson worth keeping:** a failing migration says which SPECIFIC change was wrong, not
that the machine cannot be migrated. Here 49 failures meant "do not retime the chips" -- it did
NOT mean "the bus cannot be scheduled", which is what it was first read as.
