# Atari ST — Phase 0 baseline boot trace (2026-06-12)

First instrumented boot of **TOS 2.06** on the RetroCore Atari ST after the
Phase 0 changes (TOS ROM auto-load + scheduler-driven display chain). This note
records exactly where the boot parks today so later phases have a fixed
reference point. Everything below is a **live observation** from the running
machine (retrocore-cli `--mcp --dap`, `machine.start atarist`), not a guess.

## Setup

- Machine: `atarist`, default config (1040ST, 1 MB RAM).
- TOS ROM: auto-resolved from `%MyDocuments%\RetroCore\Machines\AtariST\ROMs\tos.img`
  (TOS 2.06, 256 KB, base `$E00000`) via `MachineBase.TryLoadFirmwareByFilename`
  with the root from `RetroCorePaths.GetMachineHome(typeof(AtariSTMachine))`.
- Reset vectors come from the ROM header (vector mirror installed at `$0`..`$7`).

## What works (verified)

| Observable | Value | Meaning |
|---|---|---|
| `cpu.pc` after attach | `0xE013EC` | Executing **inside the TOS ROM** ($E00000-$E3FFFF). The "no ROM → park at RAM-top $100000" fingerprint is gone — the auto-load + reset-vector path is correct. |
| `display.status` `IGraphicsMachine` | `yes` | Machine advertises the graphics surface. |
| `display.status` Display chip | `AtariSTShifter` | Correct primary display. |
| `display.status` `FrameCount` | ticking 1186 → 3744 across two reads | Scheduler-driven Shifter `Tick()` at the 50 Hz field rate — not 0 (never ticked) and not millions/sec (CPU-clock over-tick). |
| `display.status` non-black pixels | `0` | Framebuffer is black. **Expected** at Phase 0 — the non-black gate belongs to Phase 4 (the Shifter renders whatever the video base points at, and TOS has not programmed it yet). |
| `host.screenshot` | `screenshot written: 960x600` | Screenshot path is functional (image is black, as above). |

## Where the boot parks (the Phase 0 stall point)

The CPU sits in a tight loop at **`$E013EC`** (ROM offset `0x13EC`). Disassembly:

```
0xE013E0  78 01        MOVEQ #1,D4
0xE013E2  42 11        CLR.B (A1)            ; A1 = $FFFA1B = MFP TBCR  → stop Timer B
0xE013E4  10 BC 00 F0  MOVE.B #$F0,(A0)      ; A0 = $FFFA21 = MFP TBDR  → load 0xF0
0xE013E8  12 BC 00 08  MOVE.B #$08,(A1)      ; TBCR = $08 → Timer B EVENT-COUNT mode
0xE013EC  B8 10        CMP.B (A0),D4         ; D4 = 1, compare with TBDR
0xE013EE  66 FC        BNE.B $00E013EC       ; spin while TBDR != 1   ← PARKED HERE (IR = 0x66FC)
```

A0/A1 are the upper-mirrored MFP addresses (`$FFFFFAxx`, masked to `$FFFAxx`
on the 24-bit 68000): `$FFFA1B` = Timer B Control Register (TBCR), `$FFFA21` =
Timer B Data Register (TBDR).

### Diagnosis (verified against the MFP register dump)

`chip.dump "MC68901 MFP"` at the park:

| Reg | Value | Note |
|---|---|---|
| TBCR (`$1A`) | `0x08` | Timer B in **event-count mode** |
| TBDR (`$20`) | `0xF0` | Loaded, **never decrements** |
| VR (`$16`) | `0x00` | Vector register not yet programmed (vectored-MFP setup not reached) |
| IERA/IERB/IMRA/IMRB | `0x00` | No MFP interrupts enabled — this is a **polled** wait, not interrupt-driven |

TOS loads Timer B with `0xF0`, switches it to **event-count mode** (TBCR=`$08`),
and busy-polls TBDR waiting for it to count down to `1`. In event-count mode the
MC68901 Timer B does **not** use its prescaler clock — it decrements once per
transition of its event input, which on the Atari ST is the **display-enable
(DE)** signal asserted once per visible scanline. Our Shifter/GLUE does not yet
drive Timer B's event-count input, so TBDR stays frozen at `0xF0` and the `BNE`
loops forever.

This is exactly the dependency the briefing calls out for **Phase 3**
("Timer B event-count mode driven by display-enable per scanline") and
**Phase 4** (video sync / DE timing). It is a *correct, expected* Phase 0 stall —
the ROM is running real TOS code and reaches a hardware feature we have not
wired yet, not a crash or a regression.

### IRQ state at the park

- `SR = 0x2701` → supervisor mode, **IPL = 7** (all interrupts masked), trace off.
- Because TOS is polling (interrupts masked, no MFP IER bits set), the stall is
  purely the frozen Timer B counter — wiring MFP interrupts alone will not move
  it; the DE→Timer-B event-count path is what is missing.

### Note on SSP

`SSP = 0x602E0206` at the park looks non-RAM. Not investigated in Phase 0 (the
poll loop touches no stack); flagged here so a later phase can confirm the
supervisor stack is sane once the boot advances past the Timer B wait.

## Next (Phase 1 onward)

Per the briefing phase plan — Phase 1 (MachineBuilder + full scheduler
conformance), Phase 2 (bus errors + `$FF8001` MMU + cartridge window), Phase 3
(vectored MFP + GLUE HBL/VBL + **Timer B event count from display-enable**,
which is what unblocks this exact park), Phase 4 (video completion).

## Phase 2 addendum (2026-06-12) — bus truth via IAddressTranslator

Bus-error generation, the `$FF8001` MMU register, and the `$FA0000-$FBFFFF`
cartridge window landed. The ST became the **first NuGet machine on the
canonical `IAddressTranslator` → `SystemBus.ReadPhysical(pa, space)` path**: RAM,
TOS ROM and every chip live in a single declared physical space (space 0), and
`AtariSTAddressTranslator` maps logical→physical as identity while deciding bus
errors per the §8 address map (45-case matrix test locks it). The 68000's
reset-vector read was made translator-aware in `MC68KCpu.Reset` (spec: the CPU
reads SSP/PC over the bus; the mmu layer maps the address — including the ST's
`$0-$7`→ROM boot redirect, which lives wholly in the translator).

**Live result:** the boot runs through the full translator path and parks at the
**same** `$E013EC` Timer B wait as Phase 0 — bus errors active, **no regression**,
but **no further visible progress** (the Timer B park is upstream of, or
independent of, memory sizing — see below).

**What is NOT yet confirmable live:** the briefing's Phase 2 exit-gate phrase
"TOS POST progresses past memory sizing" cannot be observed yet, for two reasons:
1. The boot is stuck at the Timer B event-count wait (`$E013EC`), a Phase 3/4
   blocker. `$FF8001` reads back `0x00` at the park (TOS has not written a bank
   configuration), consistent with memory sizing being downstream of this park.
2. **DAP/disassembler memory reads do not yet route through the translator.**
   After the space-0 move, `mem.dump`/`cpu.disasm` read the flat bus (now empty),
   so they return `0xFF` and cannot inspect space-0 RAM (e.g. the POST sysvars
   `memvalid $420` / `phystop $42E`). The CPU's own execution path is correct
   (the boot works); only the debugger introspection path needs routing through
   the translator. Tracked as a follow-up.

## Phase 3 progress (2026-06-12) — DE→Timer-B clears the $E013EC park

Wired the display-enable (DE) signal to the MFP Timer B event-count input (TBI):
the cycle-derived HBL loop pulses `MC68901MFP.TimerInputB` once per **visible**
scanline (`VDE_Start`..`VDE_End`), so a 50 Hz PAL field yields ~200 counts. This
is what the TBDR poll at ROM+0x13EC was waiting on.

**Verified (unit test `AtariSTBootProgressTests`):** the boot now advances PAST
the `$E013EC` Timer B poll that blocked Phases 0-2. Reset enters the ROM at
`$E00030` (via the translator), and after 5 M instructions the PC is no longer in
the poll loop.

**New stable park: `$E000FA`.** Decoded from the ROM (the disassembler can't read
it — flat-bus gap):
```
$E000F4: CLR.W   D0
$E000F6: MOVE.W  D0,(A0)+
$E000F8: MOVE.W  D0,(A1)+
$E000FA: ADD.W   #$FA54,D0     ← parked (walking pattern)
$E000FE: CMPA.W  #$0200,A0
$E00102: BNE.S   $E000F6       ; loop until A0 == $0200
```
A memory fill/clear loop whose `A0 == $0200` exit is never reached. This is
reached on a path AFTER the Timer B calibration (the same address's loop
completed fine in Phases 0-2, which got past it to `$E013EC`), so it is forward
progress hitting a new sub-issue — NOT a Phase 2 bus-error regression.

**Why it can't be root-caused yet:** finding why `A0` enters with a value that
never equals `$0200` needs an execution trace of the loop's set-up code — which
needs the **DAP/disassembler-through-translator** fix above. That read-path fix
is the next enabler; until then boot diagnosis is limited to ROM-file decoding +
PC sampling from unit tests.

Remaining Phase 3 (not yet done): vectored MFP IACK (supply the VR-based vector
on level 6), full GPIP wiring (ACIA IRQ on GPIP4, FDC/DMA on GPIP5, mono-monitor
detect on GPIP7), and GLUE HBL/VBL with real pending/clear semantics (replace the
`Math.Max` clobber).

## Phase 3 progress #2 (2026-06-12) — DRAM floats → RAM sizing works → $E01EE2

Two fixes this session took the boot from the `$E000FA` park to a much deeper
park, with RAM correctly sized:

1. **DRAM window must FLOAT, not bus-error (reference-corrected).** The disassembler
   (now translator-aware — the 68K team routed `Reset` + the disassembler through
   the active translator) revealed `$E000FA` is the TOS RAM-sizing loop:
   `MOVE.B #$0A,($8001).W` sets the MMU to a 4 MB config, then it writes a pattern
   to `$200008` (2 MB) and read-back-compares. My Phase 2 translator **bus-errored**
   unpopulated DRAM, which deadlocked the loop. The Hatari reference
   (`cpu/memory.c` `VoidMem_bank`) is unambiguous: the whole `$000000-$3FFFFF`
   DRAM window is a RAM/Void bank — unpopulated rows **float** (read open bus,
   drop writes) and **never bus-error**; `$FF8001` only selects RAM-vs-float.
   TOS sizes by write-then-readback *mismatch*, which only works if the access
   floats. Fixed the translator: `$000000-$3FFFFF` always translates identity
   (RAM if populated in space 0, open-bus default otherwise); only `$400000+`
   and the I-O map bus-error. Updated the §8 matrix test accordingly.

2. **Result:** the boot now sizes RAM to exactly **1 MB** (`D5 = $00100000`) and
   runs ~8000 instructions deeper, into the ROM+0x1xxx init region. Locked by
   `AtariSTBootProgressTests.Boot_AdvancesPastMemorySizing`. This is the Phase 2
   exit gate ("POST progresses past memory sizing"), now genuinely met.

**New stable park: `$E01EE2`** — an interrupt-wait:
```
$E01ED4: BSR.W  $E02182          ; start an operation (D1=$1C)
$E01EE2: CMPA.W ($04BA).W,A0      ; A0 = [$04BA]+$C8, so BCS at $E01EE6 never taken
$E01EE8: TST.B  ($10FA).W         ; busy flag
$E01EEC: BNE.B  $E01EE2           ; spin while [$10FA] != 0
```
The loop only exits when an ISR clears the `$10FA` busy flag. So the next blocker
is genuine **interrupt delivery** — the rest of Phase 3 (vectored MFP IACK, GPIP
wiring, GLUE HBL/VBL pending/clear). This is the expected next step, not a
regression.

## Phase 3 #3 (2026-06-12) — BOOTS TO THE TOS 2.06 SCREEN

Two interrupt fixes cleared the `$E01EE2` wait and the boot painted its screen:

1. **Vectored MFP IACK.** TOS programs the MFP Vector Register (`VR=$48` → base
   `$40`, software-EOI) and installs handlers at the vectored addresses
   `$40+channel`, NOT the level-6 autovector. The machine now PEEKs the MFP
   vector when the IRQ is raised (new read-only `MC68901MFP.PeekInterruptVector`,
   additive) and drives the real ISR/pending transition during the CPU's
   acknowledge cycle via `OnInterruptAcknowledged → HandleInterruptAcknowledge`.

2. **GLUE interrupt priority encoder (the actual unblock).** The Run loop's VBL
   handler did `PendingInterruptLevel = 4` — an UNCONDITIONAL assignment that
   wiped the MFP's pending level 6 every frame (the briefing's "no Math.Max
   clobber" warning). So the MFP's Timer-C (200 Hz system tick) and IKBD-response
   interrupts were raised but immediately clobbered → never serviced → `$04BA`
   barely advanced and `$10FA` never cleared. Replaced with a proper priority
   encoder (`RecomputeInterruptLevel`): MFP (6, vectored) / VBL (4) / HBL (2) are
   tracked as level signals, the highest asserted wins, and acknowledging one
   re-asserts the next — a lower level can never clobber a higher pending one.

**Result (live, `host.screenshot` → docs/boot-phase3-desktop.png):** TOS 2.06
paints its boot screen — the **Atari logo**, **"Memory Test:"**, **"ST RAM …
1024 KB"** (correct), **"Memory Test Complete."** — in 640×400 mono. The PC
cycles through TOS's interrupt dispatcher at `$E00Dxx` (`JSR (A0)` → handler →
`RTE`), i.e. interrupts are being delivered and serviced, and the boot is
progressing toward the desktop. The Phase 4 non-black-framebuffer gate is MET
(locked by `Boot_RendersNonBlackFramebuffer_WithContent`).

The remaining road to the GEM desktop is GEMDOS/AES bring-up + floppy/HDD boot
(Phases 5-7).
