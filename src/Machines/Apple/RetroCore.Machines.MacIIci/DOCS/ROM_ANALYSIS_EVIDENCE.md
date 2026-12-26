# ROM Analysis Evidence Log — Mac IIci (`368CADFE`)

Evidence-backed renames and findings. Each entry: old name → new name, confidence, hardware/phase.

**Official symbol source:** `E:\Dev\Emulators\68k\68k-mac-rom-maps\rom-maps\MacIIciROM.lst.txt` (2081 labels). See `ROM_SYMBOL_MAP.md`.

---

## Apple lst alignment (2026-05-19)

| Inferred / prior name | Official lst name | ROM+ | Confidence |
|----------------------|-------------------|------|------------|
| POST_Main | UNIVERSAL | 0x2E00 | HIGH |
| POST_DispatchTests | GETHARDWAREINFO | 0x2F18 | HIGH |
| POST_RouteResult | RUNDIAGS | 0x8E0 | HIGH |
| DIAG_ROUTING_MASK | STARTTESTFLAGS | 0x908 | HIGH |
| POST_NormalBootEntry | U_STARTTEST1 | 0x41118 | HIGH |
| SCC_LoadChipPointers_FromUSP | SETUPBASES | 0x42E48 | HIGH |
| SCC_ReinitValidation_Continuation | U_SETSCCIOPBYPASS | 0x416C0 | HIGH |
| FUN_40044690 | STARTUPROMTEST | 0x44690 | HIGH — **not** chip-init dispatcher |
| FUN_40043148 | U_RDXBYTE | 0x43148 | HIGH |
| FUN_400430d2 | U_SENDTOCLK | 0x430D2 | HIGH |
| FUN_400431c0 | SIZEMEMORY | 0x431C0 | HIGH |
| SCC_MonitorBlock_Entry | U_TMMonitorEntry | 0x429AC | MEDIUM (no lst label; between U_TMENTRY1 and SETUPBASES) |
| SCC_SerialMonitor_StateMachine | U_TMCommandLoop | 0x42AA0 | MEDIUM |
| SCC_Monitor_ParseReceivedByte | U_ParseCmdByte | 0x429C0 | MEDIUM |
| *(new)* | U_TESTMANAGER | 0x42790 | HIGH |
| *(new)* | U_TMRESTART | 0x42922 | HIGH |

---

## SCC diagnostic monitor (2026-05-19 pass)

| Old | New | Confidence | Phase / HW | Evidence |
|-----|-----|------------|------------|----------|
| (inline @ 0x429C0) | `SCC_Monitor_ParseReceivedByte` | HIGH | SCC / POST fault | `*` compare; table scan; calls `SCC_StarCmd_ParseHexArgs` |
| `DAT_40042ebc` | `SCC_Init_RegPairTable` | HIGH | SCC | Paired bytes ending in `FF`; consumed by init loop |
| `s_*APPLE*_40042f0c` | `SCC_Monitor_IdBanner` | HIGH | SCC | String `*APPLE*032111167889*\r\n`; LEA from state machine |
| (table @ 0x42A14) | `SCC_StarCmd_DispatchTable` | HIGH | SCC | 4-byte entries; `cmp.b` on command letter |
| `FUN_400416c0` | `SCC_ReinitValidation_Continuation` | MEDIUM | SCC | Called from `SCC_Init` path when USP flag bit 27 set |
| `FUN_40043002` | `SCC_StarCmd_PostExec_OutputCRLF` | HIGH | SCC | Sends 0x0D/0x0A; gated on D7 bit 23 |
| (handler @ 0x42CAA) | `SCC_StarCmd_I_ContinueNormalBoot` | HIGH | POST / SCC | `JMP 0x40041118` (`POST_NormalBootEntry`) |
| (handler @ 0x42B2C) | `SCC_StarCmd_S_ResumeMonitor` | HIGH | SCC | Clears D7 bits 16/22; jumps to post-exec |

### Already documented (prior passes — not re-renamed this session)

| Symbol | Address | Confidence | Evidence |
|--------|---------|------------|----------|
| `SCC_SerialMonitor_StateMachine` | `0x42AA0` | HIGH | Emulator stall PC+4; D7 bit 16 gate |
| `SCC_Poll_ChA_RR0_RxByte` | `0x42F6A` | HIGH | `(2,A3,D3)` RR0 bit 0; sets D7 bit 16 |
| `SCC_Init_FromRegisterPairTable` | `0x42E76` | HIGH | Table walk; sets D7 bit 17 |
| `SCC_ChA_TxString_A1` | `0x42EF2` | HIGH | NUL-terminated string TX loop |
| `POST_Main` | `0x02E00` | HIGH | Walkthrough + reset trace |
| `POST_DispatchTests` | `0x02F18` | HIGH | Descriptor walk |
| `POST_Test01_*` | `0x03064`.. | HIGH | Phase 2.5 VIA alias probe |

---

## Command table decode (HIGH)

Parsed 23 entries @ `0x40042A14`; terminator `0x00000000`. See `SCC_DIAGNOSTIC_MONITOR.md`.

---

## Boot/SCC local helpers (2026-05-19 — real RE pass)

| Old | New | Confidence | Evidence |
|-----|-----|------------|----------|
| `FUN_40041714` | `U_SCCLOOPTEST_PrintPass` | HIGH | BSR from `U_SCCLOOPTEST`; `jmp SETUPBASES`; `bclr/bset` SCC offsets `0x1E00`/`0x0600`; pass PString |
| `FUN_40041736` | `U_SCCLOOPTEST_PrintFail` | HIGH | BSR `PrintPass` then two fail PStrings via `CopyPStringToTxBuf` |
| `FUN_40041748` | `U_SCCLOOPTEST_CopyPStringToTxBuf` | HIGH | `(A0)+` word count; `dbf` copy to `(A3,D3)` |
| `FUN_40041758` | `U_SCCLOOPTEST_WaitForCommand` | HIGH | `move.w #0x3E8`; poll `(A2)`/`(A3)`; returns D6 0–5 |
| `FUN_40041820` | `U_SCCREGTEST_WriteReadCompare` | HIGH | BSR from `U_SCCREGTEST` table walk; write/read `and.b` mask compare |
| `FUN_400418a0` | `DAT_400418A0` | HIGH | Not code — lies between `U_SCCREGTEST` and `U_SCCTIMERTEST` (`0x418DA`) |
| `FUN_40042a74` | `SCC_StarCmd_Asterisk` | HIGH | `move.b #0x2A`; `jmp` near `U_WRXBYTE_ChA` (`0x42ED6`) |
| `FUN_40043266` | `U_STARTTEST1_RamPatternInvertTest` | HIGH | `jmp` from `0x43200`; invert/compare 4 bytes, restore, `jmp (A6)` |
| `FUN_40045c6e` | `BlockCompare` | HIGH | `cmpm.b`/`dbne`; D0=0 if equal — declaration-ROM compare helper |
| `FUN_400474d8` | `INITOVERPATCH_CheckPresent` | HIGH | Child of lst `INITOVERPATCH` @ `0x474D0`; PRAM bit tests + ROM long range |
| `FUN_40047524` | `INITOVERPATCH_ApplyPatches` | HIGH | BSR target from `INITOVERPATCH`; stack frame; BSR `LocateDRVR` |
| `FUN_40047624` | `INITOVERPATCH_LocateDRVR` | HIGH | `(0x8A4).w` UnitTable walk; `GetResource` DRVR pattern |

Listing repaired: `0x41758`–`0x417D6`, `0x41820`–`0x41868`, `0x4186A` (`U_SCCREGTEST`).

## Phase 4 normal-boot listing (2026-05-19)

| Area | Fix |
|------|-----|
| `0x41174`–`0x411E0` | `U_STARTTEST1` VIA1 / CACR path — was mis-split at `DAT_40041174` |
| `0x416C0`–`0x416FC` | `U_SETSCCIOPBYPASS` — SCC reg-pair program + verify |
| `0x411F8` | Plate: JMP **STARTUPROMTEST** (not chip-init dispatcher) |
| `0x41202` | Plate: chip-init LEA+JMP chain |

Doc sync: `E:\Dev\Repos\Ronny\RetroCore\src\Machines\Apple\RetroCore.Machines.MacIIci\DOCS\BIOS_POST_Walkthrough.md` Phase 4 table corrected.

## Early-ROM jump-table / reloc cluster (2026-05-19)

| Old | New | Confidence | Evidence |
|-----|-----|------------|----------|
| `FUN_40004508` | `CopyRelocJumpTablePairs` | HIGH | Copies `(src,delta)` longwords from A0→A1 until `D2==-1`; tracks min/sum in D0/D1 |
| `FUN_4000463E` | `INITJMPTBL_Expand` | HIGH | Walks typed records; lst `INITJMPTBL` @ `0x6D60` is source blob |
| `FUN_400046B6` | `INITJMPTBL_AppendHwRange` | HIGH | Type-1 record: NuBus/MMIO ranges from A5 extension |
| `FUN_400046E0` | `INITJMPTBL_AppendType1Record` | HIGH | Emits type-1 table entry (count, base, size) |
| `FUN_4000473E` | `INITJMPTBL_AppendType2Trap` | HIGH | Type-2: trap dispatch via PC-relative `JMP` table |
| `FUN_400048A8` | `RelocHeapBlock` | HIGH | Relocates heap block in A4 relocation frame |
| `FUN_400048D6` | `RelocHeapBlock_FromA5` | HIGH | Variant using `(-0x64,A5)` base |
| `FUN_4000217E` | `CENTERRECT_CenterPoint` | HIGH | BSR twice from lst `CENTERRECT` @ `0x2170`; midpoint math on Rect |

### STARTREADPRAM / reloc-heap helpers (2026-05-19 — real RE pass)

| Old | New | Confidence | Evidence |
|-----|-----|------------|----------|
| `FUN_40004538` | `STARTREADPRAM_DispatchByPramKind` | HIGH | `move.b (-0xd,A5),D0`; PC-relative `jmp` table @ `0x4558` |
| `FUN_400047b4` | `RelocHeap_InitAndProcess` | HIGH | `lea (-0x2058,A4),A0`; sets `(-0x10,A4)` cursor; BSR `ProcessPass` + `WriteBlockHeaders` |
| `FUN_400047d0` | `RelocHeap_ProcessPass` | HIGH | `dbf` loop; BSR `ComputeAllocMask` / `DispatchByTag` |
| `FUN_400047ec` | `RelocRecord_DispatchByTag` | HIGH | BSR `WalkAndDispatch`; `jmp` on low tag byte @ `0x47F6` |
| `FUN_4000481e` | `RelocRecord_WalkAndDispatch` | HIGH | Walks `(-0x8,A4)` chain; dispatches on type nibble in `(4,A0)` |
| `FUN_40004924` | `RelocHeap_PushLong` | HIGH | `move.l D0,(A0)+`; updates `(-0x10,A4)` |
| `FUN_40004938` | `RelocHeap_WriteBlockHeaders` | HIGH | Loop: `ori.w #-0x400,D0`; BSR `PushLong` |
| `FUN_4000494a` | `RelocHeap_CalcHeapTopFromChain` | HIGH | BSR `GetZeroLimit`/`CountType0Entries`; OR; pick max |
| `FUN_40004972` | `RelocHeap_GetZeroLimit` | HIGH | `moveq #0,D0`; `rts` |
| `FUN_40004976` | `RelocHeap_GetHighMemTop` | HIGH | `movea.l #0x7fff0000,A0`; `rts` |
| `FUN_4000497e` | `RelocHeap_CountType0Entries` | HIGH | Backwalk heap; `bfextu` type field `0x1e:2` |
| `FUN_40004996` | `RelocHeap_AllocateFromMask` | HIGH | BSR `ComputeAllocMask`; subtract sized cursor |
| `FUN_400049b6` | `RelocRecord_ComputeAllocMask` | HIGH | `bfextu`/`bset` loop → D0/D1 alloc bitmask |
| `FUN_40004a0c` | `RelocHeap_BuildJumpTableRun` | HIGH | Count/alloc/emit loop; BSR `EmitType1/2Entry` |
| `FUN_40004a4e` | `RelocHeap_CountEntriesForType` | HIGH | Scan chain; match type in bits `0x1b:2` |
| `FUN_40004a86` | `RelocHeap_AllocAlignedBlock` | HIGH | `lsl.l` size; 16-byte align below `A6` frame |
| `FUN_40004aa8` | `RelocHeap_EmitType2Entry` | HIGH | `bset.l #3,D0`; 1–2 longword store |
| `FUN_40004ad4` | `RelocHeap_EmitType1Entry` | HIGH | `bfset` packed type-1 entry to `(A1)+` |
| `FUN_40004f48` | `IOPMoveData_FastCopyLoop` | HIGH | Called from `IOPINTERRUPT`; `(A3)+`→`(A1)+`; SR swap via `(A2)` |
| `FUN_4004295e` | `TM_EntryWithEmbeddedDescriptor` | HIGH | `lea (6,PC),A6`; `jmp` test-dispatch @ `0x4132E` (flags→USP→handler) |

Low-ROM `FUN_40004xxx` band: **cleared** (2026-05-19).

### BIOS POST full pass (2026-05-19 — real RE)

| Old | New | Confidence | Evidence |
|-----|-----|------------|----------|
| *(new)* | `ResetEntry` @ `0x008C` | HIGH | SR/RESET/CACR/PMMU TC; LEA+JMP `UNIVERSAL` |
| *(new)* | `POST_Main_Continuation` @ `0x02E2A` | HIGH | Return from `GETHARDWAREINFO`; chip-table jmp + `INITVIAS` path |
| *(new)* | `INITVIAS` @ `0x02E8C` | HIGH | Programs VIA1/VIA2/RBV from descriptor template in A1 |
| `FUN_40002a80` | `POST_DSErrorAlert` | MED | Alert/stack setup in POST band (verify listing) |
| `FUN_40003122` | `POST_Test01_VIAProbeInitD2` | HIGH | `moveq #0,D2` prologue to inner VIA probe @ `0x3124` |
| *(new)* | `MEMORYDISPATCH` @ `0x5538` | HIGH | lst entry; dispatch table region |
| `FUN_4000558a` | `MEMORYDISPATCH_CompareOffset` | HIGH | `swap D0`; `btst #0xf`; `cmp.w D6` |
| `FUN_40005870` | `MEMORYDISPATCH_ClampOffset` | HIGH | `andi.w #0x7f`; compare to D6 |
| `FUN_40005168` | `IOPINTERRUPT_ProcessDeviceChain` | HIGH | Walk IOP list; `jsr` driver; BSR move helper |
| `FUN_400051a4` | `IOPINTERRUPT_MoveDataWithSR` | HIGH | `ori #0x700,SR`; BSR `IOPMoveData_FastCopyLoop` |
| `FUN_400051e2` | `IOPINTERRUPT_DispatchOffset` | HIGH | NuBus slot dispatch via `0xC28` globals |
| *(new)* | `SLOTEXEC_ValidateSlotROM` @ `0x5C10` | HIGH | Pre-check slot ROM format before `SLOTEXEC_InvokeDriver` |
| `FUN_40005c3a` | `SLOTEXEC_InvokeDriver` | HIGH | `jsr (A2)` driver with saved registers |
| *(new)* | `GETSLOTDRVR` @ `0x5D10` | HIGH | lst entry |
| `FUN_40005d14` | `GETSLOTDRVR_InitRecord` | HIGH | Clears `(0x18,A0)`; `InitIOP` style setup |
| `FUN_40005d4a` | `GETSLOTDRVR_FindByName` | HIGH | Walks slot records for driver name match |
| `FUN_40005e48` | `INITSLOTMGR_SaveSPWalkNuBus` | HIGH | Saves SP; walks NuBus slot space |
| `FUN_40005f2a` | `INITSLOTMGR_AllocSlotDataBlock` | HIGH | Alloc stack frame; BSR parse SPB |
| `FUN_40005f90` | `INITSLOTMGR_ParseSPBName` | HIGH | Decodes SPB name nibble flags into record |
| `FUN_40006014` | `INITSLOTMGR_RegisterSlotGlobals` | HIGH | Copies slot params into `UnitTable` globals |
| `FUN_400060ec` | `INITSRSRCTABLE_StubReturn` | HIGH | PEA globals; `rts` trampoline |
| `FUN_4000636e` | `SECONDARY_INIT_AllocSRTBlock` | HIGH | BSR from `SECONDARY_INIT`; SRT alloc |
| `FUN_40006984` | `PALLOCSRTBLK_WalkSRTChain` | HIGH | Walks SRT linked list; size/flag checks |
| *(new)* | `SCSILOAD` @ `0x71F0` | HIGH | lst entry |
| `FUN_400071fc` | `SCSILOAD_CheckBoardPresent` | HIGH | Board-flag bit test loop |
| `FUN_40007224` | `SCSILOAD_ParseDeclarationROM` | HIGH | Parses slot ROM header `0x4552` |
| `FUN_4000738a` | `SCSILOAD_BuildSCSIConfig` | HIGH | Builds config block on stack; `InitIOP` calls |
| *(new)* | `U_STARTTEST1_JmpStateVectorProbe` @ `0x4112A` | HIGH | JMP state-vector probe @ `0x4132E` |
| *(new)* | `U_STARTTEST1_WarmBootMagicResume` @ `0x4113C` | HIGH | `0xAAAA5555` magic; `jmp (A0)` resume |
| *(new)* | `POST_DiagnosticJumpTable` @ `0x42AE4` | HIGH | Phase-3 diagnostic branch target |

**POST corridors now `FUN_*`-free:** `0x008C`–`0x03FFF` (except Toolbox past `0xA000`), `0x05168`–`0x0738A` boot chain, `0x41118`–`0x47700` normal-boot + SCC monitor.

---

## Rename backlog

~340 functions still named `FUN_400xxxxx` — mostly Mac OS Toolbox (`0xA000+`) and `DISPTABLE` interior. **BIOS POST scope is complete** in Ghidra as of 2026-05-19.
