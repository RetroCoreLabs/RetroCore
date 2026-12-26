# Machines Emulatable with This PowerPC Core

This document lists machines that can be emulated with the `RetroCore.CPU.PowerPC` core once the port is complete.

**Source:** Cross-referenced with `powerpc_cpu_emulation_reference.md` (SheepShaver/Kheperix derivation), QEMU PPC docs, SheepShaver/DingusPPC/Dolphin architecture notes.

**Core capabilities (32-bit desktop PowerPC):**

- ISA level: Book I + partial Book II + AltiVec/VMX
- CPU class: PPC 601 through G4 (7450)
- Supported: Base PPC ISA, FPU, AltiVec
- Not supported: 64-bit extensions, Book E (embedded), SMP

---

## 1. Classic PowerPC Macintosh (Primary Target)

**Best fit.** ISA matches exactly. Maximum reuse of SheepShaver and QEMU knowledge.

### Machines by CPU

| CPU | Models | Notes |
|-----|--------|-------|
| **601** | Power Macintosh 6100/60, 6100/66, 7100/66, 7100/80, 8100/80, 8100/100, 8100/110; Power Mac 7200 (early) | Base PPC ISA. First Power Macs (March 1994). |
| **603/603e** | Power Mac 7200, 7500, 8500, 9500; Performa 5200, 5300, 6200, 6300 | Same ISA; microarchitectural differences only. |
| **604/604e** | Power Mac 7600, 8600, 9600; Power Mac G3 (beige) | Same ISA. |
| **750 (G3)** | Power Mac G3 (all), iMac G3, PowerBook G3 | No AltiVec. |
| **7400/7450 (G4)** | Power Mac G4 (Sawtooth, Gigabit Ethernet, Quicksilver, MDD); iMac G4; PowerBook G4 | AltiVec required. |

### Hardware to Implement

- Open Firmware (OF) or Mac ROM
- VIA/CUDA/PMU, PCI, IDE/SCSI
- Nubus (early) / PCI (later)

### References

- SheepShaver, QEMU ppc32, Mac-on-Linux

---

## 2. CHRP / PReP Systems (Generic PowerPC Platform)

**Architecturally clean target.** Standardized firmware, no Apple-specific ASICs.

### Machines

| Type | Examples | OS Support |
|------|----------|------------|
| **CHRP** | IBM RS/6000 (early PowerPC), Motorola PowerStack, generic CHRP systems | AIX (older), NetBSD, OpenBSD, Linux PPC |
| **PReP** | PowerPC Reference Platform boards | Open Firmware, Linux PPC |

### Advantages

- Open Firmware (IEEE 1275) as standard
- Simpler than Mac hardware
- Good for BSD/Linux PPC bring-up

---

## 3. Game Consoles (Selectively Viable)

### Viable

| Console | CPU | Notes |
|--------|-----|------|
| **Nintendo GameCube** | Gekko (IBM, ~750CXe-based) | 32-bit PPC G3, ISA 1.10. Paired-singles SIMD. Custom bus/DMA, not 64-bit. |
| **Nintendo Wii** | Broadway (IBM 750CL) | 32-bit PPC G3, backward compatible with Gekko. Paired-singles SIMD. |

Both are 32-bit desktop-class PowerPC. Main work is full SoC emulation (GPU, DSP, I/O), not CPU ISA.

### Not Viable (with this core)

| System | Reason |
|--------|--------|
| Xbox 360 | Custom SMP, VMX128 differences |
| PlayStation 3 (Cell) | Radically different architecture (SPE, PPE subset) |

---

## 4. Embedded / Networking (Limited)

Some older routers and telecom systems use 603-like cores.

| Type | Examples | Constraint |
|------|----------|------------|
| PowerQUICC | Some Freescale boards | Many use Book E (e500) → not compatible |
| Routers | Older Cisco, Juniper | Some 603-era; usually low emulation value |

---

## 5. Arcade / Niche

Some arcade boards used PowerPC 603/604 variants.

- Technically possible if ISA matches.
- Requires reverse-engineered hardware and custom ASIC behavior.
- Not recommended unless targeting a specific board with good docs.

---

## Out of Scope (Current Core)

| Category | Reason |
|----------|--------|
| **G5 (970)** | 64-bit extensions |
| **POWER4+** | 64-bit server ISA |
| **Book E (e200, e300, e500)** | Different MMU and exception model |
| **64-bit instructions** | LD, STD, RLDIC, etc. not implemented |
| **SMP / advanced coherency** | Core is single-threaded |

---

## CPU ↔ Machine Mapping Summary

| This Core Supports | Machines |
|--------------------|----------|
| PPC601 | Power Mac 6100, 7100, 8100; early clones |
| PPC603 | Power Mac 7200–9500 |
| PPC604 | Power Mac 7600, 8600, 9600 |
| G3 (750) | Power Mac G3, iMac G3, PowerBook G3; GameCube (Gekko), Wii (Broadway) |
| G4 (7400/7450) | Power Mac G4, iMac G4, PowerBook G4 |

---

## Implementation Difficulty Ranking (Easiest → Hardest)

Based on analysis of the PowerPC CPU emulation reference, QEMU docs, SheepShaver/DingusPPC architecture, and Dolphin’s GameCube/Wii work. **Easiest at top.**

| Rank | Machine / Platform | Why This Order |
|------|-------------------|----------------|
| **1** | **Bare-metal test harness** | CPU + RAM only. No OS, no devices. Used to validate the core (e.g. run PowerPC Testsuite). Not a real machine. |
| **2** | **Minimal PReP (40p-style)** | Standard Open Firmware (IEEE 1275). PCI bridge, IDE, serial, floppy. QEMU `qemu-system-ppc -M 40p` is a full example. Boot Linux/NetBSD PPC with a simple device tree. No proprietary ROM. |
| **3** | **CHRP (generic Open Firmware)** | Same concept as PReP. More complete board definition. Still open standards, no Mac ROM. Good for bring-up and debugging. |
| **4** | **Power Mac (601/603 era)** | Requires Mac ROM dump (tbxi, ROM mangler tooling exists). VIA, CUDA, Nubus/early PCI, IDE/SCSI. SheepShaver, QEMU mac99, DingusPPC give references. Many devices but well documented. |
| **5** | **Power Mac G3/G4** | Same as above. More PCI complexity, AltiVec-using software. Slightly more device work than early Macs. |
| **6** | **Nintendo GameCube** | CPU matches (Gekko = 750CXe-based 32-bit PPC). Hard part: Flipper GPU, DSP (programmable, game-specific ucode), ARAM, custom DMA. Dolphin-level effort for the rest of the SoC. |
| **7** | **Nintendo Wii** | Similar to GameCube. Broadway = 750CL. Hollywood GPU and more peripherals add complexity. |
| **8** | **Arcade boards** | Custom ASICs, poor public docs. Reverse engineering needed. Only feasible if you have a specific, well-documented target. |
| **9** | **Embedded / routers** | Often Book E (e500) and incompatible with this core. Older 603-like systems may work but have limited appeal and proprietary hardware. |

---

## Recommended Implementation Order (by ROI)

1. **Macintosh G3/G4 class** — best ROI, reuse SheepShaver, visible Mac OS boot.
2. **Generic Open Firmware machine** — clean design, easier debugging, NetBSD/Linux PPC.
3. **GameCube / Wii** — optional, if full SoC emulation is a goal.

---

## Key Insight

The core defines a **platform family**, not one specific machine. The real work for each machine is:

- MMU variant (603 vs 604 vs 750 vs 7400)
- Interrupt model
- Firmware (Open Firmware vs Mac ROM)
- Bus layout (PCI, Nubus, etc.)

The CPU core can be shared across all these targets.
