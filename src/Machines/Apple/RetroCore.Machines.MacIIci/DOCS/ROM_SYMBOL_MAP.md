# Mac IIci ROM — Symbol Map (`MacIIciROM.lst.txt`)

**Source:** `E:\Dev\Emulators\68k\68k-mac-rom-maps\rom-maps\MacIIciROM.lst.txt`  
**Format:** `NAME ROM_OFFSET l` (ROM-relative; add `0x40000000` for Ghidra)  
**Total symbols:** 2081 labels

---

## Address convention

| Space | Example |
|-------|---------|
| ROM offset (lst / walkthrough) | `ROM+0x02E00` |
| Ghidra / runtime mirror | `0x40002E00` |
| CPU reset PC | `0x4080002A` → ROM+`0x0002A` |

---

## Boot & POST (Phase 1–3)

| ROM+ | Ghidra | Official symbol | Notes |
|------|--------|-----------------|-------|
| `0x008E0` | `0x400008E0` | **RUNDIAGS** | POST result router (was `POST_RouteResult`) |
| `0x00908` | `0x40000908` | **STARTTESTFLAGS** | `dc.l 0x3900` diagnostic routing mask |
| `0x00910` | `0x40000910` | **SETUPHWBASES** | Hardware base setup |
| `0x02E00` | `0x40002E00` | **UNIVERSAL** | Main POST entry, VBR init (was `POST_Main`) |
| `0x02E8C` | `0x40002E8C` | **INITVIAS** | VIA initialization |
| `0x02F18` | `0x40002F18` | **GETHARDWAREINFO** | POST descriptor dispatch (was `POST_DispatchTests`) |

---

## Normal boot (Phase 4)

| ROM+ | Ghidra | Official symbol | Notes |
|------|--------|-----------------|-------|
| `0x41118` | `0x40041118` | **U_STARTTEST1** | Normal boot entry (was `POST_NormalBootEntry`) |
| `0x4132E` | `0x4004132E` | **SETUPUSP** | State-vector / warm-boot probe |
| `0x4142C` | `0x4004142C` | **JGETHARDWAREINFO** | Re-entry dispatch from SCC path |
| `0x416C0` | `0x400416C0` | **U_SETSCCIOPBYPASS** | SCC bypass validation (was `SCC_ReinitValidation_*`) |
| `0x44690` | `0x40044690` | **STARTUPROMTEST** | ROM checksum loop — **not** chip-init dispatcher |

---

## Universal Test Manager (Phase 5 / SCC monitor)

Apple’s built-in diagnostics use the **U_** prefix (universal / serial Test Manager).

| ROM+ | Ghidra | Official symbol | Our analysis name (prior) |
|------|--------|-----------------|---------------------------|
| `0x42790` | `0x40042790` | **U_TESTMANAGER** | Test Manager main procedure |
| `0x42922` | `0x40042922` | **U_TMRESTART** | TM restart / re-entry |
| `0x4295A` | `0x4004295A` | **U_TMENTRY0** | TM entry trampoline 0 |
| `0x4295E` | `0x4004295E` | **U_TMENTRY1** | TM entry trampoline 1 |
| `0x429AC` | `0x400429AC` | *(no lst label)* | **U_TMMonitorEntry** — fault-monitor block |
| `0x429C0` | `0x400429C0` | *(no lst label)* | **U_ParseCmdByte** — `*` command parser |
| `0x42AA0` | `0x40042AA0` | *(no lst label)* | **U_TMCommandLoop** — emulator stall loop |
| `0x42A14` | `0x40042A14` | *(no lst label)* | **U_StarCmd_DispatchTable** |
| `0x42E48` | `0x40042E48` | **SETUPBASES** | Load SCC/chip pointers from USP |
| `0x42F0C` | `0x40042F0C` | *(no lst label)* | **U_IdBanner** — `*APPLE*032111167889*` |
| `0x43112` | `0x40043112` | **U_WRXBYTE** | Write byte to SCC (lst address) |
| `0x43148` | `0x40043148` | **U_RDXBYTE** | Read byte from SCC (lst address) |
| `0x431C0` | `0x400431C0` | **SIZEMEMORY** | Memory sizing |

**Note:** `U_WRXBYTE_ChA` @ `0x40042ED6` is an earlier in-region TX helper; official **U_WRXBYTE** is at `0x40043112` per lst.

---

## Universal diagnostic tests (`U_*` @ `0x417xx`–`0x422xx`)

| ROM+ | Symbol |
|------|--------|
| `0x417D8` | U_SCCLOOPTEST |
| `0x4186A` | U_SCCREGTEST |
| `0x418DA` | U_SCCTIMERTEST |
| `0x419C4` | U_VIATEST |
| `0x41B74` | U_TESTSCSI |
| `0x41C5C` | U_TESTASC |
| `0x41DA2` | U_PRAMTEST |
| `0x41E2C` | U_TESTRBV |
| `0x41F86` | U_TESTSWIM |
| `0x42274` | U_TESTPGC |

Production (non-U_) copies at `0x44C58`+ (SCCLOOPTEST, VIATEST, …).

---

## Happy Mac & toolbox (reference)

| ROM+ | Symbol |
|------|--------|
| `0x1750` | HAPPYMAC |
| `0x11A0` | INITMEMMGR |
| `0x1210` | INITSLOTS |
| `0x1350` | FINDSTARTUPDEVICE |

---

## MPW ROM.List suffix letters (`E`, `#`, blank, `#E`)

Source: `from-mpw-gm-3.5/ROM Maps/ROM.List/MacIIciROM.lst` (not the converted `rom-maps/*.lst.txt`, which collapse everything to `l`).

Apple shipped these maps with MPW 3.5 for **Performance Tools** / debugger use (`FilterROMMap` converts `ROM.List` → map format). Counts on IIci ROM:

| Suffix | Count | Meaning (evidence-based) |
|--------|------:|--------------------------|
| **E** | 1356 | **Entry-point symbol** — the name Performance Tools treats as a callable procedure entry (stack crawl / `PerformReport` targets). Use as **Ghidra function** entry when only one choice. |
| **#** | 119 | **PROC-block / structural label** — often a generic block name (`CRITPROC`, `NONCRITPROC`, `TMPROC`, `POSTPROC`) or data-ish marker (`MYROM`, `FILLWITHONES`). Not always non-code. |
| **#E** | 14 | **Both** PROC block and entry at the same address (e.g. `HAPPYMAC`, `VISUALUPDATE`). |
| *(blank)* | 592 | Ordinary label — no entry/proc metadata; internal names, jump targets, duplicate aliases. |

### Same address, two names (typical pattern)

| ROM+ | `#` (PROC block) | `E` (entry) |
|------|------------------|-------------|
| `0x41470` | `CRITPROC` | `OPTMOD3TEST` |
| `0x416C0` | `NONCRITPROC` | `U_SETSCCIOPBYPASS` |
| `0x42790` | `TMPROC` | `U_TESTMANAGER` |
| `0x422F0` | `POSTPROC` | `U_GOTM` |

**Ghidra rule of thumb:** when both exist at one address, prefer the **`E`** name for the function; keep the **`#`** name as a plate comment or secondary label.

**Caveat:** Some real code is tagged `#` only (e.g. `RUNDIAGS` @ `0x008E0`). Do not treat `#` as “always data” — verify with disassembly.

The cy384 `68k-mac-rom-maps` conversion script intentionally drops suffixes and emits `l` for every line because Ghidra’s `ImportSymbolsScript` only understands `f`/`l`.

---

## Ghidra symbol import (do **not** bulk-import `MacIIciROM.lst.txt`)

The converted `rom-maps/MacIIciROM.lst.txt` file marks **all 2081** Apple names as plain labels (`l`). That import is harmful in Ghidra:

- Multiple names per address (`CRITPROC` / `OPTMOD3TEST`, `TMPROC` / `U_TESTMANAGER`, …)
- Wrong types (labels on code that should be functions)
- Name collisions (`GETHARDWAREINFO` @ `0x2F18` vs `0x4142C`)

**Preferred workflow**

1. Open ROM at image base `0x40000000`.
2. Disassemble / create functions using **original** `ROM.List/MacIIciROM.lst` (`E` = entry, `#` = PROC block) or this doc’s curated tables.
3. If you already ran `ImportSymbolsScript` on `MacIIciROM.lst.txt`, run the cleanup script:

   `E:\Dev\Emulators\68k\68k-mac-rom-maps\scripts\RemoveImportedRomLabels.py`  
   (Ghidra **Script Manager** → run; keeps names in `MacIIci_KEEP_SYMBOLS.txt` + any real non-`FUN_*` functions)

4. Cross-reference `BIOS_POST_Walkthrough.md` and `SCC_DIAGNOSTIC_MONITOR.md`.

---

## Ghidra renames applied (2026-05-19, continued)

### Boot / universal diagnostic corridor (`ROM+0x41400`–`0x42450`)

Cleared undecoded listing, disassembled, and created lst-backed functions:

| ROM+ | Ghidra | lst symbol |
|------|--------|------------|
| `0x41400` | `SETVECTORTABLE` | SETVECTORTABLE |
| `0x4142C` | `GETHARDWAREINFO` @ `0x4004142C` + **plate** `JGETHARDWAREINFO` | JGETHARDWAREINFO (Ghidra cannot hold two distinct names; POST entry remains `GETHARDWAREINFO` @ `0x2F18`) |
| `0x41470` | `OPTMOD3TEST` | OPTMOD3TEST |
| `0x4156C` | `OPTREVMOD3TEST` | OPTREVMOD3TEST |
| `0x41656` | `OPTROMTEST` | OPTROMTEST |
| `0x417D8`–`0x42274` | `U_SCCLOOPTEST` … `U_TESTPGC` | matching `U_*` |
| `0x41714` | `U_SCCLOOPTEST_PrintPass` | SCC loop pass path (serial + reg tweak) |
| `0x41736` | `U_SCCLOOPTEST_PrintFail` | SCC loop fail strings |
| `0x41748` | `U_SCCLOOPTEST_CopyPStringToTxBuf` | length-prefixed ROM string → SCC TX buf (A3) |
| `0x41758` | `U_SCCLOOPTEST_WaitForCommand` | delay/poll; D6 status |
| `0x41820` | `U_SCCREGTEST_WriteReadCompare` | per-register walk test (D6=0 pass) |
| `0x43266` | `U_STARTTEST1_RamPatternInvertTest` | invert/compare 4-byte pattern (BSR from `0x43200`) |
| `0x422F0` | `U_GOTM` | U_GOTM |
| `0x422FA` | `U_ERROR1HANDLER` | U_ERROR1HANDLER |
| `0x42450` | `U_PRAMLOG` | U_PRAMLOG |
| `0x434E4` | `STARTTEST1` | STARTTEST1 (production test runner) |

### SCC monitor additions

| ROM+ | Ghidra | Notes |
|------|--------|-------|
| `0x429B8` | `U_ParseCmdByte_Preamble` | `lea`/`jmp` into `U_ParseCmdByte` @ `0x429C0` |
| `0x42A14` | `U_StarCmd_DispatchTable` | data label |
| `0x42A74` | `SCC_StarCmd_Asterisk` | `*`-command handler: TX `0x2A` via `U_WRXBYTE_ChA` |
| `0x42B74` | `U_CmdD_DumpMem` | `*D` |
| `0x42BBE` | `U_CmdG_Go` | `*G` |
| `0x42D68` | `U_CmdN_NuBusScan` | `*N` |
| `0x42F24` | `U_STARTTIMER` | lst |
| `0x43112` | `U_WRXBYTE` | lst (separate from `U_WRXBYTE_ChA` @ `0x42ED6`) |

### Production diagnostics (`ROM+0x446xx`)

| ROM+ | Ghidra | lst |
|------|--------|-----|
| `0x44690` | `STARTUPROMTEST` | STARTUPROMTEST |
| `0x446BC` | `MOD3TEST` | MOD3TEST |
| `0x44C58` | `SCCLOOPTEST` | SCCLOOPTEST |
| `0x474D0` | `INITOVERPATCH` | INITOVERPATCH |
| `0x474D8` | `INITOVERPATCH_CheckPresent` | PRAM/ROM signature gate (globals `0x175`–`0x17B`, long `@0x20C`) |
| `0x47524` | `INITOVERPATCH_ApplyPatches` | patch installer (calls `INITOVERPATCH_LocateDRVR`) |
| `0x47624` | `INITOVERPATCH_LocateDRVR` | walk UnitTable `@0x8A4` for DRVR |
| `0x45C6E` | `BlockCompare` | `cmpm.b` block equal test (D0=0 match) |
| `0x46240` | `PGC_ControlLines` | PGC_ControlLines |
| `0x46390` | `PGC_DataBus` | PGC_DataBus |

**Boot/SCC corridor (`0x41100`–`0x47700`):** local helpers above are named; no remaining `FUN_40041xxx`–`FUN_40043xxx` in Ghidra as of 2026-05-19.

### Early-ROM reloc / INITJMPTBL helpers

| ROM+ | Ghidra | Notes |
|------|--------|-------|
| `0x6D60` | *(data)* `INITJMPTBL` | lst compressed source; plate comment on expander |
| `0x463E` | `INITJMPTBL_Expand` | Decompress to RAM jumptable |
| `0x4508` | `CopyRelocJumpTablePairs` | Copy reloc pairs until `-1` sentinel |
| `0x217E` | `CENTERRECT_CenterPoint` | Helper for lst `CENTERRECT` @ `0x2170` |

**Still `FUN_*` elsewhere:** ~620 in Toolbox/QuickDraw and remaining `FUN_40004xxx` helpers (`0x4538` … `0x4AD4`).

See `ROM_ANALYSIS_EVIDENCE.md` for prior inferred names.

**Correction:** `STARTUPROMTEST` @ `0x44690` replaces the mislabel “chip-init dispatcher” in early walkthrough drafts.
