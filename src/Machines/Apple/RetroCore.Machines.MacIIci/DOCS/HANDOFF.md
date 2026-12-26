# Mac IIci — Handoff Document

**Last updated:** 2026-05-19 PM4
**Status:** Boot runs **18,146,624 ROM instructions** then jumps to uninitialised low RAM (`PC=0x000040A4`). Two real-hardware fixes landed this session; nine boot patches disabled. New stall is in `SlotVInstall` Toolbox trap territory.

**Full paths to every artifact this handoff references:**

| Artifact | Path |
|---|---|
| This handoff | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\HANDOFF.md` |
| BIOS walkthrough | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\BIOS_POST_Walkthrough.md` |
| Walkthrough plan | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\BIOS_POST_Walkthrough_PLAN.md` |
| Machine class | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs` |
| Boot patches (DISABLED) | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\src\BootPatches\MacIIciBootPatches.cs` |
| Exploration tests | `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\tests\MacIIciBootExplorationTests.cs` |
| macemu reference | `E:\Dev\Emulators\68k\macemu\docs\mac-memory-map-reference.md` |
| MAME source | `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp` |
| NetBSD mac68k | `E:\Dev\Emulators\os\netbsd\sys\arch\mac68k\` |
| Ghidra ROM | `368CADFE - Mac IIci.ROM` (active in Ghidra MCP) |

---

## 1. What changed this session

### Fix #1 — VIA1 Port A model-ID strap (commit `eda7c60fe`)

**File:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs` (`Reset()` method, after `_via1.Reset()`)

**Change:** added `_via1.SetPortAInput(0xC7)` so VIA1 Port A reads return the IIci's hardware-strap bits.

```csharp
// PA0=1 (must be 1 on IIci/IIfx or ROM forces diagnostic boot)
// PA1=1 (model ID bit 0)
// PA2=1 (model ID bit 1)
// PA4=0 (not IIfx)
// PA6=1 (model ID bit 3)
// PA7=1 (SCC-related strap)
_via1.SetPortAInput(0xC7);
```

**Source:** MAME `maciici_state::via_in_a()` returns `0xC7`.

**Why this mattered:** Without it, VIA1 PA read as `0x00`, the ROM thought the machine was NOT an IIci, and routed boot to the AppleTalk hardware-fault diagnostic mode at `SCC_SerialMonitor_StateMachine` (`PC=0x40842AA4`). The PA0 = 1 strap is the critical bit.

### Fix #2 — Boot patches disabled (commit `a284dd173`)

**File:** `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\src\MacIIciMachine.cs` (`Run()` method)

**Change:** the per-instruction `_bootPatches.Apply(_cpu)` call is commented out.

**Why this matters:** Per the user's **non-negotiable global rule** (`feedback_no_rom_bypass_hacks`), no ROM bypass hacks in ANY project. Boot patches BP0..BP9 were short-circuiting POST tests and timing loops; they're now off. The hardware emulation must satisfy POST naturally.

The `MacIIciBootPatches` class still exists in source but is no longer invoked. **Do not re-enable.**

### Diagnostic infrastructure (commits `d6b307bab`, `bdeb6b499`, `b6e9a37ff`)

Three new NUnit tests in `MacIIciBootExplorationTests.cs`:

1. `RealRom_TraceD2_AtEachDispatcherReentry` — captures every D2 value at POST_DispatchTests entry. Showed the fault key `0xFD05`.
2. `RealRom_FindWhereD2_BecomesFD05` — finds the moment D2 first takes the fault value.
3. `RealRom_Boot_FindFirstNonRomPc` — stops the moment PC leaves the ROM mirror window. **This is the regression test to watch.** Currently lands at `PC=0x000040A4` after step 18,146,624.
4. `RealRom_Boot_CompositeBootProgressLandmarks` — 35-landmark map of the boot path with hot-PC histogram. Sets the regression baseline.
5. `RealRom_ProbeBus_ChipInitDispatcherAddress` — verifies bus mapping for ROM mirrors.

All tests are in **Release mode** + **maxSteps = 200_000_000** for speed. 200M instructions runs in ~2 seconds.

### Documentation (commits `dc2909420`, `146b39645`, `caee08b20`, `9c652c168`, `b5c317664`)

`BIOS_POST_Walkthrough.md` is now ~90% complete:

- Phase 0 (plan) ✅
- Phase 1 (reset + early POST) ✅ with mermaid
- Phase 2 (POST_DispatchTests) ✅ with descriptor table decode
- Phase 2.5 (failing VIA1 test) ✅
- Phase 3 (POST_RouteResult) ✅ with mermaid
- Phase 4 (POST_NormalBootEntry chain) ✅
- Phase 5 (SCC fault monitor) ✅ with mermaid
- Phase 6 (composite landmark test + index) ✅
- Hardware memory map + macemu critical findings ✅

### Ghidra annotations (across the session)

All annotations persisted in `368CADFE - Mac IIci.ROM`. Verified to survive reboot. Key names:

- `POST_Main` @ `0x40002E00`
- `POST_DispatchTests` @ `0x40002F18` (rich plate comment with dispatcher algorithm)
- `POST_RouteResult` @ `0x400008E0`
- `POST_NormalBootEntry` @ `0x40041118`
- `POST_FailureDescriptorTable` @ `0x40003800`
- `POST_Test01_VIA1_DecodeAliasProbe` @ `0x40003064`
- `POST_Test01_InnerProbe_WalkVIADecode` @ `0x40003124`
- `POST_Test01_Classifier_VIARegisterRMW` @ `0x4000321A`
- `POST_ChipPointerTable_Standard` @ `0x400033E8`
- `POST_ChipPointerTable_Extended` @ `0x4000348C`
- `POST_ChipPointerTable_Minimal` @ `0x40003530`
- `POST_ChipPointerTable_Disabled` @ `0x40003344`
- `SCC_MonitorBlock_Entry` @ `0x400429AC`
- `SCC_LoadChipPointers_FromUSP` @ `0x40042E48`
- `SCC_Init_FromRegisterPairTable` @ `0x40042E76`
- `SCC_Poll_ChA_RR0_RxByte` @ `0x40042F6A`
- `VIA1_T2_DelayTickAndDecrement` @ `0x40042F3E`
- `SCC_SerialMonitor_StateMachine` @ `0x40042AA0`
- (plus ~14 SCC monitor sub-labels documented in Phase 5)

---

## 2. Current boot progress

| Step | Landmark | Phase |
|------:|----------|-------|
| 1 | `ResetEntry` (`ROM+0x008C`) | 1 |
| 12 | `POST_Main` (`ROM+0x02E00`) | 1 |
| 27 | `POST_DispatchTests` (`ROM+0x02F18`) | 2 |
| 37 | `POST_Test01_VIA1_DecodeAliasProbe` (`ROM+0x03064`) | 2.5 |
| 178 | `POST_Test01_Classifier_VIARegisterRMW` (`ROM+0x0321A`) | 2.5 |
| 309 | `POST_RouteResult` (`ROM+0x008E0`) with D2=0 (normal-boot) | 3 |
| 317 | `POST_NormalBootEntry` (`ROM+0x41118`) | 4 |
| 328 | `POST_DispatchTests` re-entry (`ROM+0x4142C`) | 4 |
| ~5M | RAM walking-bit pattern test (D0=D1=D2=`0x6DB6DB6D`) | 4 |
| **18,146,624** | **Last ROM PC: `ROM+0x05C58`** | 4 |
| 18,146,625 | `PC=0x000040A4` (uninitialised low RAM) | ⛔ stall |

**Before this session:** boot stalled at step 3,646,749 inside the SCC fault monitor. We've moved ~5× further into the boot.

---

## 3. The current stall — `SlotVInstall` handle dereference

**State at the bad JSR:**

```
Last ROM PC: 0x40805C58 (ROM+0x05C58)
Jumps to:    0x000040A4 (uninitialised low RAM)

D0=0x00000000  D1=0x0000A06E  D2=0x4080006E  D3=0x0000FFFF
D4=0xFFFFFFFF  D5=0x00000000  D6=0x00000000  D7=0x00030005
A0=0x003D7C64  A1=0x00000004  A2=0x000040A4  A3=0x0000409C
A4=0x40809AE6  A5=0x007AF9A0  A6=0x40800186
USP=0x00000000 SSP=0x003D7BEE
```

**Disassembly at the failure site:**

```
40005c3a: movem.l {regs}, -(SP)
40005c3e: move.l (0x4,A0), -(SP)        ; push handle's other field
40005c42: moveq #5, D0
40005c44: A06E                            ; SlotVInstall A-line trap
40005c46: bne.b +0x22                     ; if trap error, skip
40005c48: movea.l (A0), A2                ; A2 = master pointer (= 0x000040A4)
40005c4a: movea.l A2, A3
40005c4c: bsr 0x05C12                     ; handle validation
40005c4e: bne.b +0x10                     ; if NE, skip
40005c50: movem.l {regs}, -(SP)
40005c54: movea.l (0x14,A0), A0           ; A0 = (A0+0x14)
40005c58: jsr (A2)                        ; <-- jumps to 0x000040A4 (bad)
```

`A06E` is the **`SlotVInstall`** A-line trap. It allocates a handle, then the code dereferences the master pointer and calls it via `JSR (A2)`. The master pointer is `0x000040A4` — uninitialised low RAM.

**Root-cause hypothesis (in order of likelihood):**

1. **Built-in slot 0 declaration ROM missing.** On real IIci hardware, pseudo-slot 0 (the built-in video / RBV) exposes a declaration ROM that contains the VBL task code `SlotVInstall` is supposed to register. Our emulator doesn't currently provide this declaration ROM, so the trap installs a pointer to memory that nobody populated.
2. **A-line trap dispatcher not properly initialised.** The trap might rely on a System Heap dispatch table that earlier ROM code should have built — and didn't, because some chip read returned the wrong value.
3. **Memory Manager 24-bit/32-bit mode.** Less likely now (the value `0x000040A4` could just be where the System Heap allocator returned the handle), but worth ruling out — verify `MemSysLock` (low-mem `0x0B22`) bit 0 setting.

**See full analysis in:** `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\project_maciici_slotvinstall_handle.md`

---

## 4. What's NOT a bug (verified — do not re-investigate)

- **MC68K CPU is correct.** `jmp (d16,PC)`, register access, address-mode decode, master-pointer dereference — all validated by 100k+ single-step tests. CPU computes addresses correctly. Bug is in chip emulation / slot manager / declaration ROM provisioning.
- **Bus mapping is correct.** `RealRom_ProbeBus_ChipInitDispatcherAddress` verifies all ROM mirrors return the same bytes.
- **VIA1 PA strap is correct.** Set to `0xC7` per MAME — confirmed by the boot now reaching Phase 4 successfully.
- **SCC is complete.** Z8530 has all WR0/WR9 commands per datasheet, no asymmetric hacks, EnableAutoLoopback removed.
- **POST Phase 1 / 2 / 2.5 / 3 / 4 entry are correct.** Boot reaches all of them with the right D2 values.

---

## 5. Next session — concrete recipe

### Step 1: identify the slot manager's expectations

Look at Inside Macintosh: Slot Manager for the IIci's built-in pseudo-slot 0 declaration ROM format. Specifically what `SlotVInstall` reads from the slot's declaration ROM to populate the master pointer.

Useful sources:

- `E:\Dev\Emulators\mame\src\mame\apple\maciici.cpp` — search for `slot` / `nubus` / `bootrom` declarations
- `E:\Dev\Emulators\68k\macemu\BasiliskII\src\slot_rom.cpp` — Basilisk's synthetic slot ROM builder
- `E:\Dev\Emulators\os\netbsd\sys\arch\mac68k\nubus\` — NetBSD's slot manager driver source

### Step 2: locate the calling site

`A6 = 0x40800186` was the return address. Disassemble around `ROM+0x00186` in Ghidra to find the function that's calling into ROM+0x05C3A. This is the loop that's iterating through slots.

### Step 3: trace what should write to `*0x000040A4`

Empirically: write a tracer that watches for the first WRITE to address `0x000040A4` and reports the PC + register state. Run from step 0 to 18M and see if anything ever writes there. If nothing does, that's the missing chip behaviour we need to implement.

### Step 4: implement the missing declaration ROM (if confirmed)

Per `feedback_no_rom_bypass_hacks`: implement the real hardware behaviour, do not patch around it. The IIci built-in slot 0 declaration ROM is real hardware — add it as a memory-mapped region on the system bus, populated with the byte sequences MAME shows.

### Step 5: validate

After the fix, `RealRom_Boot_FindFirstNonRomPc` should report a NEW failure point (not `0x000040A4`). `RealRom_Boot_CompositeBootProgressLandmarks` should reach more landmarks. Add the new landmarks. Repeat.

---

## 6. Hard rules — do not violate

From `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\feedback_no_rom_bypass_hacks.md`:

- **No boot patches.** The `MacIIciBootPatches.Apply()` call stays commented out forever. The class can stay in source for reference, but never re-enabled.
- **No try/catch swallowing failures.**
- **No retry-on-fail wrappers.**
- **No fake values in production code paths.**
- **No silent fallbacks.**
- **No conditional code paths gated on env vars or feature flags to dodge known bugs.**
- **Fix the producer, never the consumer's expectation.**

Per `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\feedback_xml_doc_comments_required.md`:

- **Always thorough XML doc comments** + inline `//` comments on non-obvious lines.
- Every address constant cites its source.
- Hardware tables in markdown under `/docs`, link from source (per §32 of the C# coding standards).

Per `feedback_run_tests_automatically`:

- Run tests yourself via Bash. Don't ask the user to run them.

---

## 7. Important commits this session

```
b6e9a37ff  MacIIci tests: bump maxSteps 10M -> 200M for Release-mode runs
a284dd173  MacIIci: disable boot patches (feedback_no_rom_bypass_hacks)
eda7c60fe  MacIIci: wire VIA1 Port A model-ID strap bits — BOOT NOW PAST SCC STALL
bdeb6b499  MacIIci tests: 35-landmark map + first-non-ROM-PC trap
caee08b20  MacIIci BIOS walkthrough: Phase 6 composite landmark test
146b39645  MacIIci BIOS walkthrough: Phase 3 + Phase 4 chapters
dc2909420  MacIIci BIOS walkthrough: Phase 2.5 + Phase 5 — fault path resolved
d6b307bab  MacIIci tests: D2-trace at POST_DispatchTests reentry reveals fault key 0xFD05
9c652c168  MacIIci BIOS walkthrough: add real IIci hardware memory map reference
b5c317664  MacIIci BIOS walkthrough: critical findings from macemu memory-map reference
```

(Earlier session commits ee88018d4 — BP3 LEA+JMP fix — were REVERTED in `a284dd173`. Don't restore.)

---

## 8. How to run the regression suite

Release-mode boot landmark test (≈2 sec, 200M instructions):

```pwsh
dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_FindFirstNonRomPc" `
    --configuration Release --nologo --logger "console;verbosity=detailed"
```

Full composite landmark test:

```pwsh
dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --filter "FullyQualifiedName~RealRom_Boot_CompositeBootProgressLandmarks" `
    --configuration Release --nologo --logger "console;verbosity=detailed"
```

All MacIIci tests (full suite):

```pwsh
dotnet test E:/Dev/Repos/Ronny/RetroCore/src/Machines/Apple/RetroCore.Machines.MacIIci/tests/RetroCore.Machines.MacIIci.Tests.csproj `
    --configuration Release --nologo
```

Port-status sync (mandatory after every Machines.* change):

```pwsh
pwsh E:/Dev/Repos/Ronny/RetroCore/src/eng/scripts/sync-port-status.ps1
```

---

## 9. Memory file index (RetroCore project memory)

All in `C:\Users\ronny\.claude\projects\E--Dev-Repos-Ronny-RetroCore\memory\`:

- `project_maciici_scc_post_probe_hypothesis.md` — earlier session, now superseded but historical context
- `project_maciici_slotvinstall_handle.md` — **current stall analysis (read this first)**
- `feedback_no_rom_bypass_hacks.md` — global non-negotiable rule
- `feedback_xml_doc_comments_required.md` — XML doc + inline comment requirement
- `feedback_blame_us_not_third_party.md` — when a third-party PROM crashes deterministically, 99% it's our config

---

## 10. Final state summary

| Aspect | Status |
|---|---|
| Boot reaches Phase 1-2-2.5-3-4 entry | ✅ |
| SCC fault monitor stall | ✅ resolved (VIA1 PA strap fix) |
| Boot patches enabled | ❌ disabled per user rule |
| ROM checksum runs naturally | ✅ |
| RAM walking-bit test runs naturally | ✅ |
| SlotVInstall handle bug | ⛔ current stall |
| BIOS walkthrough doc | ✅ ~90% complete with mermaid diagrams |
| Composite regression test | ✅ 35 landmarks, hot-PC histogram |
| Ghidra annotations | ✅ persisted, ~30 functions/labels named |
