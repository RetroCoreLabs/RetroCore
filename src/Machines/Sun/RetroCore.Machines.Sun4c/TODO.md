# Sun-4c machine — plan

**Next:** decode the SS2 POST test that prints "Incorrect Cache Data Compare, CDATA (90000000) Exp = 00040000, Obs = fedcba98" and fix what it finds (handoff: docs/HANDOFF-CACHE-2026-10-30.md); then the cgthree from its real FCode, so the SS1, SS1+, SS2 and IPC draw on their default card.

The spec every step is written against: `src/docs/architecture/sun4c-hardware-spec.md`.

```status
package: RetroCore.Machines.Sun4c
phase: 4 of 9 (clean-room rebuild; spec, MMU, precise SPARC traps and machine bus done)
boots: SS1 OpenBoot 2.9 draws the banner and Sun logo on a TurboGX+ in slot 1, screenshot in screenshots/; SS2 POST passes the cache tag, fill and parity-fill tests and then fails a cache data compare (it goes on to probe the SBus), IPX not rerun; their screen tests are red; SS1+ PROM from reset passes POST, prints its banner on ttya and tries "Booting from: le(0,0,0)vmunix". No OS boots. Every model starts with its PROM in the RetroCore app
tests: 233 passed, 1 failed of 234 (watched 2026-10-30); the failure, a CY7C601 cycle-table throw on the error-mode step, was fixed and its fixture rerun 19 passed; app tests Sun4cMachinesInTheHostTests 4 passed
blocker: SS2 POST "Incorrect Cache Data Compare" (BUGS.md); default cgthree does not draw (wrong layout, BUGS.md); no RAM wait states
note: no QEMU sun4c; MAME sun4_65 runs the same SS1+ PROM (SHA1 276EC5CA...) and is read as SPEC only
```

## Changes made by the Sun-4m session in shared packages (2026-11-01)

Read before the next Sun-4c change; nothing in this folder was touched.

- `CPU.SPARC` has an IEEE floating point model (`SPARCCpu.Fpu`, `SparcFpuModel.MicroSparc`: exceptions, rounding directions, the deferred trap queue) and an instruction timing model (`SPARCCpu.Timing`, `SparcTimingModel.MicroSparc`, microSPARC guide Table 2.0). Both are off by default (`HostFloat` and the existing timing), only the Sun-4m LX turns them on, so the Sun-4c behaves as before. The `HostFloat` gaps are a BUGS.md row.
- `Chips.Sun` has `BytewideEprom`: a boot PROM on an 8-bit bus that counts the byte cycles the CPU runs on it, so a machine can charge their wait time. `Sun4cEprom` (src/Sun4cEprom.cs) does the same job and the two could become one.

## Ground rules for this plan

- **Clean room.** MAME (`src/mame/sun/sun4.cpp`, `src/devices/machine/sun4c_mmu.cpp`), TME 0.8
  (`machine/sun4/sun44c-*.c`, `sun4-timer.c`) and the legacy `Emulated.Machines/Sun/Sun4` code are
  read as a SPECIFICATION. Nothing is ported or translated line by line. Every hardware fact goes
  into the spec doc first, with where it came from; code is written from the spec.
- **Agreeing with MAME is not proof.** MAME marks every sun4c set `MACHINE_NOT_WORKING`. Where a
  Sun document, SunOS or NetBSD header says otherwise, the document wins.
- **No stand-ins.** A part that is not modelled yet fails loudly (throw / BUGS.md entry). No
  register returns a made-up 0, no write is dropped without a spec line saying the hardware drops it.
- **One step at a time, with tests.** Each step ends with NUnit tests that assert the spec, a green
  run that was actually watched, and `pwsh src/eng/scripts/sync-port-status.ps1`.
- **Shared parts.** Agreed with the Sun-4m session (2026-10-29). Users were found by searching
  `Machines.*/src` for each class name. A change to a shared part runs the tests of every machine
  that uses it, and the Sun-4m session is told before CPU.SPARC or Chips.Sun is built:
  - CPU.SPARC: Sun-4c and Sun-4m. Tell the other session before building.
  - Z8530SCC: Sun-2, Sun-3, Sun-4c, Sun-4m, Mac Classic, Mac IIci.
  - SunESPBoard, SunCgThree: Sun-4c and Sun-4m.
  - SunBwTwo: Sun-2, Sun-3, Sun-4c. SunCgSix: Sun-3, Sun-4c, Sun-4m (the LX on-board GX, 2026-10-29). SunCgFour: Sun-3 only.
  - SunLance, SunKeyboardKeys: Sun-2/Sun-3/Sun-4m/Sun-4c. The Sun-4m session is asked before
    either one is changed.
  - SunSerialMouse: Sun-3, Sun-4c.
  - SunIdpromBlob: Sun-4c only. Sun-4m seeds its NVRAM with Sun4mNvramLayout instead (which only
    names the blob in a comment).
  - Intel82072 floppy controller (Chips.Intel): Sun-4c today. Sun-4m does not build one yet;
    when it does, it is shared.
  - Sun-4m only: Sun4mNvramLayout, its Z8530 console wiring and Sun4mBootBundle.

## Wrong things in the current code (to be removed by the steps below)

| What | Where | Why it is wrong | Fixed in |
|---|---|---|---|
| Control space: cache tags / data (0x8, 0x9) and reserved slots read 0 and drop writes; the diagnostic register (0x7) reads 0 | `ReadControlSpace` / `WriteControlSpace` | Made-up values. Cache tags and data are real RAM; the diagnostic register's load value is not in the documents | 4 |
| Flush ASIs 0x0C-0x0E do nothing | `AsiWrite` | Right only while the write-through cache is not modelled; decided with the cache in step 4 | 4 |
| RAM is one block from PA 0 | `BuildBundle` | Per-model SIMM sets, holes and repeats (spec §9) | 7 |

## Steps, in order

### Open points from the spec (settle inside the step that needs them)

- [ ] VA hole edge: VA31:29 equal (Programmer's Model) or VA31:28 all 0 / all 1 (S4-MMU) — spec
      conflict F. Step 2, decided by a PROM test.
- [ ] SEVAR latched or not — spec conflict B. Step 4.
- [ ] MMU RAM contents at power-up — what the PROM reads before writing. Step 7, from the boot trace.
- [ ] A and M bits: the documents say they are set on MAIN MEMORY reads and writes (CS p233). The MMU
      sets them on every access type; whether I/O pages get them too is not stated. Step 7.
- [ ] LDSTUB / SWAP need a writable page on their READ half (CS pp 229-230). The CPU asks the
      translator with `AccessKind.Read` for that half, so a read-only page lets the read through and
      faults only on the write. Precise traps keep it harmless (nothing is written), but the SER
      would record a read, not a write. Step 4.
- [ ] Undefined ASI / reserved control register behaviour — fails loudly until a source shows the
      hardware's answer. Step 4.
- [ ] IDPROM machine types for the SS2, IPX, ELC and SLC (0x55, 0x57, 0x56, 0x54) have no source
      yet. The SS1 0x51 (CS p19-20), SS1+ 0x53 and IPC 0x52 come from the PROMs' own IDPROM checks.
      The 2.9 PROMs (SS2, IPX) use a different Forth layout that is not decoded yet; trace the SS2
      PROM's IDPROM check when it runs far enough. Lead, not decoded: in `ss2-29.rom` at 0x3627E
      the word `unique-key` compares a value with 0xFF, 0x55, 0x57, 0xAA and 0xAC; what that value
      is (the machine type or something else) is not known. The "IDPROM contents are invalid"
      message at 0x36751 is guarded by token 0x540D, which is not decoded either.

### 4. Control space to spec

- [ ] AMD 79C30A on the SS2, IPC, IPX, ELC and SLC: `HasAudio` is false there because nothing
      checked yet says those boards have the chip at 0xF7201000. Find each board's document or PROM
      test before turning it on.
- [ ] AMD 79C30A parts not modelled: the LIU, MUX, MAP and DLC blocks, the D and B channel
      buffers, IR causes, active mode, and the reset values of every register except INIT. Each
      fails loudly now; add them from the data sheet as a PROM or OS reaches them.
- [ ] What the rest of that boot reports: "Unknown device in Sbus slot#1" (the framebuffer card
      has no FCode PROM, step 6).
- [ ] Floppy drive: no drive is modelled, so `Intel82072.DriveResolver` is unset and every drive line
      reads inactive (a machine with the drive unplugged). A drive needs TRK0 / WP / step, AUXIO drive
      select (S) gating which unit answers (CS p21: the drive is unit 1 or 3), and the AUXIO density
      (D) and disk-change (C) inputs.
- [ ] 82072 data commands (read / write / read ID / format / verify / scan) throw: no data path, no
      AUXIO terminal count (T) input on the chip yet, no non-DMA FIFO transfer. Needed when a drive is.
- [ ] UART bypass to SCC1: wired in step 3 (ASI 2, 0xF0000000, A[2:1]); test it from a CPU `lda`.
- [ ] System enable: every bit, incl. software reset of the CPU and the DVMA / cache enables.
- [ ] Sync/async error registers through control space from a CPU `lda` / `sta` (the register rules
      have tests in `Sun4cBusLayoutTests`).
- [ ] SS2 POST "FAILURE: Incorrect Cache Data Compare, CDATA (90000000) Exp = 00040000, Obs =
      fedcba98" (2026-10-30, after the cache landed). Find the PROM test that prints it, decode it
      frame by frame, and see which cache rule is wrong. Lead: 0xFEDCBA98 looks like a pattern the
      PROM stored earlier, 0x00040000 a value it expects a fill or a byte store to leave.
- [ ] Cache parts that fail loudly (throw) until a source says what the hardware does: a DVMA
      write to memory a valid line may hold (does the cache see DVMA writes?); a bus timeout during
      a line fill; a CPU write the MMU faults (its line becomes unknown); a byte or halfword access
      to a tag.
- [ ] Cache parts that are inferred, not stated (written in `Sun4cCacheArrays` remarks): hits,
      fills and write-miss invalidation only while EN_CACHE is set; byte and halfword control-space
      data access through the CD_WE(3:0) byte enables; the SBus taken as idle on every write.
- [ ] Cache line size of the ELC and SLC (`CacheLineBytes` 0: their cache throws when used), and
      of the SS1+ and IPC (16 assumed from the SPARCstation 1; their PROMs hold no vac-linesize).
- [ ] IPX context count: the IPX OpenBoot 2.9 PROM declares mmu-nctx 0x08 (file offset 0x3C8FE),
      the config says 16 from the spec table. The SS2 PROM declares 0x10. Settle before the IPX
      POST is rerun; the cache tag CID width depends on it.
- [ ] Prove the new cache tests (Sun4cCacheArraysTests: fills, hits, write-through, byte lanes,
      MayHold) and the machine's cache path can fail: break each rule, watch the test go red.
- [ ] What a flush writes into a matching tag (S4-Cache page 20 shows only the write strobe). A
      flushed tag reads as unknown until then.
- [ ] Control space 0x7 (diagnostic register) reads 0: "Any access ... will be ignored (with an
      ACK)" (PDF p232) does not say what a load returns. Find the answer or make it throw.
- [ ] ASI 2 VA 0 times out (spec §2).
- [ ] Tests per register.

### 5. Ticking and interrupts

- [ ] The ESP clock from a document. The ESP is ticked at the CPU clock and the chip is told the
      same (`SunESPBoard` `espClockHz`); the SS1+ PROM writes clock conversion factor 5. The NCR
      53C90 data sheet is not on disk. Nuget/BUGS.md "SunESPBoard chip clock".
- [ ] The NCR 53C90 ends a selection timeout after one tick, not after the programmed time
      (Nuget/BUGS.md "NCR 53C90 selection timeout"). The SS1+ PROM selects absent targets.
- [ ] Memory wait states (MHOLD) on cache misses, EPROM fetches and OBIO accesses, from the S4-Cache
      and S4-MMU timing chapters (Nuget/BUGS.md "Sun-4c emulated time has no memory wait states").
- [ ] Integer-unit cycle tables for the IPC, IPX, ELC and SLC: they run one cycle per
      instruction until their data sheets are found. The SS1 can also carry a Fujitsu MB86901A;
      whether its timing matches the L64801 is not checked.
- [ ] Soft-interrupt bits.
- [ ] Tests: timer reaches limit → IPL 14 reaches the CPU when enabled, not when masked.

### 6. Console and first banner

- [ ] cgsix video memory: the TurboGX+ FCode says 4 MB (`/vmsize 4`), `SunCgSix` holds 1 MB. Not
      reached yet.
- [ ] cgthree from its own FCode (`sunw,501-1415.bin`, now in the media folder): DAC and control
      window at 0x400000 (0x20 bytes), frame buffer at 0x800000, 1152x900, card PROM at 0. Decode
      what its words write into 0x400010-0x40001F; `SunCgThree` is shared with the Sun-4m.
- [ ] bwtwo card layout: registers at slot offset 0 and video memory at 0x400000, from no document;
      no bwtwo card PROM found yet (docs/PROM-IMAGES.md).
- [ ] cgsix with slot 1 and the IPX's own GX both fitted: the PROM writes its console on the slot 1
      card (measured), and the host shows only that one; the on-board screen is not shown.
- [ ] SS1+ with a card: the TurboGX+ FCode uses token 0xCA, which ROM Rev. 1.3 does not have. An
      older card PROM (FCode for OpenBoot 1.x) is needed for the SS1+ screen.

### 7. Memory sizing and POST to `ok`

- [ ] RAM bank decode per spec §9 (OBMEM RAM sets per model, today one block from PA 0). The
      PROM probes OBMEM at PA 0x04000000 and 0x05000000 and catches the timeout (2026-10-28 run).
- [ ] Trace our run against MAME `sun4_65` on the same PROM to find the first divergence
      (MAME used as a trace of what the PROM does, not as code).
- [ ] Test: SS1+ reaches the `ok` prompt. Status fence → "boots: OBP ok prompt".

### 8. Keyboard and mouse

- [ ] Test: a key typed at `ok` echoes (needs step 7).
- [ ] Keyboard reset while a host key is held: the keyboard specification answers with that key's
      make code in place of 0x7F; the machine always answers 0x7F.
- [ ] ELC and SLC in the RetroCore app: no PROM image for either is known, so neither has an entry.

- [ ] LANCE ethernet at SBus slot 0 offset 0xC00000, PA 0xF8C00000 (Programmer's Model 4.2.2.1.3,
      Am7990). Wired on the SS1 and SS1+ (`HasLance`): `SunLance` in OBIO, INTR on level 5 (CS p27),
      DVMA through the MMU in context 0 with the top 8 VA bits all ones (spec §10). Still open:
  - [ ] The other variants: find each board's document or PROM before turning `HasLance` on.
  - [ ] Access size: the documents say halfword; a byte or word access is not refused yet.
  - [ ] What the LANCE does after a DVMA error: not documented, so it throws.
  - [ ] No host network attached: transmitted frames go nowhere, nothing is received.
  - [ ] Speed: with the LANCE ticked every CPU clock, the 800-million-instruction SS1+ boot took
        8 min 3 s, against 5 min 50 s without it (2026-10-29). Not yet measured where the time
        goes. The perf gate runs on the SS2, which has no LANCE, so it does not see this.

### 9. Toward SunOS (detail written when step 7 is done)

- DVMA gated by the system enable bits (ESP and LANCE DVMA already go through the MMU in context 0).
- Boot from a disk mounted on "scsi0" (the slot works; no SunOS disk tried yet), NVRAM boot
  settings, LANCE host network, framebuffer render.
- SS2 PROM: `ss2-29.rom` (OBP 2.9) is in the media folder since 2026-10-28, from the oldsilicon.com
  archive (docs/PROM-IMAGES.md). Boot it from reset the way the SS1+ test does.

## Reference material

- **Sun documents (the authority)** — kept outside the repo in the Sun documentation archive
  (`AllDoc/sparc`): *SPARCstation 1 Programmer's Model* (Jun 1989), *SPARCstation 1 S4 Chip Set*
  (960-1043-03, Jan 1990), *SBus Specification B.0* (800-5922-10), *SPARCengine 1E CPU Card User's
  Manual* (800-8137-02).
- NetBSD `sys/arch/sparc` (local release-11 source tree) — kernel view of the same hardware.
- `src/docs/architecture/sun4c-machine-port-briefing.md` — the original port briefing.
- `src/docs/sun-reference-emulators.md` — which reference emulator implements what.
- `docs/PROM-IMAGES.md` (this package) — PROM images; the SS1+ image is in the media root under
  `Sun4c/ROMs/525-1108-05_1.3_ver_4.bin`.
- `CHANGELOG.md` (this package) — history of what has landed.
- Boot tracer: `dotnet test tests --filter Sun4cSS1PlusBootTracerTests -nodeReuse:false`.
