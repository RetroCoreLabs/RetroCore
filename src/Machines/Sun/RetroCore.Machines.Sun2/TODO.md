# Sun-2 — Outstanding Work

```status
package: RetroCore.Machines.Sun2
phase: 7 / 8 cadence (boots: POST completes, PROM monitor reached, bwtwo painted)
boots: yes
tests: 50 passing in 12s, 0 failing (the /50 boot test and the POST diagnostics are [Explicit] — real, but off the default run)
blocker: none for the /120, which is the variant that matters. The /50 does not boot and is DEPRIORITISED by the user (2/120 and Sun-3/60 are what count)
```

> **Boots as of 2026-09-02.** POST runs to completion, the PROM leaves boot state, takes
> timer interrupts, initialises the keyboard, paints the bwtwo and settles in the monitor's
> console-input idle loop at `0xEF5370`. Locked in by
> `Sun2_120BootTests.Sun2_120_Boot_ReachesPromMonitor`, which asserts on behaviour (boot
> state cleared, timer interrupts arriving, the tick cell advancing, framebuffer non-empty)
> rather than a PC range — verified to go red when the fix is removed.
>
> Six faults, each hiding the next:
>
> 1. **OBIO frame-0 PROM alias, in the wrong layer.** POST verifies its own image through a
>    mapping of the low 32 KB onto OBIO frame 0, comparing a `MOVES` read under SFC=6 against
>    an ordinary data read. The redirect must keep the FULL low 16 bits of the virtual
>    address — `promData[0x7FFF]` is `0xFC`, while the page offset alone gives
>    `promData[0x07FF] = 0x79` and the legacy's `promBase | (va & 0xF800)` gives
>    `promData[0x7800] = 0x00`. So it belongs in `Sun2BootTranslator`, where the virtual
>    address is still intact; as a bus alias it does nothing, the MMU having already folded
>    the address down.
> 2. **Unmapped accesses returned `0xFF` instead of faulting.** The PROM detects which
>    optional boards are fitted by whether the touch bus-errors. `WireUnmappedAccessPolicies`
>    now raises a timeout on OBMEM/MBMEM/MBIO.
> 3. **`ExecuteOne` instead of `ExecuteOneSafe`**, so the resulting bus error escaped the run
>    loop instead of becoming a 68010 exception frame.
> 4. **Chips installed only on the flat boot surface, never in the MMU's spaces.** Post-boot,
>    OBIO held nothing but the PROM, so every I/O register read `0xFF`.
> 5. **OBIO device addresses.** SCC2/STC/RTC live at the LOW aliases `0x2000`/`0x2800`/`0x3800`,
>    not the legacy constructors' `0x7F_xxxx` — whose windows overlap the legacy's own PROM
>    range and so cannot all be right.
> 6. **The timer and the RTC were swapped.** The legacy's OBIO *offset* decode
>    (`MachineSun2Memory.cs:1274-1284`) puts the STC at `0x2800` and the RTC at `0x3800`, the
>    opposite way round from its own constructors. With them swapped the PROM's writes to
>    `0x2800` landed on the RTC, the AM9513 was never armed, no interrupt of any kind was ever
>    taken, and POST spun for ever at `0xEF0B56` waiting for a tick counter nothing advanced.
>
> The AM9513 was also absent entirely (now wired, cpuHz/4, IPL 7 / 5), as was the Sun-2
> keyboard protocol responder (legacy `SccKbdMouse_OnTxData:1637`; the Sun-2 identity byte is
> `0x02`, NOT the Sun-3's `0x04`).
>
> **Priority: the /50 is deprioritised.** Ronny, 2026-09-02: the /120 and the Sun-3/60 are the
> variants that matter. The /50 notes below stay for whoever picks it up later; its test is
> `[Explicit]`, so it is off the default run but still real and still red when named.
>
> **The Sun-2/50 (VMEbus) does NOT boot, and it is a real fault — not a missing PROM.**
> `Sun2TestFixtureFactory` reads the PROM images from the machine's ROMs folder through the ROM
> lookup and fails the test if the one it needs is absent, so `Sun2_50_Boot_ReachesPromMonitor` has been running against a
> genuine VMEbus image all along. (An earlier note here wrongly blamed a missing file.)
>
> Measured 2026-09-02: the /50 reaches 19 DIAG checkpoints, stalls at DIAG `0x00BF` / PC
> `0xEF0DF4`, never leaves boot state, paints nothing, and reads unclaimed OBIO `0x7F021F`
> **6.47 million times** — a spin on a device that is not there. It also writes
> `0x7F2800`/`0x7F2802`/`0x7F2803`.
>
> **That last point is the key: the two variants use DIFFERENT OBIO addresses.** The /120 PROM
> uses the low aliases (`0x2000`/`0x2800`/`0x3800`, proven by observation); the /50 PROM uses
> the `0x7F_xxxx` forms. The shared `Scc2BaseAddress` / `StcBaseAddress` / `RtcBaseAddress`
> constants can therefore only ever be right for one variant at a time — they need to move into
> `Sun2MachineConfig` alongside `PromBaseAddress` / `BwTwoBaseAddress` / `Scc1BaseAddress`,
> which are already per-variant. Do that before chasing what `0x7F021F` is.
>
> **The discovery path now works.** The PROMs are installed at the media root
> (`…OneDriveDocumentsRetroCoreMachinesSun2ROMs`), so `new Sun2Machine()` — what a real
> host calls — finds one and boots. That path had never been exercised: every test supplies a
> PROM directly, so the machine could pass the whole suite and still start dead for a user.
> See the README section "Where the boot PROM comes from", and the `[Explicit]` diagnostic
> `ReportDiscoveryConstructorFindsPromOnDisk`.
>
> **Not yet verified in retrocore-cli.** The fixes are all in `Sun2Machine`/`Sun2BootTranslator`
> construction — bus spaces, translator, device scheduler, IRQ routing — which both hosts get
> from the same factory, and the SDL host has no Sun-2-specific hook. So it SHOULD behave
> identically, and the Avalonia path it is verified on is the stricter of the two (its blitter
> gates on `HasNewFrame`; the SDL one does not). But it has not been run there: retrocore-cli has
> no headless mode, it opens a window and plays sound, so that check is the user's to make.
>
> **Technique worth reusing:** follow POST by its DIAG checkpoint codes rather than the PC — a
> legitimate 21-million-instruction memory test and a real hang are indistinguishable from the
> PC alone. To find where firmware expects a device, install a recording unmapped-access
> handler on the space and read off what it touches. Diagnostics are in
> `tests/Sun2StallDisasmDiagTests.cs`, `[Category("Diagnostic")]`.
Sun-2 Wave 4 shipped 7-phase scaffolding + full chip-graph wiring + boot-mode reset-vector overlay (commits `fb76ee98c`, `9e0840fe3`, `e1afc200c`). 31 tests passing; 2 honestly `[Ignore]`'d boot regression tests.

The chip framework is solid. What remains is the work to get an actual PROM monitor running and the rough edges around incomplete chip dependencies.

## The real boot path, in order (measured 2026-09-02)

Do these in order; the later ones are unreachable until the earlier ones land.

- [x] **PROM actually loads.** Default variant /120, probe every known filename, log a
      miss loudly. Was: silent empty PROM → `PC=$FFFFFFFF`.
- [ ] **Install a `Sun2BootTranslator` and set `_cpu.State.Translator`.** Today
      `Sun2Machine.cs` sets `Translator = null`, so the CPU uses a flat bus and the
      function code is ignored entirely. Model it on
      `Machines.Sun3\src\Mmu\Sun3BootTranslator.cs` (that machine boots SunOS to
      `login:` and solves this exact problem): FC=3 → `SpaceControl`, pa = VA, no MMU;
      FC=6 while `BOOTn == 0` → `pa = promBase | (va & promMask)`, space OBIO — legacy
      makes NO instruction/data distinction (`MachineSun2Memory.cs:891-897`); otherwise
      `Sun2MMU.Translate`. Note `Sun2MMU.Walk` currently returns OBIO for FC=3
      (`Chips.Sun\src\Sun2MMU.cs:300-305`), so the translator must override it.
- [ ] **Declare and populate ControlSpace.** Add `.Space(SpaceControl, "ControlSpace")`
      to the builder chain and install the wrappers (they are constructed at
      `Sun2Machine.cs:324-330` and installed nowhere). Shape: `Sun3Machine.cs:1231-1260`.
- [ ] **Add the two chips POST actually dies on.**
      `Sun2IdpromChip` — decode `(addr & 0x08) != 0 && ((addr>>1) & 7) == 4`, byte index
      `(addr>>11) & 0x1F`, even byte addresses only; content from legacy
      `SunDevices.cs:183-191`, byte 1 = `0x01` Multibus / `0x02` VMEbus. This is the
      compare at `0xEF01D4` that currently fails.
      `Sun2SystemEnableRegister` — selector `((addr>>1) & 7) == 7`, bytes `0x0E`/`0x0F`,
      flags per `SunDevices.cs:266-308`; owns `BOOTn` (bit 7) that the translator reads.
- [ ] **THE CURRENT WALL (measured 2026-09-02, after FC=3 landed).** POST now reaches
      213 distinct PCs and stalls in a 6-instruction spin at `0xEF0F0A`-`0xEF0F18`:

      ```
      0F0A: MOVES.B (A5),D0    ; read via SFC
      0F0E: CMP.B  (A5),D0     ; compare with a NORMAL read of the same address
      0F10: BEQ.S  0F02        ; equal -> continue the walk
      0F12: BCLR   #7,D2       ; record failure
      0F16: ADDQ.L #1,D3       ; count
      0F18: BRA.S  0F0A        ; retry the SAME address for ever
      ```

      `0F02`-`0F08` never execute, so the branch is never taken. State at the stall:
      **SFC=6, DFC=3, A5=0x00007FFF, D0=0xFC**, D3 climbing (retry counter).

      So the `MOVES.B` is a supervisor-PROGRAM read, which the boot translator correctly
      sends to PROM offset `0x7FFF` (=0xFC), while the `CMP.B` is a normal supervisor-DATA
      read of the same VA and goes through `Sun2MMU`. They differ, so the PROM decides its
      own image does not read back.

      **Two hypotheses have now been tested and BOTH are wrong. Do not repeat them.**

      1. *"The PTE writes are not reaching the wrappers."* They are. The pagemap wrapper
         claims `sel <= 0x03` and both `$0000` and `$0800` have `& 0x0F == 0` with bit 3
         clear, so nothing else claims them first — matching legacy's rule exactly
         (`MachineSun2Memory.cs:966-983`: under FC=3, A3 set goes to the CPU devices, A3
         clear goes to `_mmu.Write`). Measured after POST:
         `pagemap[VA 0x7FFF] = 0xFE600000`, non-zero.

      2. *"`Sun2MMU` is not honouring the PTE."* It is, and faithfully. Measured:
         `Translate(VA 0x7FFF, FC=5) -> ok=True, pa=0x000007FF, space=1 (OBIO)`. That is
         byte-identical to the legacy formula
         `physicalAddress = (pte & 0xFFF) << 11 | (address & 0x7FF)`
         (`Emulated.HW/Sun/MMU/Sun2/Sun2MMU.cs:545-546`) — PFN 0, offset `0x7FF`.

      **A trap for whoever picks this up.** `Sun2MMU.cs:548-551` in the legacy contains a
      "PROM special case: OBIO page frame 0 redirects to boot PROM at 0xEF0000". It is
      inside `#if _map_rom_`, and **`_map_rom_` is defined nowhere in the solution** — the
      symbol appears exactly once, in that `#if`. The redirect is DEAD CODE and legacy does
      not do it. Do not implement it on the strength of the comment; I nearly did.

      So the port faithfully reproduces legacy here, and the PROM's compare still fails.
      That means the divergence is EARLIER: the PTE the PROM writes, or the data it based
      that PTE on, must already differ from a real machine. The next move is to trace the
      writes into the pagemap during POST (address, value, order) and compare against a
      legacy run of the same PROM, rather than reasoning forward from the stall.

      **Set expectations first: the LEGACY Sun-2 has no verified boot either.** Its only
      boot test, `Emulated.Tests/SUN2/Sun2BootScreenTests.cs`, asserts just two things — the
      CPU does not crash during PROM diagnostics, and a 1152x900 display buffer exists
      (`:30, :50, :60-61`). It never checks for a banner, a monitor prompt, or any screen
      CONTENT. So there is no evidence anywhere in this repository that a Sun-2 has ever
      reached its monitor, in either codebase. Sun-2 is an UNFINISHED machine, not a port
      regression — budget for it accordingly.

      (I could not run the legacy test to compare PC progress: building `Emulated.Tests`
      was blocked by another session's `testhost` holding its DLLs, and killing another
      session's process is not on.)

- [ ] **Fix the diag / buserr wrapper decode.** `Sun2DiagRegister.cs:59` and
      `Sun2BusErrRegister.cs:59` match fixed absolute addresses; the Sun-2 rule is
      selector-based over the whole VA — `(addr & 8) != 0 && ((addr>>1) & 7) == 5` for
      diag, `== 6` for buserr (reading its low byte clears it).
- [ ] **Delete the 8-byte reset overlay** (`Sun2Machine.cs:614-622`) once the translator
      lands — the FC=6 boot redirect covers the reset vector the way real hardware does,
      and the overlay otherwise shadows RAM 0..7 for ever.

## Boot-to-monitor (previously believed to be the headline blocker)

- [ ] **Lift Sun-2/120 monitor PC range from legacy traces.** No boot-status memory entry exists for Sun-2 today. Run the legacy emulator's PROM POST with full tracing, identify the PC range where the monitor's main loop sits, then unblock `Sun2_120_Boot_ReachesPromMonitor` in `tests/Sun2_120BootTests.cs`. Source-of-truth: `Emulated.Machines/Sun/Sun2/MachineSun2.cs` + console output of legacy boot.
- [ ] **Sun-2/50 (VMEbus) boot status.** Currently `[Ignore]`'d as a "stretch goal". Verify legacy boot status first — if legacy doesn't boot 2/50, document and keep ignored.
- [ ] Replace `Sun2_120_PromPost_AdvancesPastResetVector` (probe-only) with a real monitor-loop assertion once the PC range is known.

## Chip dependencies missing from `Chips.*` ecosystem

- [ ] **AM9513 timer**: legacy uses it for IPL 5 (system timer) + IPL 7 (NMI / RTC tick). Not yet in `Chips.*` NuGet. Sun-2 PROM POST may stall waiting for the system timer interrupt. Port the AM9513 — likely from `Emulated.HW/AMD/Timer/Am9513/` analogous to the `Am9513STC.cs` already in `Chips.Amd` (but that's a different variant — verify).
- [ ] **3C400 Ethernet install**: legacy install was commented out (`_e3c400 = null` in `MachineSun2Memory.cs:531`). Not blocking POST; document whether SunOS/NetBSD networking expects it.

## Sun2MMU chip ergonomics

- [ ] **Add `BootMode` toggle to `Sun2MMU`** in `src/Chips/RetroCore.Chips.Sun/src/Sun2MMU.cs`. Currently `Sun2Machine` works around the missing toggle via `SystemBus.InstallOverlay` mirroring the first 8 PROM bytes. The legacy `Emulated.HW/Sun/MMU/Sun2/Sun2MMU.cs:548-552` has a `_map_rom_` boot-mode flag that redirects OBIO page-frame-0 to PROM at `0xEF_0000`; porting that flag to the NuGet MMU lets the overlay go away and matches legacy behavior 1:1.

## FC=3 dispatch wiring

- [ ] **Wire `ControlSpace = 7` to the MC68K CPU's FC=3 dispatch.** The 6 FC=3 chip wrappers (segmap / pagemap / contextUser / contextSystem / diag / buserr) are defined and unit-testable in isolation but the MC68K CPU's FC=3 reads/writes don't currently route to that memory space. The CPU needs to consult `cpu.State.FunctionCode == 3` and redirect to the ControlSpace handler. Required for Sun-2 OS context-switch + page-table reload code to work.

## Per-chip integration notes for follow-up

- [ ] **SunBwTwo VSYNC IRQ level** wired to IPL 6 matching legacy. Verify against MAME / NetBSD Sun-2 driver expectations — Sun-2 may actually use a different IPL for vsync vs SCC.
- [ ] **Mouse**: SCC #1 channel B (the mouse line) has no `SunSerialMouse` attached, so host mouse movement reaches nothing. The keyboard on channel A is done (`IInputMachine`).

## Tests + perf

- [ ] **Real ROM boot fixture**: load a `bootrom_R.bin` from a `Roms/` test asset folder, verify the embedded Sun-2 PROM array matches it byte-for-byte. Guards against bit-rot in the lifted byte arrays.
- [ ] **Perf gate baseline**: current 9.8M instr/sec is the floor. Tight-NOP loop is not representative — add a "PROM POST first 100K instructions" benchmark once Reset+overlay is verified to execute through real PROM code.

## Documentation

- [ ] **Update briefing** (`src/docs/architecture/sun2-machine-port-briefing.md`) with the resolved unknowns once they land: monitor PC range, BwTwo IRQ level, SunOBIE scope, EthernetE3C400 dedup decision.
- [ ] **CHANGELOG.md** for `Machines.Sun2` once a stable boot-to-monitor lands.

## Out of scope (do not pursue)

- Color frame buffers (`SunCgTwoBoard`) — Sun-2 had an optional VME color board; defer indefinitely.
- VMEbus expansion devices beyond the on-board chipset.
- Multibus expansion beyond the SCSI board (sc0) + 3C400: Xylogics 450/451 SMD (xy), Interphase (ip), 9-track (mt, xt) and Archive tape (ar) boards, all named by the PROM.
- Software TLB optimization on `Sun2MMU` — current 81 M translates/sec is fine for the foreseeable future.

---

**Cross-references:**
- Briefing: [`src/docs/architecture/sun2-machine-port-briefing.md`](src/docs/architecture/sun2-machine-port-briefing.md)
- Port-fidelity audit (all consumed chips verified faithful): [`DOCS/Audit_PortFidelity_2026-05-16.md`](../../DOCS/Audit_PortFidelity_2026-05-16.md)
- Sister machine reference: [`src/Machines/Apple/RetroCore.Machines.MacClassic/`](../RetroCore.Machines.MacClassic/)
