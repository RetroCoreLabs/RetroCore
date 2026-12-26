# Mac IIci POST Checkpoints — "Where Are We in the Boot?"

**ROM:** `368CADFE - Mac IIci.ROM` (512 KB, MC68030)
**Purpose:** A single canonical table of detectable POST progress markers so a
unit test (or a live debugger) can answer, **after the machine ends up in the
serial-port diagnostic monitor**, *exactly which self-tests ran, which one
failed, and therefore which tests never executed.*

> Full path: `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_POST_Checkpoints.md`

Companion documents (background, not progress markers):
- `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_BIOS_POST_Analysis.md` — early POST + routing.
- `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_DiagPOST_Analysis.md` — per-test deep analysis.
- `E:\Dev\Repos\Ronny\RetroCore\DOCS\MacIIci_post.md` — full boot reference.

---

## 1. Why the IIci ends in "serial port debug mode"

On this machine **VIA1 Port A bit 0 (PA0) is the boot-path strap**. With PA0
grounded the ROM enters the *factory Test Manager* — the diagnostic POST at
`DiagMonitor_Entry` (`ROM+0x434E4`). See
`MacIIciMachine.ForceDiagnostic` / `MacIIciMachineConfig.Via1PortAStrap`.

The diagnostic POST is a **sequential hardware gauntlet**. Any test that fails
(or hits unimplemented hardware in the emulator) branches to
`DiagMon_FailureEntry` (`ROM+0x4391A`), emits the failing test number over SCC,
and drops into `DiagMon_Enter` (`ROM+0x43D98`) → poll loop
(`DiagMon_PollLoop_WaitTimerBit`, `ROM+0x43DCE`) which spins forever waiting for
serial-console input. With no diagnostic host attached, that spin **is** the
"serial port debug mode" the machine ends in.

> NOTE: boot patches (BP0–BP9) are **disabled** in `MacIIciMachine.Run()` per
> `feedback_no_rom_bypass_hacks`. The emulator must satisfy POST naturally, so
> the checkpoints below reflect the *real* unpatched boot.

---

## 2. The progress registers (the key to detection)

The diagnostic POST keeps its progress in CPU registers, not in RAM:

| Register | Meaning |
|----------|---------|
| **D7.w** (low 16 bits) | **Current test number.** Set by `move.w #N,D7w` immediately before each test. Also written to the CUDA LEDs and emitted over SCC on failure. |
| **D6** (32-bit) | **Result of the last test.** `0` = PASS. Non-zero = FAIL (value is a per-test failure code). Checked by `tst.l D6 ; bne <fail>` after every test. |
| **D7 bit 18** (`0x40000`) | RAM was found and is usable (gates test 0x8E NuBus probe). |
| **D7 bit 26** (`0x4000000`) | CUDA/SCC display mode (monitor present) — selects SCC vs VIA terminal path at completion. |
| **D7 bit 27** (`0x8000000`) | "in POST / in diag" flag. |

**Detection rule:** read **D7.w at the terminal** (`ROM+0x4391A`):
- `D7.w == 0` → every test passed (`D6` was set to the all-pass marker
  `0x87654321` at `ROM+0x43914`).
- `D7.w != 0` → that test number is the one that **failed**; every test listed
  *after* it in the gauntlet **never executed**.

---

## 3. Checkpoint map (the gauntlet)

ROM offsets are relative to `0x40000000`. At runtime the CPU executes in the
upper mirror, so the live PC = `offset + 0x40800000`; mask any captured PC with
`(pc - 0x40000000) & 0x7FFFF` to get the offset.

Each row's **Dispatch PC** is the `move.w #N,D7w` (or the `jmp` for inline
tests) that marks the test *starting*. The **Result PC** is the `tst.l D6`
that records pass/fail.

| # | Test | Dispatch PC | Handler | Result PC | Fail target |
|---|------|-------------|---------|-----------|-------------|
| `0x01` | ROM checksum | `0x435AA` | `DiagTest01_ROMChecksum` `0x44690` | `0x435B6` | `0x4391A` |
| `0x11` | RAM byte-lane self-test (pre-overlay) | `0x435E0` | `POST_DiagnosticSelfTest` `0x431C0` | `0x435EC` | `0x4391A` |
| `0x02` | NuBus/RAM write probe (inline) | `0x43614` | — | `0x43646` | `0x43654` |
| `0x03` | RAM sizing walk (inline) | `0x43662` | — | — | `0x43732` |
| `0x11` | RAM self-test (overlay active) | `0x436D4` | `POST_DiagnosticSelfTest` `0x431C0` | `0x436C2` | `0x43732` |
| `0x04` | copy exception vectors → RAM | `0x436E0` | `DiagPOST_CopyVectorTable` `0x4384E` | — | — |
| `0x13` | data-bus write/verify | `0x43716` | `DiagTest13_DataBusWriteVerify` `0x44AD6` | `0x4371A` | `0x43732` |
| `0x05` | RAM address-line test | `0x43720` | `DiagTest05_RAMAddressLineTest` `0x449C0` | `0x4372C` | `0x43732` |
| `0x84` | SCC register R/W | `0x43740` | `DiagTest84_SCC_RegisterRW` `0x44CE0` | `0x43750` | `0x439E8` |
| `0x86` | SCC timer interrupt | `0x43756` | `DiagTest86_SCC_TimerInterrupt` `0x44D18` | `0x43766` | `0x439E8` |
| `0x85` | SCC loopback | `0x4376C` | `DiagTest85_SCC_Loopback` `0x44C58` | `0x4377C` | `0x439E8` |
| `0x87` | VIA1 timer | `0x43782` | `DiagTest87_VIA_Timer` `0x44E22` | `0x43792` | `0x439E8` |
| `0x88` | VIA2/RBV port A/B | `0x43798` | `DiagTest88_VIA2_PortAB` `0x44FC0` | `0x437A8` | `0x439E8` |
| `0x89` | VIA2 shift register | `0x437AE` | `DiagTest89_VIA2_ShiftRegister` `0x450A4` | `0x437BE` | `0x439E8` |
| `0x8A` | CUDA all-address scan | `0x437C4` | `DiagTest8A_CUDA_AllAddresses` `0x451DC` | `0x437D4` | `0x439E8` |
| `0x8B` | RBV register R/W | `0x437DA` | `DiagTest8B_RBV_RegisterRW` `0x45264` | `0x437EA` | `0x439E8` |
| `0x8C` | SCSI NCR5380 register R/W | `0x437F0` | `DiagTest8C_SCSI_RegisterRW` `0x453B4` | `0x43800` | `0x439E8` |
| `0x8D` | FPU 68882 | `0x43806` | `DiagTest8D_FPU_Test` `0x4569C` | `0x43816` | `0x439E8` |
| `0x8E` | NuBus probe (only if D7.18 set) | `0x4381C` | `DiagTest8E_NuBus_Probe` `0x45E32` | `0x43832` | `0x439E8` |

**Terminal markers**

| Offset | Symbol | Meaning |
|--------|--------|---------|
| `0x434E4` | `DiagMonitor_Entry` | Diagnostic POST entered (start of the gauntlet). |
| `0x43838` | — | Gauntlet finished with no failure: `clr.w D7w`. |
| `0x43914` | — | All-pass: `move.l #0x87654321,D6`. |
| `0x4391A` | `DiagMon_FailureEntry` | Terminal. `D7.w` = failing test (`0` = all passed). |
| `0x43D98` | `DiagMon_Enter` | Permanent diagnostic monitor. |
| `0x43DCE` | `DiagMon_PollLoop_WaitTimerBit` | Forever spin waiting for SCC input. |

Early tests (`0x01`–`0x05`) branch straight to `DiagMon_FailureEntry`
(`0x4391A`) on failure. Gauntlet tests (`0x84`–`0x8E`) branch to
`DiagTest_FailureHandler` (`0x439E8`) first; that handler treats `D6 == -1` as
"skipped" (clears D6, continues) and any other non-zero value as a real
failure that then enters DiagMon.

---

## 4. Early-POST landmarks (before the diagnostic gauntlet)

For completeness, the pre-diagnostic path (shared with normal boot):

| Offset | Symbol | What |
|--------|--------|------|
| `0x0002A` | reset entry | `jmp 0x4000008C` |
| `0x0008C` | `POST_Init` | `SR=0x2700`, `RESET`, CACR probe, PMMU disable |
| `0x02E00` | `POST_Main` | `SP=0x2600`, VBR detect/install, `D2=0` |
| `0x02F18` | `POST_RunTestDispatch` | descriptor-table test engine (`POST_DescriptorTable` @ `0x32B4`) |
| `0x008E0` | `POST_RouteResult` | `D3=(D2.w>>8)+3`; `btst D3,POST_BootFlags(0x3900)` → diag vs normal |

`POST_BootFlags` (`0x40000908`) = `0x00003900`: bits 8/9/11 set route their
phase IDs to the diagnostic monitor.

---

## 5. How the unit test consumes this

`MacIIciBootExplorationTests.RealRom_DiagPOST_CheckpointTrace_ReportsExecutedTests`
single-steps the real ROM, marks each **Dispatch PC** as it is reached, and at
the first **terminal marker** captures `D7.w` (the failing test number) and
`D6`. The report then prints, for every checkpoint:

```
[X] test 0x01 ROM checksum           (entered)
[X] test 0x11 RAM byte-lane self-test (entered)
...
[ ] test 0x8C SCSI NCR5380 register   (NOT executed)
FAILED AT: test 0x88 VIA2/RBV port A/B  (D7.w=0x0088, D6=0x........)
```

The first `[ ]` after the failing test is exactly "what did NOT execute",
which points directly at the chip emulation that needs fixing next.

---

## 6. Current observed behaviour (2026-06-08)

The raw boot does **not** reach the `DiagMonitor_Entry` (0x434E4) gauntlet, so
**none of the `0x01`–`0x8E` checkpoints fire**. Two *different* terminal
outcomes have been observed across runs (the path is **non-deterministic** —
see note below):

**(a) Ends in the Test-Manager SCC monitor loop (most runs):**
```
[         277] EXIT-SITE ROM+0x008EE: POST_RouteResult btst D3,0x3900 (diag-vs-normal decision)
[  14,434,727] EXIT-SITE ROM+0x42AA4: TERMINAL: Test-Manager SCC monitor loop  (D7w=0x0104 D6=0x00007FA0)
RESULT: boot ENDED in the serial-port debug monitor — Test-Manager SCC monitor loop (ROM+0x42AA4).
        D7=0x01020104  D6=0x00007FA0.
```
`ROM+0x42AA4` is the SCC poll loop inside `SadMac_EarlyPostCrash` (0x42922) —
the "serial port debug mode" the machine ends in with no diagnostic host.

**(b) Diverges at the PMMU-enable `rts` (some runs):**
```
DIVERGED to invalid PC=0x22E84EFA from PC=0x00000002
  Last valid ROM PC before the descent: 0x40804C1E (ROM+0x04C1E)
```
`ROM+0x4C1E` is the `rts` ending the 68030 **PMMU-enable** routine (Phase 14
MMU init: `pmove CRP`/`pmove TC` at `ROM+0x4C02`–`0x4C06`, then
`move (SP)+,SR ; rts`). After MMU translation goes live the `rts` return
address faults → `PC=0x00000002` → garbage. This is the long-known "ROM+0x4C0C
PMMU stall" (`RealRom_*_4C0C` tests, `project_maciici_*` memories).

> ⚠️ **Non-determinism:** outcome (a) vs (b) varies run-to-run with no source
> change — a strong signal that something time/uninitialised-state dependent
> (RTC wall-clock value, ADB timing, or uninitialised RAM read by the MMU page
> tables) is steering the boot. Worth chasing separately.

**Consequence for this checkpoint map:** the `0x01`–`0x8E` gauntlet never runs
in either outcome, because the boot leaves the normal path during/just-after
MMU init — *before* `POST_RouteResult` would route into the gauntlet. The test
passes today by capturing whichever terminal/divergence occurs; the per-test
`[X]/[ ]` map stays all-`[ ]`. Once MMU translation is fixed the same test will
light up checkpoints and pinpoint the first failing chip test.

---

## 7. Failure / bail-out exit map (every jump that leaves the normal path)

These are **all** the sites where the boot can leave the normal POST/boot path
into a failure sink, and the three terminal spin loops where it gets stuck.
Source addresses are harvested from Ghidra xrefs to every sink **plus** the two
computed-jump routers (which xrefs can't see). The unit test tracks every one
of these and reports the **last exit site reached** so you know how the boot got
to the monitor. ROM offsets relative to `0x40000000`.

### 7.1 Routing decision + Sad Mac
| Exit site | Kind | Goes to | Meaning |
|-----------|------|---------|---------|
| `0x008EE` | cond. | normal *or* fall-through | `POST_RouteResult`: `btst D3,POST_BootFlags(0x3900)` — the diag-vs-normal decision |
| `0x008F6` | computed jmp | `DiagMonitor_Entry` `0x434E4` | diagnostic routing (when the btst bit is set) |
| `0x042FA` | jmp | Sad Mac `0x00026` | pre-MMU-init check failed |
| `0x0122E` | bra | Sad Mac `0x00026` | Phase 40 NuBus video test failed (`D7=0x1F`) |
| `0x00026` | jmp | `Trap_CrashHandler` `0x02310` | Sad Mac vector → crash display |
| `0x4294E` | btst | — | `SadMac_EarlyPostCrash` routing-table test |
| `0x42956` | computed jmp | (table target) | `SadMac_EarlyPostCrash` re-dispatch |

### 7.2 Early DiagPOST result checks → `DiagMon_FailureEntry` (0x4391A)
`0x435B8` (test 0x01), `0x435EE` (test 0x11), `0x4373C` (test 0x13/0x05 block),
`0x43912` (completion `tst.w D7w`).

### 7.3 Gauntlet result checks → `DiagTest_FailureHandler` (0x439E8)
`0x43752`(84) `0x43768`(86) `0x4377E`(85) `0x43794`(87) `0x437AA`(88)
`0x437C0`(89) `0x437D6`(8A) `0x437EC`(8B) `0x43802`(8C) `0x43818`(8D)
`0x43834`(8E). (This handler *reports* the failure over CUDA and **continues**;
`D6==-1` means "skipped". The real halt is at the end via 0x4391A.)

### 7.4 Completion → `DiagMon_Enter` (0x43D98)
`0x4393A` (after FailEntry SCC emit), `0x4396E`, `0x4399C` (VIA path).

### 7.5 Terminal spin loops (where the boot ENDS UP stuck)
| Offset | Symbol | Loop |
|--------|--------|------|
| `0x42AA4` | inside `SadMac_EarlyPostCrash` | Test-Manager SCC monitor — polls SCC ch-A `(0x2,A3)`/`(0x6,A3)` forever |
| `0x43DCE` | `DiagMon_PollLoop_WaitTimerBit` | `btst #16,D7 ; beq` — waits for VIA1-timer bit forever |
| `0x07A5A` | DiagMon SCC serial wait | `dbra` pair — infinite spin waiting for an SCC byte |

### 7.6 Catch-all: exception vectors
Any **bus error / address error / illegal instruction / privilege violation /
unimplemented Line-A/Line-F** during boot vectors through the active VBR table
to the `Trap_*` handlers (`Trap_BusErrorHandler` 0x2A80, `Trap_ExceptionHandler`
0x26A0, `Trap_PrivilegeViolation` 0x27C0, `Trap_DefaultHandler` 0x280E), which
display Sad Mac or fall into the monitor. **This is the "something it didn't
like" catch-all** and is exactly outcome (b) above: the MMU-enable `rts` faults,
the bus-error vector (`RAM[0x8]`) is null, so the CPU runs off into garbage.
These cannot be enumerated as fixed branch sites — they fire from *wherever* the
faulting instruction is — so the test detects them via the "diverged to invalid
PC" path instead.
