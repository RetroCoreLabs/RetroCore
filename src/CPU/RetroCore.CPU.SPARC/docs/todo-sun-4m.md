# Sun-4m Architecture: SRMMU Implementation Plan

## Overview

Moving from Sun-4c (PMEG-based) to Sun-4m (SRMMU-based) is **not an incremental upgrade** — it requires replacing the entire memory management model and parts of the system architecture.

Sun-4m systems (SPARCstation 5, 10, 20) use:
- **SRMMU** (SPARC Reference MMU) — hardware TLB with software-managed page tables
- **SMP** (multi-CPU) support
- **Cache coherency** model
- Different device set (IOMMU, different interrupt controller)

## Core Architectural Difference

### Current Model (Sun-4c)

```
VA → Segment Map → PMEG → PTE → PA

- Fixed structure
- No TLB (effectively)
- Hardware-controlled mapping tables (segment/page maps in CPU-accessible arrays)
```

### Required Model (Sun-4m / SRMMU)

```
VA → TLB lookup → (hit → PA)
              ↓ miss
        Page table walk (software-defined)
              ↓
        Fill TLB → retry
```

The TLB becomes central. Page tables are no longer fixed like PMEGs — they are software-defined multi-level structures in main memory.

## Minimum Components Required

### 1. SRMMU Control Registers

| Register | Purpose |
|----------|---------|
| Context Table Pointer (CTP) | Root of address space — points to context table in memory |
| Context Register | Current address space (selects which page table root to use) |
| Fault Status Register (FSR) | Trap cause (fault type, access level, overwrite bit) |
| Fault Address Register (FAR) | Faulting virtual address |
| Control Register | MMU enable, cache enable, no-fault mode |

### 2. TLB (Translation Lookaside Buffer)

This is the biggest missing piece. Every memory access must check the TLB.

**Structure:**
- Fully associative or set-associative (start with fully associative, small size e.g. 32 entries)
- Each entry contains:
  - Virtual address tag
  - Context number
  - Physical page number
  - Access permissions (read/write/execute, user/supervisor)
  - Cache flags (cacheable, modified, referenced)

**Required operations:**

| Operation | Requirement |
|-----------|------------|
| Lookup | Every memory access — check VA+context against TLB entries |
| Miss | Trigger page table walk, then fill TLB |
| Fill | Software (OS) inserts entries via page table walk or explicit ASI writes |
| Flush | ASI-based invalidation (flush by context, page, segment, or all) |

### 3. Page Table Format (Software-Defined)

Unlike Sun-4c, there are **no PMEGs and no fixed segment structure**. Instead, multi-level page tables reside in main memory:

| Level | Description | Index bits |
|-------|-------------|-----------|
| Level 0 | Context table | Context register → root pointer |
| Level 1 | Region table | VA[31:24] (256 entries) |
| Level 2 | Segment table | VA[23:18] (64 entries) |
| Level 3 | Page table | VA[17:12] (64 entries) |

Each entry either:
- Points to the next level table (Page Table Descriptor)
- Is a final PTE (Page Table Entry with physical address + permissions)

The walker must support **variable depth** — an entry at any level can be a PTE (large page) or a pointer to the next level.

**PTE format (32-bit):**

| Bits | Field | Description |
|------|-------|-------------|
| 31:8 | PPN | Physical Page Number |
| 7 | C | Cacheable |
| 6 | M | Modified |
| 5 | R | Referenced |
| 4:2 | ACC | Access permissions (8 combinations) |
| 1:0 | ET | Entry Type (0=invalid, 1=PTD, 2=PTE, 3=reserved) |

### 4. MMU Fault Handling

Must generate traps for:
- **TLB miss** (page table walk finds invalid entry)
- **Protection fault** (access violates permissions)
- **Invalid mapping** (entry type = invalid)

Must populate before trap:
- **FAR** = faulting virtual address
- **FSR** = fault type + access type + level where fault occurred

### 5. ASI Space (Expanded)

SRMMU uses significantly more ASIs than Sun-4c:

| ASI | Purpose |
|-----|---------|
| 0x00 | MMU register access |
| 0x02 | System/Control space |
| 0x03 | MMU page table walk (diag) |
| 0x04 | MMU TLB access |
| 0x08-0x0B | Normal user/supervisor instruction/data |
| 0x10-0x1F | Flush operations (by page, segment, region, context, entire) |
| 0x20 | MMU bypass (physical) |
| 0x36 | I-cache tag/data |
| 0x37 | D-cache tag/data |

## CPU-Level Changes Required

### Trap Handling (More Complex)

- Precise traps for MMU faults (instruction access fault, data access fault)
- Correct delay slot handling during faults
- Different trap types with distinct vectors
- Full SPARC v8 trap model compliance

### SPARC v8 Compliance (Strict)

Sun-4m requires strict v8 compliance:
- Hardware multiply/divide (already implemented: CY7C601)
- Correct ASI behavior on every access
- Precise exception reporting

## System-Level Requirements (Beyond MMU)

### Interrupt System

- Advanced interrupt controller (different from Sun-4c)
- Per-CPU interrupt routing (for SMP)
- Timer interrupts

### Cache Model (Minimum Stub Required)

- Instruction + data cache behavior
- Cache enable/disable via MMU control register
- Can initially stub as non-coherent/always-hit, but must expose control bits

### SMP (Optional Initially)

- Sun-4m systems are often multi-CPU (SS10, SS20)
- Start with single CPU mode
- Ignore SMP initially

### Devices (Different from Sun-4c)

| Device | Sun-4c | Sun-4m |
|--------|--------|--------|
| SCSI | NCR5380 | NCR 53C9x (ESP) |
| Ethernet | Am7990 LANCE | Am7990 or Happy Meal |
| DMA | LSI L64854 | Different DMA controller |
| IOMMU | None | Present (manages DMA addresses) |
| Interrupt | Simple | Advanced interrupt controller (Slavio) |

### Peripheral Base Addresses (Sun-4m Physical Memory Map)

Reference: QEMU `hw/sparc/sun4m.c`. Use these to validate the C# address decoder.

| Peripheral | Base Physical Address | Description |
|------------|:--------------------:|-------------|
| IOMMU | `0x10000000` | Controls DMA for SBus devices |
| TCX/cgthree | `0x50000000` | Framebuffer / Video RAM |
| Slavio Misc | `0x71100000` | System configuration and diagnostics |
| Interrupts | `0x71F00000` | System-wide interrupt controller |
| Timers | `0x71D00000` | System and CPU-specific timers |
| NVRAM | `0x71200000` | Clock and IDPROM (M48T02/08) |
| Zilog Serial (ESCC) | `0x71100000` | Keyboard, mouse, and console serial |
| ESP SCSI | `0x78800000` | SCSI controller for disk and tape |
| Lance Ethernet | `0x78C00000` | Network controller |

**Comparison with Sun-4c addresses:**

| Peripheral | Sun-4c Address | Sun-4m Address | Notes |
|------------|:-:|:-:|-------|
| Boot PROM | `0xF0000000` | OpenBoot in SBus space | Different mapping |
| Serial | `0xF1000000` | `0x71100000` | Completely different |
| Framebuffer | `0xF2000000` | `0x50000000` | Different base |
| SCSI | N/A (via SBus) | `0x78800000` | New ESP controller |
| IOMMU | None | `0x10000000` | New in Sun-4m |
| Interrupts | Simple in Enable reg | `0x71F00000` | Dedicated controller |

### IOMMU (I/O Memory Management Unit)

A major difference from Sun-4c: Sun-4m machines use an **IOMMU** to separate I/O address space from kernel memory. SBus devices (Lance Ethernet, ESP SCSI) do **not** see physical RAM directly — they use DVMA (Direct Virtual Memory Access) addresses that must be translated through the IOMMU.

**QEMU reference:** `hw/sparc/sun4m_iommu.c`

| Register | Purpose |
|----------|---------|
| IOMMU_CTRL | Control register (enable, page size, diagnostics) |
| IOMMU_BASE | Base address of IOMMU page table in physical memory |
| IOMMU_AFAR | Address Fault Address Register |
| IOMMU_AFSR | Address Fault Status Register |
| IOMMU_TLBFLUSH | TLB flush register |

**Translation flow:**
```
SBus device DMA address (DVMA VA)
    → IOMMU page table lookup (in physical memory)
    → Physical RAM address
```

**Implementation notes:**
- IOMMU page table is a simple single-level array of PTEs in physical memory
- Each PTE maps a DVMA page (4KB or 64KB depending on IOMMU_CTRL page size)
- Must be implemented before any DMA device (ESP SCSI, Lance Ethernet) can function
- Can be stubbed as passthrough initially if DMA devices are not yet needed

### Multiprocessing (SMP) — SS-10/SS-20

For SPARCstation 10 and 20, SMP support is required. Each CPU has dedicated interrupt and timer registers at per-CPU offsets:

**Per-CPU interrupt registers:**
```
Base: 0x71F00000
CPU 0: 0x71F00000
CPU 1: 0x71F01000
CPU 2: 0x71F02000
CPU 3: 0x71F03000
```

**Per-CPU timer registers:**
```
Base: 0x71D00000
CPU 0: 0x71D00000
CPU 1: 0x71D01000
CPU 2: 0x71D02000
CPU 3: 0x71D03000
```

**SMP implementation requirements:**
- Multiple CPU instances sharing the same memory bus
- Inter-processor interrupts (IPI) via interrupt controller
- Cache coherency protocol (can be stubbed initially)
- Atomic operations (LDSTUB, SWAP, CAS) must be truly atomic across CPUs
- Memory barrier semantics (STBAR) become meaningful

**QEMU reference:** Per-CPU register layout in `hw/sparc/sun4m.c`, interrupt routing in `hw/intc/slavio_intctl.c`.

### MBus Architecture

Sun-4m uses **MBus** as the CPU-to-memory interconnect (replacing Sun-4c's simpler bus):

- MBus connects CPUs, memory controller, and SBus bridge
- SBus devices connect through the SBus-to-MBus bridge
- IOMMU sits between SBus and MBus
- Memory controller manages DRAM access from MBus

```
CPU 0 ──┐
CPU 1 ──┤
CPU 2 ──┼── MBus ── Memory Controller ── DRAM
CPU 3 ──┤
        └── SBus Bridge ── IOMMU ── SBus ── ESP/Lance/FB
```

For emulation purposes, MBus can be treated as a simple shared memory bus. The important part is the IOMMU sitting between SBus devices and physical memory.

## Implementation Roadmap

### Step 1 — Replace MMU Core
- Remove PMEG model (or keep for Sun-4c, add new SRMMU alongside)
- Implement Context Table Pointer, Context Register
- Implement multi-level page table walker
- Implement control registers (enable, FSR, FAR)

### Step 2 — Add TLB
- Start simple: fully associative, 32 entries
- Implement: lookup, insert, flush
- Every memory access goes through TLB first

### Step 3 — Implement Fault Handling
- Generate traps on: TLB miss (after walk fails), protection violation, invalid mapping
- Populate FSR/FAR before trap
- Wire into CPU trap mechanism

### Step 4 — Implement ASI Interface
- TLB read/write via diagnostic ASIs
- Flush operations (page, segment, region, context, entire)
- MMU register access via ASI 0x00

### Step 5 — System Integration
- New `MachineSun4m.cs` (not a modification of MachineSun4)
- Wire up Sun-4m device set
- Stub cache model

### Step 6 — Boot Target OS
- NetBSD/sparc (easier first target — simpler kernel)
- SunOS 4.x / Solaris 2.x (eventual goal)

## Effort Assessment

| Component | Complexity | Notes |
|-----------|-----------|-------|
| TLB implementation | High | Central to every memory access |
| Page table walker | High | Multi-level, variable depth |
| Fault handling | Medium | FSR/FAR population, trap vectors |
| ASI support | Medium | More ASIs than Sun-4c |
| CPU trap correctness | High | Precise faults in delay slots |
| Full Sun-4m system | Very High | New devices, interrupt controller, IOMMU |

## Summary

Moving from Sun-4c to Sun-4m requires:

1. **SRMMU architecture** — completely new MMU, not a modification
2. **Hardware TLB** — every memory access must check the TLB
3. **Software-defined page tables** — multi-level walk through main memory
4. **Full MMU fault/trap system** — FSR/FAR population, precise exceptions
5. **Expanded ASI interface** — TLB access, flush operations, diagnostic registers
6. **(Optional) SMP + cache model** — can be deferred initially

The Sun-4c and Sun-4m implementations should coexist as separate memory classes (`MachineSun4Memory` vs `MachineSun4mMemory`), since the architectures are fundamentally different.

---

## Emulation Targets (After SRMMU Implementation)

### Tier 1 — Single CPU, Basic Devices

| Machine | CPU | SMP | Requirements | Notes |
|---------|-----|:---:|-------------|-------|
| SPARCstation LX | microSPARC | No | SRMMU + basic interrupts | Simplest Sun-4m system |
| SPARCstation Classic | microSPARC | No | SRMMU + basic devices | Low-end desktop |
| SPARCstation 10 (single CPU) | SuperSPARC | Optional | SRMMU + CPU + interrupts | Run in single CPU mode |

### Tier 2 — SMP, Cache Model

| Machine | CPU | SMP | Requirements | Notes |
|---------|-----|:---:|-------------|-------|
| SPARCstation 10 | SuperSPARC | Yes | Add SMP + cache model | Main reference platform |
| SPARCstation 20 | SuperSPARC / HyperSPARC | Yes | SMP + cache + stable MMU | Faster SS10 evolution |

### Tier 3 — Server-Class

| Machine | CPU | SMP | Requirements | Notes |
|---------|-----|:---:|-------------|-------|
| SPARCserver 600MP | SuperSPARC | Yes (multi) | Full SMP + interrupt routing | Server-class system |

## OS Support Matrix (Sun-4m)

| OS | Support Level | Notes |
|----|:------------:|-------|
| SunOS 4.x | Supported | Compatibility mode |
| Solaris 2.x (2.4-2.6) | Primary target | Requires full SRMMU |
| NetBSD/sparc | Excellent | Best debugging OS, simplest kernel |
| OpenBSD/sparc (early) | Partial | Depends on device support |

## Implementation Requirements by Tier

| Feature | Tier 1 | Tier 2 | Tier 3 |
|---------|:------:|:------:|:------:|
| SRMMU core (page tables + context) | Required | Required | Required |
| TLB (lookup + fill + flush) | Required | Required | Required |
| MMU fault handling | Required | Required | Required |
| ASI support (SRMMU ops) | Required | Required | Required |
| Interrupt system | Basic | Advanced | Full routing |
| Cache model | Stub OK | Partial required | Required |
| SMP support | Not needed | Required | Required |

## Transition Summary (From Current State)

| Area | Sun-4c (Current) | Sun-4m (Target) |
|------|:-:|:-:|
| MMU model | PMEG-based | TLB + page tables |
| Translation | Fixed hardware tables | Software-defined |
| TLB | None | Required |
| Context handling | Simple (8/16 contexts) | Extended |
| SMP | None | Supported |
| Target systems | SS1 / SS2 / IPX / IPC / SLC / ELC | SS10 / SS20 / LX / Classic |

## Practical Development Path

| Step | Target | Goal |
|------|--------|------|
| Step 1 | SRMMU core | Replace PMEG MMU with TLB + page table walker |
| Step 2 | SPARCstation LX | First bootable Sun-4m system |
| Step 3 | SPARCstation 10 (single CPU) | Stable workstation |
| Step 4 | SPARCstation 10/20 (SMP) | Full multi-CPU workstation |
| Step 5 | SPARCserver 600MP | Server-class system |
