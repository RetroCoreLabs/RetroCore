# Mac IIci ROM — Full BIOS / POST Address Map

Complete address listing of the `368CADFE` Mac IIci ROM boot/POST firmware, extracted
from the Ghidra database (every named function, in address order). Use this to detect
**exactly where our boot deviates from the expected sequence**.

> Addressing: ROM is based at `0x40000000`. Live PC (emulator) = `0x40800000 + offset`.
> All addresses below are **ROM offsets** unless prefixed `0x408…`. 859 functions total;
> this lists the named (analysed) ones on the boot/POST/init path. Higher addresses
> (`0x10000+`) are mostly OS/Toolbox/driver code (`FUN_*`), off the cold-boot path.

---

## TL;DR — where our boot deviates

```mermaid
flowchart TD
    A[POST_Init 0x0A] --> B[POST_Start 0x8C]
    B --> C[POST_Main 0x2E00]
    C --> D[GetHardwareInfo_ClassifyMachine 0x2F18]
    D --> E[POST_RouteResult 0x8E0]
    E -->|EXPECTED: normal| F[Boot_AttemptBoot 0x2FC]
    F --> G[Boot_SCSIDeviceScan 0x1350]
    G --> H[Boot_MountStartupVolume 0x1460]
    H --> I[Boot_DrawWelcomeIcon 0x17DA<br/>HAPPY MAC]
    H -->|failure| J[Boot_DrawSadMacIcon 0x2240<br/>SAD MAC]
    E -.->|OUR BUILD: deviates here| K[machine-ID descriptor scan -> box-ID NON-boot-capable]
    K -.-> L[SCC Test-Manager monitor 0x42AA0<br/>serial, no screen]

    classDef bad fill:#fdd,stroke:#900;
    classDef good fill:#dfd,stroke:#090;
    class K,L bad;
    class I good;
```

- **EXPECTED:** `POST_RouteResult` (0x8E0) → `Boot_AttemptBoot` (0x2FC) → SCSI scan → mount → **`Boot_DrawWelcomeIcon` (0x17DA = Happy Mac)** or **`Boot_DrawSadMacIcon` (0x2240 = Sad Mac)**.
- **OURS:** the machine-ID classifier returns a NON-boot-capable box-ID, so the boot routes into the **SCC Test-Manager serial monitor (0x42AA0)** and **never reaches `Boot_AttemptBoot` (0x2FC)** — no screen icon is ever drawn. This is the deviation point.

Our actual furthest progress (RealRom_Boot_TracePcLandmarks): reaches `POST_Main`,
`GetHardwareInfo_ClassifyMachine`, `MMU_Init_68030`, `VmBuild_*`, then loops in the
serial monitor. **It does NOT reach `Boot_AttemptBoot`, `Boot_SCSIDeviceScan`,
`Boot_MountStartupVolume`, `Boot_DrawWelcomeIcon`, or `Boot_DrawSadMacIcon`.**

---

## Phase 0 — Reset & exception vectors (0x00–0x300)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x000A` | `POST_Init` | Reset entry (after the reset vector at 0x4080002A) |
| `0x0026` | `Trap_CrashHandler` | **Sad-Mac crash vector** (low-mem vector area) |
| `0x008C` | `POST_Start` | Start of POST proper |
| `0x00B8` | `HW_Init_Phase2` | Second-phase hardware init |
| `0x01A6` | `SysInit_MemoryAndDispatch` | Memory + dispatch setup |
| `0x02FC` | **`Boot_AttemptBoot`** | **Entry to the OS-boot attempt (the goal — we never reach this)** |
| `0x0326` | `Boot_CheckWarmStartSignature` | Warm-start check |

## Phase 1 — System Manager init (0x470–0xE40)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x0470` | `SysInit_CopyBlock` | Block copy helper |
| `0x0480` | `SysInit_ClearMemRange` | Clear memory range |
| `0x0490` | `SysInit_FindStackBase` | Stack base |
| `0x04B0` | `SysInit_InitTimeMgr` | Time Manager |
| `0x0530` | `SysInit_InitSCSIMgr` | SCSI Manager |
| `0x0580` | `SysInit_InitFontMgr` | Font Manager |
| `0x0590` | `SysInit_InitMenuMgr` | Menu Manager |
| `0x0600` | `SysInit_InitLowMemGlobals` | Low-memory globals |
| `0x0760` | `SysInit_InitHeapZone` | Heap zone |
| `0x0780` | `SysInit_InitAppZone` | Application zone |
| `0x07C0` | `SysInit_ReadCPUType` | Read CPU type |
| `0x07F0` | `SysInit_ReadBoardRevision` | Board revision |
| `0x0800` | `SysInit_InitSCCRegisters` | SCC registers |
| `0x08E0` | **`POST_RouteResult`** | **POST routing decision (normal boot vs diagnostic) — OUR DEVIATION POINT** |
| `0x0910` | `SysInit_SetupHWConfig` | HW config |
| `0x09A0` | `SysInit_ClearVIACounters` | VIA counters |
| `0x09C0` | `SysInit_SCCPortDetect` | SCC port detect |
| `0x0A2E` | `SysInit_InitSCCChannels` | SCC channels |
| `0x0A54` | `POST_ConfigureCaches` | 68030 cache config |
| `0x0A70` | `POST_InitSlotMgr` | Slot Manager init |
| `0x0BE0` | `SysInit_InitMemoryMgr` | Memory Manager |
| `0x0CA0` | `SysInit_InitParamRAM` | PRAM |
| `0x0D00` | `SysInit_InitROMResources` | ROM resources |
| `0x1050` | `SysInit_ClearTrapDispatch` | Trap dispatch table clear |
| `0x1060` | `SysInit_InitToolboxMgr` | Toolbox Manager |
| `0x10F0` | `SysInit_InitEventMgr` | Event Manager |
| `0x11A0` | `SysInit_InitVIAInterrupts` | VIA interrupts |
| `0x11D0` | `SysInit_InitSCCInterrupts` | SCC interrupts |
| `0x11F0` | `SysInit_InitDiskDriver` | Disk driver |
| `0x1210` | `SysInit_InitSoundMgr` | Sound Manager |

## Phase 2 — Boot / startup volume (0x1350–0x2240)  ← the path to the Mac icons

| ROM | Symbol | Role |
|-----|--------|------|
| `0x1350` | `Boot_SCSIDeviceScan` | Scan the SCSI bus for devices |
| `0x1430` | `Boot_GetDefaultDevice` | Default boot device |
| `0x1460` | `Boot_MountStartupVolume` | Mount the startup volume |
| `0x14F0` | `Boot_ScanDriveQueue` | Drive queue scan |
| `0x1560` | `Boot_CheckMountedVolume` | Check mounted volume |
| `0x1590` | `Boot_NextBootDevice` | Next candidate device |
| `0x15A0` | `Boot_TestBootableVolume` | Is the volume bootable? |
| `0x15C0` | `Boot_CheckSystemFolder` | System Folder present? |
| `0x15D0` | `Boot_ValidateSystemFile` | Validate System file |
| `0x15F0` | `Boot_ValidateFinderFile` | Validate Finder |
| `0x1600` | `Boot_CheckBootBlocks` | Boot blocks present? |
| `0x1620` | `Boot_LoadBootBlocks` | Load boot blocks |
| `0x1640` | `Boot_CleanupFailedMount` | Cleanup on failed mount |
| `0x177E` | `Boot_SetupBootGlobals` | Boot globals |
| `0x17DA` | **`Boot_DrawWelcomeIcon`** | **Draw the HAPPY MAC (boot success icon)** |
| `0x1D10` | `Boot_FailedFallthrough` | Boot-failed fall-through |
| `0x203E` | `Boot_RetryFromScratch` | Retry boot |
| `0x2088` | `Boot_FindBootDriver` | Find boot driver |
| `0x20A4` | `Boot_LaunchSystemFile` | Launch the System file (hand off to OS) |
| `0x20AC` | `Boot_FindStartupDevice` | Startup device |
| `0x2142` | `Boot_CenterRect` | Center a rect (icon placement) |
| `0x2170` | `Boot_CenterAndDrawIcon` | Center + draw icon |
| `0x2240` | **`Boot_DrawSadMacIcon`** | **Draw the SAD MAC (boot failure icon + error code)** |

## Phase 3 — Trap / exception handlers (0x2310–0x2E00)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x2310` | `Trap_CrashHandler` | Crash handler |
| `0x25F0` | `SysInit_VectorTableSetup` | Vector table setup |
| `0x2690` | `Trap_GetDebuggerPtr` | Debugger pointer |
| `0x26A0` | `Trap_ExceptionHandler` | General exception handler |
| `0x27C0` | `Trap_PrivilegeViolation` | Privilege violation |
| `0x280E` | `Trap_DefaultHandler` | Default trap |
| `0x2A80` | `Trap_BusErrorHandler` | Bus-error handler |

## Phase 4 — POST main & machine classifier (0x2E00–0x3300)  ← our boot loops here

| ROM | Symbol | Role |
|-----|--------|------|
| `0x2E00` | `POST_Main` | POST main loop |
| `0x2E8C` | `POST_GetHWDescriptor` | Get HW descriptor |
| `0x2F18` | **`GetHardwareInfo_ClassifyMachine`** | **Machine classifier (returns box-ID). Our box-ID is NON-boot-capable → monitor.** |
| `0x3124` | `VIA_IER_WalkingBitProbe` | VIA1 IER address-decode aliasing probe |
| `0x3150` | `POST_WalkingBitProbe_EorVariant` | EOR-variant probe |
| `0x321A` | `POST_BuildHardwareSignature` | Build the 32-bit machine signature from VIA reads |

## Phase 5 — 68030 MMU / page-table build (0x42FE–0x4B86)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x42FE` | `MMU_Init_68030_AddressTranslation` | pmove CRP |
| `0x4392` | `POST_SetupBusErrorVector` | Bus-error vector |
| `0x43FE` | `POST_SetupNMIVector` | NMI vector |
| `0x4480` | `POST_TestDataBus` | Data-bus test |
| `0x4498` | `POST_TestAddressBus` | Address-bus test |
| `0x44BC` | `POST_TestRAMPattern` | RAM pattern test |
| `0x4508` | `VmBuild_WalkInstalledRamDescriptors` | RAM (addr,size) descriptor walk |
| `0x4538` | `POST_RAMSizeDetect` | RAM size / bank detect |
| `0x463E` | `VmInit_WalkRegionListByType` | Region-list walk |
| `0x476C` | `VmBuild_BuildPageTables` | Page-table build driver |
| `0x47B4` | `VmBuild_BuildFrameList` | Frame-list build |
| `0x48D6` | `VmBuild_BumpAlloc` | Page-table pool allocator |
| `0x4914` | `VmBuild_AppendFrameListEntry` | Append frame-list entry |
| `0x494A` | `VmBuild_ResolveFrameForRange` | Resolve frame for range |
| `0x49E4` | `VmBuild_BuildRootTable` | Root table |
| `0x4A0C` | `VmBuild_BuildLevelDescriptors` | Level descriptors |
| `0x4A4E` | `VmBuild_ScanFrameListAtLevel` | Scan frame list at level |
| `0x4A86` | `VmBuild_ComputeLevelIndexSpan` | Level index span |
| `0x4AA8` | `VmBuild_WriteTableDescriptor` | Table descriptor writer |
| `0x4AD4` | `VmBuild_WritePageDescriptorFromFrameList` | Leaf page descriptor writer |
| `0x4AFE` | `SysInit_InitDispatcher` | Dispatcher init |
| `0x4B0A` | `SysInit_InitDispatchTable` | Dispatch table |
| `0x4B5E` | `SysInit_AllocateDispatchTable` | Allocate dispatch table |
| `0x4B74` | `SysInit_CopyDispatchEntry` | Copy dispatch entry |
| `0x4B86` | `MMU_LoadCrpTcAndEnable` | pmove CRP/TC — translation goes live |

## Phase 6 — Slot Manager & built-in video (0x54BA–0x70D6)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x54BA` | `Phase21_PowerLedInit_RBV` | Power-LED / RBV init |
| `0x5C12` | `Slot_ValidateAndAdvanceSExecBlock` | Validate sExec block header |
| `0x5C3A` | `Slot_FindAndExecSExecBlock` | Slot Manager sExec for built-in video |
| `0x5DE0` | `Phase40_VideoInit` | Video init phase |
| `0x5E48` | `Video_ScanNuBusSlots` | Scan NuBus slots for video |
| `0x5F90` | `Video_ReadSlotConfig` | Read slot config |
| `0x60A0` | `Video_InitPrimarySlot` | Init primary video slot |
| `0x61A0` | `Video_ConfigureDisplay` | Configure display |
| `0x6242` | `Video_AllocGrafPort` | Allocate GrafPort |
| `0x680A` | `Video_SetupFramebuffer` | Set up framebuffer |
| `0x6D60` | `SlotMgr_AllocTable` | Slot Manager table alloc |
| `0x70D6` | `RBV_TimingCalibration` | RBV timing calibration |

## Phase 7 — VIA interrupt dispatch (0x9D80–0xA000)

| ROM | Symbol | Role |
|-----|--------|------|
| `0x9D80` | `VIA_InterruptDispatch` | VIA interrupt dispatch |
| `0x9DB0` | `VIA_DispatchBySource` | Dispatch by source |
| `0x9E56` | `VIA_Timer1Handler` | Timer 1 |
| `0x9F4C` | `VIA_Timer2Handler` | Timer 2 |
| `0x9F9A` | `VIA_EnablePowerLED` | Power LED on |
| `0x9FBA` | `VIA_DisablePowerLED` | Power LED off |
| `0x9FC6` | `VIA_ResetTimers` | Reset timers |

## Phase 8 — Memory-Manager / heap helpers (0xDB6A–0xDC00)

| ROM | Symbol | Role |
|-----|--------|------|
| `0xDB6A` | `FUN_4000db6a` | (heap walk) |
| `0xDB9C` | `HandleValidator_24bitPath` | 24-bit handle validation |
| `0xDBEC` | `ZoneValidator` | Heap-zone validator |

---

## How to use this to track the deviation

The boot-progress test `RealRom_Boot_TracePcLandmarks` single-steps and prints each
named landmark as it is reached (the names match this map). Run it to see the live
sequence; the **last landmark before the SCC monitor** is the deviation neighbourhood.
The named landmark constants live in `tests/MacIIciRomMap.cs`.

Current deviation: the boot reaches `POST_Main` / `GetHardwareInfo_ClassifyMachine`,
runs `MMU_Init_68030` + `VmBuild_*`, and then — instead of `POST_RouteResult` handing
off to `Boot_AttemptBoot` (0x2FC) — the machine-ID classifier returns a non-boot-capable
box-ID and the boot routes into the SCC serial monitor. **No `Boot_*` icon function
(Happy/Sad Mac) is ever entered.**

The full machine-classifier mechanism (the exact reason for the non-boot-capable
box-ID) is in [`DOCS/MacIIci_BIOS_POST_BootFlow.md`](MacIIci_BIOS_POST_BootFlow.md) §3/§6.
