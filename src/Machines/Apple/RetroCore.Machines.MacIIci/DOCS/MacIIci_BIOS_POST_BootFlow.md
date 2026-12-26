# Mac IIci — BIOS / POST Boot Flow

Comprehensive reference for the Macintosh IIci ROM boot (the `368CADFE` image), how
our emulator drives it, and where it currently stalls. Cross-referenced with the
Ghidra database (symbol names in `code font` match the renamed ROM symbols), MAME
0.244 (`apple/maciici.cpp`, the authoritative hardware reference) and the Apple
"Guide to Macintosh Family Hardware" 2nd Ed.

> Addressing note: the ROM is based at `0x40000000`. The running emulator mirrors it
> at `0x40800000`, so a ROM offset `X` is Ghidra address `0x40000000+X` and live PC
> `0x40800000+X`. Throughout this doc, `ROM+0xNNNN` means the offset.

---

## 1. Boot at a glance

```mermaid
flowchart TD
    RESET([CPU reset<br/>PC = 0x4080002A]) --> OVL[ROM boot overlay at 0x0<br/>first ROM read disables it]
    OVL --> EARLY[Early POST<br/>CPU/ROM checksum, low-mem globals]
    EARLY --> RAMSZ[POST_RAMSizeDetect<br/>probe RAM banks by address]
    RAMSZ --> CLASS{Machine classifier<br/>GetHardwareInfo_ClassifyMachine<br/>ROM+0x2F18}
    CLASS -->|box-ID 0-3<br/>class 0x04| NORMAL[Normal boot path<br/>ROM+0x4295A clears D6/D7]
    CLASS -->|box-ID 5/9/0A<br/>class 0x05| DIAG[DIAGNOSTIC<br/>jmp DiagMon ROM+0x43D94]
    NORMAL --> MMU[MMU_Init_68030<br/>build page table, pmove CRP/TC]
    MMU --> SLOT[Slot Manager sExec<br/>built-in video declaration]
    SLOT --> VIDEO[BuiltinVideo_sExec_Main<br/>montype, framebuffer]
    VIDEO --> OSBOOT([Boot blocks / Happy Mac])
    DIAG --> MON[SCC Test-Manager monitor<br/>idles polling SCC ch-A]

    classDef stall fill:#fdd,stroke:#900;
    classDef ok fill:#dfd,stroke:#090;
    class DIAG,MON stall;
    class OSBOOT ok;
```

**Current status (2026-06-10):** our emulator reaches the classifier, which selects
**box-ID 5 (class 0x05)** → the diagnostic gate routes the boot into the SCC
Test-Manager monitor at `ROM+0x43D94`. The framebuffer/system memory collision (the
long-standing blocker) is **fixed** (banked RAM); the remaining blocker is the
classifier selecting the diagnostic descriptor. See §6.

---

## 2. Memory map (as modelled, MAME-aligned)

The IIci RAM is **banked** — Bank A at physical 0, Bank B at physical `0x04000000` —
and the built-in-video framebuffer is a **fixed hardware aperture at physical 0**
(bottom of Bank A, 320 KB). The ROM's 68030 page table maps logical low memory into
Bank B so the framebuffer clear does not stomp the system.

| Physical range | Contents |
|----------------|----------|
| `0x00000000`–`0x0004FFFF` | Built-in-video framebuffer aperture (Bank A bottom, 320 KB) |
| `0x00000000`–`bankA-1` | RAM Bank A (`RAM-BankA`) |
| `0x04000000`–`...` | RAM Bank B (`RAM-BankB`) — the system/heap map here via the PMMU |
| `0x40000000`–`0x4FFFFFFF` | ROM (512 KB mirrored across 16 MB) |
| `0x50F00000`–`0x50F01FFF` | VIA1 (6522) + alt window `0x50F40000` (mirror `0x00F00000`) |
| `0x50F04000` | SCC (Z8530) |
| `0x50F10000` | SCSI (NCR5380) |
| `0x50F14000` | ASC (Apple Sound Chip) |
| `0x50F16000` | SWIM1 (floppy) |
| `0x50F24000`–`0x50F27FFF` | RBV (RAM-Based Video) — Bt478 RAMDAC + pseudo-VIA |
| `0x60000000`–`0xFEFFFFFF` | NuBus slot space (empty → reads `0x00`, MAME parity) |

Unmapped reads return `0x00` (no bus error) — matching MAME's generic memory model.

```mermaid
flowchart LR
    subgraph Logical [Logical / virtual addresses]
        LV0[low mem 0..1MB<br/>vectors, globals, heap]
        LFB[0xFBB08000<br/>framebuffer]
        LCODE[0x424E<br/>system code]
    end
    subgraph Physical
        PBANKB[Bank B<br/>phys 0x04000000+]
        PBANKA[Bank A<br/>phys 0]
    end
    LV0 -->|PMMU B0 = frame 0x04000000| PBANKB
    LCODE -->|phys 0x0400424E| PBANKB
    LFB -->|phys 0| PBANKA
    note[Framebuffer clear hits Bank A only,<br/>system lives in Bank B -> no collision]
```

---

## 3. The machine classifier (why box-ID matters)

The boot-vs-diagnostic decision is **not** a single strap bit; it is a hardware
identification at `GetHardwareInfo_ClassifyMachine` (`ROM+0x2F18`).

```mermaid
flowchart TD
    GATE[DIAG_GATE ROM+0x42930<br/>moveq #0,D2 ; jmp classifier] --> CLS[GetHardwareInfo_ClassifyMachine<br/>ROM+0x2F18, D2=0 default path]
    CLS --> SIG[BuildHardwareSignature ROM+0x321A<br/>D1 = s1 s2 s3 s4]
    SIG --> S1[s1 = VIA1 Port A 0x50F01E00 = 0xC7]
    SIG --> S2[s2 = VIA1 ORB 0x50F00000 = 0x08]
    SIG --> S3[s3 = 0x50F03E00 = 0x00 unmapped]
    SIG --> S4[s4 = 0x50F02000 = 0x00 unmapped]
    CLS --> PROBE[VIA_IER_WalkingBitProbe ROM+0x3124<br/>x2: D2=0x20000 then 0x40000]
    PROBE --> SCAN[Descriptor scan<br/>HwDescriptorTable_VideoSelector ROM+0x35C0]
    SIG --> SCAN
    SCAN --> BID[box-ID returned in D2.w]
    BID --> TEST[bit = box-ID + 3<br/>btst in DiagBoxIdMask_3900]
    TEST -->|bit clear<br/>box-ID 0-3| NB[NORMAL ROM+0x4295A]
    TEST -->|bit set<br/>box-ID 5/8/9/10| DG[DIAGNOSTIC jmp 0x43D94]
```

**The descriptor table (`HwDescriptorTable_VideoSelector`, `ROM+0x35C0`, stride `0x40`):**

| Rec | box-ID (+0x12) | class (+0x13) | flags (+0x18) | sig-mask (+0x20) | sig-match (+0x24) | Result |
|-----|----------------|---------------|---------------|------------------|-------------------|--------|
| 0 | 0x00 | 0x04 | 0x1F3F | 0x40000008 | 0x00000008 | NORMAL |
| 1 | 0x01 | 0x04 | 0x1F3F | 0x40000008 | 0x00000000 | NORMAL |
| 2 | 0x03 | 0x04 | 0x1F3F | 0x40000008 | 0x40000000 | NORMAL |
| 3 | 0x02 | 0x04 | 0x1F3F | 0x40000008 | 0x40000008 | NORMAL |
| 4 | **0x05** | **0x05** | **0x773F** | 0x56000000 | 0x46000000 | **DIAGNOSTIC** |
| 5 | 0x05 | 0x05 | 0x773F | 0x56000000 | 0x56000000 | DIAGNOSTIC |
| 6 | 0x09 | 0x05 | 0x773F | 0x56000000 | 0x16000000 | DIAGNOSTIC |
| 7 | 0x0A | 0x05 | 0x773F | 0x56000000 | 0x06000000 | DIAGNOSTIC |

**The gate (`ROM+0x4293A`):** `bit = box-ID + 3`; `btst bit, DiagBoxIdMask_3900`
(mask = `0x00003900` = bits 8,11,12,13). Box-IDs 0–3 → bits 3–6 (all clear) →
NORMAL; box-IDs 5/8/9/10 → bits 8/11/12/13 (set) → DIAGNOSTIC.

Our signature `0xC7080000 & 0x40000008 = 0x40000000` matches box-ID 3 (NORMAL) **by
signature alone**, but the `VIA_IER_WalkingBitProbe` (which tests VIA1 IER aliasing
at `+0x20000` and `+0x40000`) overrides the selection to class 0x05 / box-ID 5. Our
VIA1 decode now matches MAME exactly, so this is the open question (§6).

---

## 4. VIA1 (6522) pin reference

Source: MAME `apple/maciici.cpp` + `machine/6522via.cpp`; Apple Guide Tables 4-6/4-8/4-14.

### Port A — CPU model-ID strap (read value `0xC7` for the IIci)

| Pin | Mask | Name | Role | IIci |
|-----|------|------|------|------|
| PA0 | 0x01 | (reserved) | — | 1 |
| PA1 | 0x02 | **CPU.ID0** | model-ID bit 0 | 1 |
| PA2 | 0x04 | **CPU.ID1** | model-ID bit 1 | 1 |
| PA3 | 0x08 | vSync | sync-modem support ch.A (output) | 0 |
| PA4 | 0x10 | **CPU.ID2** | model-ID bit 2 (=1 with parity option) | 0 |
| PA5 | 0x20 | vHeadSel | floppy head-select (output → SWIM `ss_w`) | — |
| PA6 | 0x40 | **CPU.ID3** | model-ID bit 3 | 1 |
| PA7 | 0x80 | vSCCWrReq | SCC wait/request (input) | 1 |

### Port B

| Pin | Mask | Name | Direction | Role |
|-----|------|------|-----------|------|
| PB0 | 0x01 | rtcData | bidir | RTC serial data |
| PB1 | 0x02 | rtcCLK | out | RTC data clock |
| PB2 | 0x04 | /rtcEnb | out | RTC enable (active low) |
| PB3 | 0x08 | vFDBint | in | ADB interrupt (active low) |
| PB4 | 0x10 | vFDesk1 | out | ADB state ST0 |
| PB5 | 0x20 | vFDesk2 | out | ADB state ST1 |
| PB6 | 0x40 | /Par.En | out | parity-check enable (parity option) |
| PB7 | 0x80 | /Par.Err | in | parity error (parity option) |

> MAME's `input_pb()` AND-masks input pins by `via_in_b()` (which sets only bits 0
> and 3), so PB4/PB5 read **0** when configured as inputs — there is **no** pull-up.
> The classifier-sample signature byte `s2` is therefore `0x08`, not `0x38`.

### Control lines

| Line | Source | Role |
|------|--------|------|
| CA1 | RBV 60.15 Hz | VBL tick |
| CA2 | RTC CKO | 1 Hz one-second clock |
| CB1 | ADB modem | bit-clock |
| CB2 | ADB modem | serial data (bidir) |
| IRQ | → CPU IPL 1 | VIA1 master interrupt |

---

## 5. CPU model-ID variants (`MacModelId`)

The 4-bit model ID is spread across PA6/PA4/PA2/PA1. Configure with
`MacIIciMachineConfig.ModelId` or `--mac-model=<name|hex>`.

| Model | PA byte | ID3·ID2·ID1·ID0 | MAME source |
|-------|---------|------------------|-------------|
| Mac II / IIx | 0x81 | 1·0·0·0 | macii.cpp:415 |
| Mac IIcx / SE/30 | 0xC1 | 1·0·0·0 (+b6) | macii.cpp:420 |
| **Mac IIci** | **0xC7** | **1·0·1·1** | maciici.cpp:339 |
| Mac IIci (parity) | 0xD7 | 1·1·1·1 | Apple Table 4-8 (not in MAME) |
| Mac IIsi | 0x97 | — | maciici.cpp:344 |
| Mac IIfx | 0xD3 | 1·1·0·1 | maciifx.cpp:259 |
| Mac LC / LC II / IIvx | 0xD5 | 1·1·1·0 | v8.cpp:243 / vasp.cpp:219 |
| Mac Classic II | 0x93 | 1·0·0·1 | v8.cpp:647 |
| Mac Color Classic | 0x83 | 1·0·0·1 | v8.cpp:745 |
| Mac TV | 0x84 | 1·0·1·0 | v8.cpp:936 |
| Mac LC III family | 0x80 | 1·0·0·0 | sonora.cpp:214 |
| Quadra 700 | 0xC1 | 1·0·0·0 | macquadra700.cpp:597 |
| Quadra 900 | 0xD1 | 1·1·0·0 | macquadra700.cpp:666 |
| Quadra 950 | 0x91 | 1·0·0·0 | macquadra700.cpp:671 |

## 5b. Monitor types (`MacMonitorType`)

The built-in video reads the monitor sense from the RBV (`montype = sense << 3`,
pseudo-VIA reg 0x10). The ROM decodes the 3-bit sense at `BuiltinVideo_sExec_Main`
(`ROM+0x4007ED42`, from low-mem global `0x0CB3`). Configure with
`MacIIciMachineConfig.MonitorType` or `--mac-monitor=<name|sense>`.

| Sense | `MacMonitorType` | Color | Resolution | Depths | MAME |
|-------|------------------|-------|------------|--------|------|
| 1 | `Portrait15Mono` | mono | 640×870 | 1/2/4 bpp | rbv.cpp:119-123 |
| 2 | `Rgb12` | RGB | 512×384 | 1/2/4/8 | rbv.cpp:126-131 |
| 6 | `Rgb13` (default) | RGB | 640×480 | 1/2/4/8 | rbv.cpp:133-139 |

Resolution is latched once at reset from the sense code. Color depth is
runtime-switchable by writing pseudo-VIA reg 0x10 (`config & 7`: 0=1bpp, 1=2bpp,
2=4bpp, 3=8bpp; bit 6 blanks).

---

## 6. Current blocker — the classifier selects the diagnostic descriptor

The collision that hung this port for many sessions (framebuffer at phys 0 vs the
system) is **fixed** by the banked-RAM layout (§2). The boot now runs full POST
without corruption and reaches the classifier, which selects **box-ID 5 (class
0x05)** → the diagnostic gate routes into the SCC Test-Manager monitor.

What is established (disassembly + runtime verified):

- The route to DiagMon is the descriptor scan in `GetHardwareInfo_ClassifyMachine`,
  via the gate at `ROM+0x4293A` (`DiagBoxIdMask_3900` = `0x3900`).
- The signature `0xC7080000` alone would pick box-ID 3 (NORMAL); the
  `VIA_IER_WalkingBitProbe` (VIA1 IER aliasing at `+0x20000`/`+0x40000`) overrides
  the class to 0x05.
- Our VIA1 (decode + Port A/B pins) now matches MAME 0.244 exactly. MAME never
  reaches this classifier (its IIci POST grinds), so MAME does not validate the
  box-ID outcome past POST.

Open question: which exact machine-state input drives the probe-override to class
0x05, and what a real IIci presents so it lands on a class-0x04 (NORMAL) descriptor.
Tracked in the `project_maciici_slotvinstall_handle` memory note.

---

## 7. Key ROM symbols (Ghidra)

| ROM addr | Symbol | Role |
|----------|--------|------|
| `0x2F18` | `GetHardwareInfo_ClassifyMachine` | machine classifier (returns box-ID) |
| `0x321A` | `BuildHardwareSignature` | folds VIA reads into the 32-bit signature |
| `0x3124` | `VIA_IER_WalkingBitProbe` | VIA1 IER address-decode aliasing probe |
| `0x35C0` | `HwDescriptorTable_VideoSelector` | 8 box-ID/class/flags records |
| `0x0908` | `DiagBoxIdMask_3900` | `0x3900` — which box-IDs are diagnostic |
| `0x42930` | `DIAG_GATE` | calls classifier, btst box-ID+3 → NORMAL/DIAGNOSTIC |
| `0x43D94` | DiagMon entry | SCC Test-Manager monitor |
| `0x42FE` | `MMU_Init_68030_AddressTranslation` | pmove CRP |
| `0x4B86` | `MMU_LoadCrpTcAndEnable` | pmove CRP/TC, translation goes live |
| `0x4508` | `VmBuild_WalkInstalledRamDescriptors` | RAM (addr,size) list (MMU off) |
| `0x48D6` | `VmBuild_BumpAlloc` | page-table pool allocator |
| `0x4914` | `VmBuild_AppendFrameListEntry` | frame-list builder |
| `0x4AD4` | `VmBuild_WritePageDescriptorFromFrameList` | leaf descriptor writer |
| `0x5C3A` | `Slot_FindAndExecSExecBlock` | Slot Manager sExec (built-in video) |
| `0x7ECA2` | `BuiltinVideo_sExec_Main` | built-in-video init |
| `0x7ED42` | (montype decode) | reads 3-bit sense from low-mem `0x0CB3` |

---

## 8. Configuring the machine

```csharp
// In code:
var cfg = new MacIIciMachineConfig
{
    RamBytes    = 8u * 1024u * 1024u,
    ModelId     = MacModelId.MacIIci,       // VIA1 Port A strap
    MonitorType = MacMonitorType.Rgb13,     // built-in display
};
var machine = new MacIIciMachine(cfg);

// Or at runtime before boot:
machine.SetModel(MacModelId.MacIIfx);
machine.SetMonitorType(MacMonitorType.Portrait15Mono);
```

```text
# From the retrocore-cli CLI:
--machine macIIci --mac-model=MacIIci --mac-monitor=Rgb13
--machine macIIci --mac-model=0xD3 --mac-monitor=6
```

See also: `DOCS/MacIIci_POST_Checkpoints.md` (the diagnostic checkpoint map),
`DOCS/MAME_TestManager_Divergence_Investigation.md` (the classifier investigation),
`DOCS/MachineBuilder_Mirroring_Plan.md` (the banked-RAM / mirror work).
