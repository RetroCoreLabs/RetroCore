# Sun2 Boot: Exception Frames & FC Analysis

## Status: Partially Fixed — Boots to Same Point as Old CPU

The NuGet MC68KCpu now boots Sun2 BSD to the same point the old Cpu68K
reached before failing. The SSW/PC/FC fixes in ExceptionHandling.cs were
the first critical issue. This document records everything we know for
continued debugging.

---

## 1. What Was Fixed (Commit 39c4190d)

### Bug 1: SSW Missing FC and IF/DF Flags
**File**: `src/ExceptionHandling.cs` line 200
**Before**: `ushort ssw = (ushort)(isRead ? 0x0100 : 0x0000);` — only R/W bit
**After**: FC bits [2:0] + IF/DF (bits 13/12) + R/W (bit 8)
**Impact**: BSD page fault handler reads SSW to determine faulting address space.
Without FC bits, it couldn't distinguish user vs supervisor, data vs program.

### Bug 2: PC Used Instead of PPC for Bus Errors
**File**: `src/ExceptionHandling.cs` line 216
**Before**: `cpu.PC` (already advanced past faulting instruction)
**After**: `cpu.PPC` for bus errors, `cpu.PC` for address errors
**Impact**: Page fault handler uses frame PC to restart faulting instruction after
mapping the page. Wrong PC = wrong restart address = crash.

### Bug 3: FC Overwritten Before SSW Construction
**File**: `src/ExceptionHandling.cs` line 151
**Before**: `cpu.FunctionCode = FC_SUPERVISOR_DATA` before SSW was built
**After**: Capture `faultFC` at entry, with stale-value correction
**Impact**: SSW always showed FC=5 regardless of actual faulting access.

### Bug 4: 68000 accessInfo Missing FC and I/N
**File**: `src/ExceptionHandling.cs` line 251
**Before**: Only R/W bit at position 4
**After**: FC bits [2:0] + I/N (bit 3) + R/W (bit 4)

---

## 2. Architecture: How Sun2 Uses Exception Frames

### Memory Map via Function Codes
Sun2 uses FC to route memory accesses through different paths:

| FC | Name | Sun2 Usage |
|----|------|------------|
| 1 | User Data | User process memory → MMU mapped |
| 2 | User Program | User instruction fetch → MMU mapped |
| 3 | IO Data (FC3) | MMU registers and SunDevices (special) |
| 5 | Supervisor Data | Kernel data access → MMU mapped |
| 6 | Supervisor Program | Boot: ROM overlay; Post-boot: MMU mapped |
| 7 | CPU Space | Interrupt acknowledge |

**Key code paths** in `MachineSun2Memory.cs`:
- **Line 795**: `FC == IODataSpace (3)` → routes to MMU registers or SunDevices
- **Line 812**: `FC == SupervisorProgramSpace (6)` + not booted → forces ROM
- **Line 836**: All other accesses → `FindMemoryObject()` → MMU translation

### Bus Error Flow
```
MachineSun2Memory.ReadMemory/WriteMemory
  → FindMemoryObject(addr, CpuGetFunctionCode(), isRead, ...)
    → _mmu.MapCpuAddress(addr, fc, isRead)
      → Page fault? → bus_error(phys, virt, isRead, memSpace)
        → CpuRaiseTrapBusError(...)
          → Cpu680xx.RaiseTrapBusError(...)
            → throw BusErrorException(virtualAddress, isRead)
              → MC68KCpu.ExecuteOneSafe() catches it
                → ExceptionHandling.ProcessBusAddressError(...)
                  → Pushes Format $8 frame with SSW
                  → Vectors to bus error handler
```

### What BSD Reads from the Frame
The kernel's page fault handler (bus error vector) reads:
1. **SSW bits [2:0]** — FC of faulting access → which address space
2. **SSW bit 13 (IF)** — instruction fetch flag
3. **SSW bit 12 (DF)** — data fetch flag
4. **SSW bit 8 (R/W)** — read vs write
5. **Fault address** (SP+$0A) — virtual address that faulted
6. **PC** (SP+$02) — instruction to restart after page is mapped

---

## 3. Known Remaining Issues & Suspects

### 3a. FC Tracking Is Incomplete
The NuGet CPU does NOT track FC per-access during normal execution.
`cpu.FunctionCode` is only explicitly set during:
- **Reset**: FC = 6 (supervisor program)
- **Exception processing**: FC = 5 (supervisor data)
- **MOVES**: FC = SFC or DFC value
- **Vector reads**: FC = 5 (supervisor data)

During normal instruction execution (fetches, data reads/writes), FC is
NOT updated. This means:
- After exception return, FC stays at 5 (supervisor data)
- Instruction fetches should be FC=6 (supervisor) or FC=2 (user), but FC=5
- User-mode data accesses should be FC=1, but FC stays at 5

**Workaround in ExceptionHandling.cs** (lines 120-128):
```csharp
if (cpu.SupervisorFlag == 0 && (faultFC == 5 || faultFC == 6))
    faultFC = 1; // User data space
else if (faultFC == 0)
    faultFC = cpu.SupervisorFlag != 0 ? 5 : 1;
```
This corrects user-mode stale FC, but does NOT distinguish data vs program
space in supervisor mode (always reports FC=5, never FC=6 for code fetches).

**Impact on Sun2**: During boot, the kernel is in supervisor mode. Data accesses
get FC=5 (correct). Instruction fetches get FC=5 (should be FC=6). The line 812
check `CpuGetFunctionCode() == SupervisorProgramSpace` only matters before
BOOTn is set (ROM overlay period). After boot, the MMU handles everything.

### 3b. RaiseTrapBusError Discards Information
```csharp
// Cpu680xx.cs line 556-558
public void RaiseTrapBusError(uint physicalAddress, uint virtualAddress, bool isRead, byte memorySpace)
{
    throw new BusErrorException(virtualAddress, isRead);
}
```
- `physicalAddress` is discarded (not in BusErrorException)
- `memorySpace` is discarded (Sun2 MMU's memory space byte)
- The old Cpu68KTrapException carried FunctionCode; BusErrorException does not

### 3c. Cpu680xxRegisters.FunctionCode Is Read-Only
```csharp
// Cpu680xxRegisters.cs line 253-255
public CpuFunctionCode FunctionCode
{
    get => (CpuFunctionCode)_cpu.State.FunctionCode;
}
```
Returns raw `cpu.State.FunctionCode`. Since FC is not updated per-access,
this returns stale values. The Sun2 MMU calls `CpuGetFunctionCode()` on
EVERY memory access (lines 795, 812, 836, 885, 933, etc.) — it's getting
stale FC values for non-MOVES accesses.

**The old Cpu68K** computed FC dynamically per-access based on supervisor flag
and access type (data/program). The new CPU doesn't do this.

### 3d. RTE Format $8 Frame — SSW Fields Not Restored
```csharp
// RTS.template.cs lines 69-80 (OpRTE)
case 8: // Format 8: 29-word bus/address error frame (68010)
    PopWord(ref cpu);  // SSW — discarded
    PopLong(ref cpu);  // Fault address — discarded
    for (int i = 0; i < 22; i++)
        PopWord(ref cpu); // Internal state — discarded
    break;
```
Real 68010 uses SSW's RR (rerun) flag to determine if the bus cycle should
be retried. Our emulation ignores this — we always restart the full instruction
from PPC. For most cases this is equivalent, but TAS or other read-modify-write
instructions might behave differently.

### 3e. FC During Exception Stack Frame Writes
When pushing the bus error frame, FC is set to 5 (supervisor data) for all
bus cycles. This affects the Sun2 MMU since it routes accesses based on FC.
The MMU must map the supervisor stack correctly during exception processing
for the frame to be written successfully.

### 3f. Interrupt Processing FC
`ProcessInterrupt()` (line 298) sets FC=5 for stack frame writes and vector
reads. This is correct per Motorola spec. But after vectoring to the handler,
FC stays at 5. The handler's first instruction fetch should technically see
FC=6 (supervisor program), but it sees FC=5.

---

## 4. Stack Frame Layouts (Reference)

### 68010 Format $8 — Bus/Address Error (58 bytes, 29 words)

```
SP+$00: SR (word)              — saved status register
SP+$02: PC (long)              — PPC for bus error, PC for address error
SP+$06: Format/Vector (word)   — 0x8008 for bus error, 0x800C for addr error
SP+$08: SSW (word)             — Special Status Word (see below)
SP+$0A: Fault Address (long)   — virtual address that caused the fault
SP+$0E: Reserved (6 words)     — buffers: instruction input, data in/out, reserved
SP+$1A: Internal (16 words)    — 8 long-word internal registers (zeroed in emulation)
```

### SSW Bit Layout (68010)

```
Bit 15: RR — Rerun flag (1 = retry bus cycle on RTE)
Bit 14: Reserved
Bit 13: IF — Instruction Fetch (program space FC 2 or 6)
Bit 12: DF — Data Fetch (data space FC 1 or 5)
Bit 11: RM — Read-Modify-Write (TAS instruction)
Bit 10: HB — High Byte transfer
Bit  9: BY — Byte transfer
Bit  8: RW — Read/Write (1=read, 0=write)
Bits 7-3: Reserved
Bits 2:0: Function Code of faulting access
```

### 68010 Format 0 — Normal Exception (8 bytes, 4 words)

```
SP+$00: SR (word)
SP+$02: PC (long)
SP+$06: Format/Vector (word)   — 0x0000 | (vector * 4)
```

Used by: TRAP, TRAPV, CHK, divide-by-zero, privilege violation, trace,
illegal instruction, Line-A/F, interrupts.

### 68000 Group 0 Frame (14 bytes)

```
SP+$00: Access Info (word)     — R/W (bit 4) | I/N (bit 3) | FC (bits 2:0)
SP+$02: Access Address (long)
SP+$06: Instruction Register (word)
SP+$08: Status Register (word)
SP+$0A: Program Counter (long) — PPC for bus errors
```

---

## 5. FC Value Reference

| Value | Name | Mnemonic | Usage |
|-------|------|----------|-------|
| 0 | Reserved | — | Undefined / not set |
| 1 | User Data | UD | User process data access |
| 2 | User Program | UP | User instruction fetch |
| 3 | FC3 | — | Reserved (68000), CPU space (Sun2: MMU/IO) |
| 4 | Reserved | — | Undefined |
| 5 | Supervisor Data | SD | Kernel data access, exception frames |
| 6 | Supervisor Program | SP | Kernel instruction fetch, reset vectors |
| 7 | CPU Space | CS | Interrupt acknowledge cycle |

---

## 6. Comparison: Old Cpu68K vs NuGet MC68KCpu

| Feature | Old Cpu68K | NuGet MC68KCpu | Match? |
|---------|-----------|----------------|--------|
| SSW FC bits [2:0] | From exception object | From cpu.FunctionCode + correction | ~ |
| SSW IF/DF flags | From FC in exception | From FC value comparison | YES |
| SSW R/W bit | From exception.IsRead | From isRead parameter | YES |
| SSW RR (rerun) | 0 | 0 | YES |
| SSW RM (RMW) | 0 | 0 | YES |
| PC in bus error | PPC (AccessFault) | PPC (BusError) | YES |
| PC in addr error | PC | PC | YES |
| FC per-access | Dynamic (supervisor + data/program) | Static (stale) | NO |
| FC via MOVES | SFC/DFC | SFC/DFC | YES |
| Frame size (010) | 58 bytes | 58 bytes | YES |
| Frame size (000) | 14 bytes | 14 bytes | YES |
| Push order | Highest addr first | Highest addr first | YES |
| BusError carries FC | Yes (in exception obj) | No (BusErrorException) | NO |
| BusError carries phys addr | Yes | No (discarded) | NO |

---

## 7. Working Sun2 Emulator Comparison (`WSL: ~/repos/emulator-sun-2`)

Analysis of the working Musashi-based Sun2 emulator that successfully boots
Sun2 BSD. This emulator uses a 4-stage pipeline for bus error handling.

### 7a. Bus Error Pipeline (4 Stages)

The working emulator handles bus errors VERY differently from our approach:

```
WORKING EMULATOR (deferred delivery):
  1. m68ki_remember_access() — records PC, addr, FC, R/W, size BEFORE every access
  2. cpu_map_address() detects fault → pending_buserr() → m68k_mark_buserr()
     copies tracked access info to m68ki_fault_* variables, sets fault_pending=1
  3. Main loop: if (g_buserr) → m68k_set_buserr() → triggers exception
  4. m68ki_exception_buserr() builds Format $8 frame

OUR EMULATOR (immediate throw):
  1. Memory access triggers BusErrorException during instruction execution
  2. ExecuteOneSafe() catches it
  3. ProcessBusAddressError() builds Format $8 frame immediately
  4. No per-access FC/PC tracking — uses cpu.FunctionCode (stale) and cpu.PPC
```

**Key difference**: The working emulator records the EXACT FC and PC for every
memory access BEFORE it happens. When a fault occurs, it has the precise access
context. Our emulator relies on cpu.FunctionCode which may be stale.

### 7b. SSW Encoding — CRITICAL MISMATCH

**Working emulator**: `(!write << 4) | fc`
```
Bit  4: R/W (1=read, 0=write)
Bits 2:0: Function Code
All other bits: ZERO (no IF, DF, RR, RM, HB, BY)
```

**Our emulator**: Per Motorola 68010 manual
```
Bit 15: RR (rerun) — 0
Bit 13: IF (instruction fetch) — set for FC 2/6
Bit 12: DF (data fetch) — set for FC 1/5
Bit  8: R/W (1=read, 0=write)
Bits 2:0: Function Code
```

**Concrete examples**:

| Access Type | Working Emu SSW | Our SSW | Motorola Spec SSW |
|-------------|-----------------|---------|-------------------|
| Supervisor data read (FC=5) | 0x0015 | 0x1105 | 0x1105 |
| Supervisor data write (FC=5) | 0x0005 | 0x1005 | 0x1005 |
| Supervisor program read (FC=6) | 0x0016 | 0x2106 | 0x2106 |
| User data read (FC=1) | 0x0011 | 0x1101 | 0x1101 |
| User data write (FC=1) | 0x0001 | 0x1001 | 0x1001 |

**Our SSW matches the Motorola spec. The working emulator does NOT.**

The working emulator uses the same bit layout as the 68000 Group 0 access
info word (R/W at bit 4), not the 68010 SSW (R/W at bit 8). This is technically
incorrect per the 68010 manual, but it works because:

1. BSD reads FC from `ssw & 0x07` — same in both encodings
2. BSD may read R/W from `ssw & 0x10` (bit 4) if adapted for this emulator,
   or the BSD kernel may not check R/W during the critical page fault path
3. The IF/DF flags (bits 13/12) are absent in the working emulator — BSD
   either doesn't check them or derives the info from FC bits alone

**VERDICT**: Our SSW is more correct per Motorola spec. If Sun2 BSD checks
R/W at bit 4 (working emulator convention) instead of bit 8 (Motorola spec),
we would need to change. But since our code already boots to the same point,
the R/W bit position may not matter for the current failure.

### 7c. Per-Access FC Tracking

```c
// Working emulator: called before EVERY memory access (m68kcpu.h:461)
m68ki_remember_access(PC, address, function_code, write_flag, size)
```

The working emulator has **accurate FC for every access** because it tracks it
at the access level. Function code is derived dynamically:
- Instruction fetch: supervisor_flag ? 6 : 2
- Data access: supervisor_flag ? 5 : 1
- MOVES: SFC or DFC value
- Interrupt ack: 7

**Our emulator**: `cpu.FunctionCode` is set explicitly only during Reset (=6),
exception processing (=5), MOVES (=SFC/DFC), and vector reads (=5). During
normal instruction execution, it retains the last-set value (typically 5 from
the previous exception).

**Impact**: When Sun2 MMU calls `CpuGetFunctionCode()` during every ReadMemory/
WriteMemory, it gets the stale value instead of the correct per-access FC. This
is a significant difference that could cause incorrect MMU routing, especially
for instruction fetches (should be FC=6 in supervisor mode, but we return FC=5).

### 7d. Frame Construction Differences

| Aspect | Working Emulator | Our Emulator |
|--------|-----------------|--------------|
| **Internal state (22 words)** | fake_push (SP adjust only, no writes) | real writes of zero |
| **Buffers (6 words)** | 3 push_16(0) + 3 interleaved fake_push | All push_16(0) |
| **Push protection** | Checks FAULT_NOT_PENDING before SP update | No protection (could corrupt SP on double fault) |
| **Page-crossing fixup** | Adjusts fault addr for 32-bit straddle | No fixup |
| **Total frame size** | 58 bytes (29 words) | 58 bytes (29 words) |
| **Push order** | Top-down (SR first, then PC, etc.) | Top-down (same) |

The fake pushes vs real zero writes shouldn't matter functionally — the real
68010 writes internal microcode state there that is implementation-specific.
BSD shouldn't read those fields.

### 7e. Bus Error Delivery Timing

**Working emulator**: Deferred to main loop
```c
// sim/sim68k.c:1883
if (g_buserr) {
    g_buserr = 0;
    m68k_set_buserr(g_buserr_pc);  // triggers m68ki_exception_buserr()
}
// Then: m68k_execute() for next instruction
```

The faulting instruction may have PARTIALLY completed before the bus error
is delivered. Registers/memory modified before the faulting access are NOT
rolled back.

**Our emulator**: Immediate via exception throw
```csharp
// BusErrorException thrown during memory access
// Caught by ExecuteOneSafe() → ProcessBusAddressError()
```

The faulting instruction is unwound by the exception. No partial effects.

**Impact**: For most cases these are equivalent — the 68010's Format $8 frame
is designed to restart the instruction from PPC regardless. But for instructions
that modify memory or registers before the faulting access (e.g., MOVE with
pre-decrement source and faulting destination), the intermediate state differs.

### 7f. Fault-During-Fault (Double Bus Error) Protection

**Working emulator**: Each push checks `FAULT_NOT_PENDING` before updating SP.
If a bus error occurs while pushing the stack frame, SP is not corrupted further.
Does NOT implement proper CPU halt on double bus fault.

**Our emulator**: `ExecuteOneSafe()` catches exceptions during exception frame
writes in a nested try/catch. On double fault: `cpu.HaltedFlag = 1; cpu.StopFlag = 1;`
(proper halt behavior).

### 7g. Vector Fetching

**Working emulator**: `m68ki_read_program_32((vector << 2) + REG_VBR)`
Uses "program" read (FC=6 supervisor program space).

**Our emulator**: `cpu.Bus.ReadMemory32(vectorAddr & cpu.AddressMask)`
FC is set to 5 (supervisor data) before the read.

**Difference**: Vector table reads should arguably be FC=5 (supervisor data)
per Motorola spec — they're data reads from the vector table, not instruction
fetches. The working emulator using FC=6 (program) is technically incorrect
but may not matter if the Sun2 MMU maps supervisor data and program spaces
the same way.

---

## 8. Priority Fixes Based on Working Emulator Comparison

### P0 — Critical (likely blocking Sun2 boot)
1. **Per-access FC tracking**: Add FC derivation to MemoryAccess functions
   so `CpuGetFunctionCode()` returns correct FC for every access.
   - FetchWord/FetchLong: FC = supervisor ? 6 : 2
   - ReadByte/ReadWord/ReadLong: FC = supervisor ? 5 : 1
   - WriteByte/WriteWord/WriteLong: FC = supervisor ? 5 : 1
   - MOVES already handles this via HasFunctionCodeOverride

### P1 — Important (may affect page fault recovery)
2. **SSW encoding investigation**: Determine whether Sun2 BSD checks R/W
   at bit 4 (working emulator) or bit 8 (Motorola spec). If bit 4, change
   our SSW encoding to match.

### P2 — Nice to have
3. **Page-crossing fixup**: For 32-bit accesses straddling page boundaries,
   adjust fault address to the word that actually faulted.
4. **Push protection**: Check for nested faults during frame construction
   before updating SP.

---

## 9. Current Boot Status

Sun2 BSD boots with the NuGet MC68KCpu (68010 mode) to the same point as
the old Cpu68K. Boot **stops during disk mount** — fstab is not created.

This is likely related to the per-access FC tracking issue (section 7c/8 P0):
- The MMU uses FC to route memory accesses
- Without per-access FC, instruction fetches get FC=5 instead of FC=6
- Disk I/O and filesystem operations may involve user-space memory copies
  (copyin/copyout via MOVES) where correct FC is critical
- The working Sun2 emulator tracks FC per-access; we don't

**Next step**: Implement per-access FC tracking in MemoryAccess.cs, then
compare with the working emulator at `WSL: ~/repos/emulator-sun-2`.

---

## 10. Key Files

| File | Purpose |
|------|---------|
| `Nuget/.../src/ExceptionHandling.cs` | Exception frame construction (FIXED) |
| `Nuget/.../src/Templates/RTS.template.cs` | RTE implementation (Format $8 pop) |
| `Nuget/.../src/MC68KCpu.cs` | ExecuteOneSafe() — catches bus errors |
| `Nuget/.../src/MemoryAccess.cs` | FunctionCode override for MOVES |
| `Nuget/.../src/CpuState.cs` | FunctionCode, HasFunctionCodeOverride fields |
| `Emulated.Machines/68K/Cpu680xx.cs` | Adapter: RaiseTrapBusError() |
| `Emulated.Machines/68K/Cpu680xxRegisters.cs` | FunctionCode property |
| `Emulated.Machines/Sun/Sun2/MachineSun2Memory.cs` | MMU, FC routing, bus errors |
| `Emulated.HW/.../Instructionset.Helpers.cs` | Old CPU: CreateSpecialStatusWord, CreateStackFrame8 |
| `Emulated.HW/.../HelperEnums.cs` | SpecialStatusWord enum, CpuFunctionCode enum |
