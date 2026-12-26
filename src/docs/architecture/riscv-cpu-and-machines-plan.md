# RISC-V CPU and machines — plan

**Date:** 2026-10-25
**Next:** faster desktop boot: the JIT's RISC-V steps J1 to J7b are done (2026-11-02; record in [riscv-jit-history.md](riscv-jit-history.md)), what is left on them is in [riscv-jit-plan.md](riscv-jit-plan.md), section 1; the `(screenshot: ...)` marks in the lab chapters (Ronny). Every operating system now passes its in-app test and its boot screen is in `Machines.RiscV/screenshots/` (2026-10-30). Debian 13 with XFCE reaches its desktop in both hosts, stock Debian logs root in, NuttX reaches NSH and upstream xv6 passes its gates, `usertests` included. All section 9 decisions were taken on 2026-10-29 (section 2). (Phase 0 leaves only the old `CPU.RV32I` folder, emptied 2026-11-04; it is removed by the first session that does not run from inside it.)

This is the one living plan for the RISC-V work. It holds outstanding work only;
finished items are deleted, not ticked. Decisions already taken are in section 2 and
are not re-opened here.

---

## 1. Where we are (verified 2026-10-29)

| Thing | State |
|---|---|
| `src\CPU\RetroCore.CPU.RiscV` | RV32I and RV64I with M, A, F, D, C, Zicsr, Zifencei, Zicntr (with `time` from a platform timer), Zihpm, Zba, Zbb, Zbs, Sstc; M-, S- and U-mode, Sv32 and Sv39; 0, 16 or 64 PMP entries, 0 to 29 writable mhpmcounters, 1 to 8 Sdtrig triggers, each set per hart. 1266 tests green. |
| `src\Machines\Generic\RetroCore.Machines.RiscV` | `RiscVVirt` on the QEMU virt map, with a device tree built from its parts; machines `riscv32-bare`, `riscv32-rtos`, `riscv64-xv6`, `riscv64-nuttx`, `riscv64-linux`, `riscv64-linux-screen` (the Linux kernel log on the virtio-gpu screen, the quick screen check: 13 minutes in the app), `riscv64-debian`, `riscv64-debian-desktop`; a core clock of 1 or 100 cycles per timer tick, and an idle skip in WFI. FreeRTOS prints QEMU's transcript with its timing; Linux 6.19 boots under OpenSBI v1.7 to a root shell; stock Debian 13 boots to its login prompt; Debian 13 with XFCE boots on the virtio-gpu screen, LightDM logs the user debian in and the desktop draws (2 h 7 m gate, 2026-10-29). Upstream xv6 (`e93dabe`, RV64GC with Sstc) boots to its shell, lists and writes files as on QEMU 11; NuttX 13.1.0 reaches NSH, runs commands and sleeps on time, in under a second. |
| `src\Chips\RetroCore.Chips.RiscV` | CLINT, PLIC, SiFive test device, Goldfish RTC. |
| `src\Chips\RetroCore.Chips.NationalSemi` | `Ns16550` (NS16450, NS16550A) with the receive character timeout. No transmit or receive pacing, no 8250 (both in `Nuget/BUGS.md`). |
| WSL bare-metal toolchain | `riscv64-unknown-elf-gcc` 10.2 and picolibc (Ubuntu packages, installed 2026-10-28). Builds the FreeRTOS demo and hello. |
| Legacy `Emulated.HW\RISC\CPU\RISC-V` | 12,672 lines of our old code: RVC fetch, RV32A, Sv32 MMU + TLB, SBI shim, 16550 UART, CLINT, PLIC, VirtIO block. Low trust (16-bit registers, big-endian bus). **Cross-check only, never ported.** |
| QEMU | A local QEMU source tree (v11.1.50, kept outside this repo); `qemu-system-riscv32/64` installed on Windows (11.0.50) and WSL. **Oracle and reading reference only. No code is ever taken from it.** |
| Toolchain | WSL `/opt/riscv`: `riscv32-` and `riscv64-unknown-linux-gnu-gcc`; `riscv64-unknown-elf-gcc` + picolibc (row above); `dtc` present. No Spike. OpenSBI v1.7 and Buildroot 2026.02.3 are built by `build-guests` (`-Only opensbi`, `-Only linux`). |
| Guests on the box | `xv6-riscv` (RV64, Sv39, no firmware) pinned at upstream commit `e93dabe` (2026-10-26) by `build-guests`; WSL `~/repos/xv6-riscv` is the older `f5b93ef`. Upstream programs its timer through Sstc (`stimecmp`) and builds with `-march=rv64gc`. |
| Reusable in Nuget | `IAddressTranslator` MMU plug-in (Sun, 68030, x86 use it). `IDisplayChip`, `ISerialPort`, `IStorageMountable`, `IMmuInspectable`, `MachineBuilder`, `PerfHarness`, `CpuBase` trace ring, `Chips.VirtIO` (virtio-mmio, blk, net, rng, input, gpu), `Common.SoftFloat` (f32, f64). |
| 16550 UART (searched 2026-10-26; built 2026-10-28 as `Ns16550`) | **There was no Nuget chip.** Found: legacy `Emulated.HW\RISC\CPU\RISC-V\RiscVUart.cs` (686 lines, claims full 16550A: FIFOs, IIR priorities, divisor, loopback; cites QEMU `serial.c`, so cross-check only); PC/AT's inline 8250 stub in `Machines.PCAT\src\PcAtMachineBase.cs` (lambdas, no receive, constant IIR/LSR); a planned, unbuilt `I8250` in `Chips.Intel` in the July ISA plan (since replaced by `isa-plugin-cards-design.md`). Decided 2026-10-26: one new chip, see section 5. |

---

## 2. Decisions taken (2026-10-25, Ronny)

| Decision | Choice |
|---|---|
| Name | `RetroCore.CPU.RiscV` and `...Machines.RiscV` **now**, same convention as every neighbour. Becomes `RetroCore.CPU.RiscV` in the repo move with all the others. |
| Width | **One core.** Registers are `ulong`; in RV32 mode every result is sign-extended to 32 bits, exactly like hardware with `misa.MXL = 1`. One decoder, one test suite. No second CPU class. |
| OS line | FreeRTOS → **xv6-riscv (RV64, Sv39)** → **Linux RV64 Sv39** on the QEMU `virt` memory map. |
| "RISC PC" | Linux **desktop** inside the RetroCore hosts (Avalonia + SDL): VirtIO GPU, keyboard, mouse, block, net. |
| Firmware | **Real OpenSBI** (`fw_jump`) built in WSL. No SBI in C#. xv6 needs no firmware, so it comes first. |
| Platform | QEMU `virt` memory map and device set, so the same kernel, DTB and firmware run in QEMU and here. QEMU is the oracle. |
| Legacy code | Spec first. Legacy file read **after** a piece is written, to catch missed cases and lift comments / test vectors that are still right. |
| Test images | Media root (`<OneDrive>\Documents\RetroCore\Machines\RiscV\...`), built by a checked-in WSL script from pinned tags. **Plus** a few small ELFs (hello, a handful of `riscv-tests`) committed in `tests\assets\` so the package tests run on a fresh clone. |
| F / D | After the Linux shell milestone. Everything before is built soft-float (`rv32imac` / `rv64imac`). |
| Extensions | **Granular.** Every extension is one flag; the dispatch table, `misa`, and the CSR set are all derived from the same flag set. Named levels (`RV32IMAC`, `RV64GC`) are presets, nothing more. |
| Design | Same high-level shape as the other Nuget CPUs: typed `Registers` / `Instructionset` / `Disassembler` fields, `[Register]` dual surface, `ref CpuState` static handlers, `CpuBase` trace, perf gate. |
| Decoder | **Option 2** (section 4): `[Opcode(Mask, Match, …)]` from the spec listing, tables derived once at construction, no reflection at run time. Decided 2026-10-25. |
| Machines | **One machine entry per scenario** (decided 2026-10-26), BBC Micro pattern: one shared `RiscVVirt` base, a small subclass per scenario with its own `[Machine]` id (e.g. `riscv32-bare`, `riscv32-rtos`, `riscv64-xv6`, `riscv64-linux`, `riscv64-desktop`). Each sets extensions, RAM, devices and firmware; no code is copied between them. |
| Second RTOS | **NuttX** (2026-10-29). Pinned matching NuttX and nuttx-apps releases, the existing WSL toolchain checked first, `rv-virt:nsh64` (or `nsh` on RV32), one hart, UART console. ISA, ABI, timer and semihosting needs checked before any code. The same ELF runs in QEMU and here. Accepted only with an interactive NSH prompt, commands that work, and a `sleep` that returns on time; a banner is not enough. |
| xv6 and the PLIC | (2026-10-29) First the exact xv6 commit and the UART/PLIC sequence, measured. Done: the pinned 2022 commit `f5b93ef` never reads IIR, so its UART line stays high and the spec PLIC re-requests at every complete; upstream `e93dabe` reads ISR in `uartintr`. A board gateway mode was allowed only if QEMU compatibility needs it, keeping the spec level mode and testing both. It does not: an edge gateway would still lose typed input under the old xv6, which runs on QEMU only because QEMU's 16550 model re-signals on register accesses. So the guest moved to upstream, and the PLIC stays the spec's level gateway. |
| medeleg bit 18 | **Read-only zero** while software-check exceptions do not exist (2026-10-29). The OpenSBI report test accepts that one documented difference; a CPU test pins the mask. The bit becomes writable when the exception does. |
| A/D bits | **Hardware update only** (2026-10-29), as built. |
| Core clock | Every 64-bit machine runs a 1 GHz core on the 10 MHz timer (2026-11-02; replaces the 2026-10-29 choice of 1 GHz for Debian only, which held the other 64-bit machines to 10 million instructions a second in the app). The 32-bit machines stay at 10 MHz. |
| Physical memory | RAM **capped at 2 GiB** (2026-10-29): `RiscVVirt.MaxRamBytes`, refused above it; Nuget/BUGS.md names the missing 64-bit bus. |
| RTC | An **`rtc-base` option** (2026-10-29): `host` or a UTC time, a `[MachineOption]` (flag, saved option, `machine.info` line). |
| Desktop | **Debian + XFCE** (2026-10-29). Debian files in the OneDrive media root. Login for the gates: the **systemd credential** `passwd.plaintext-password.root` on the kernel command line, which systemd-firstboot reads (2026-10-29, replaces the cloud-init seed disk named earlier; the image has no cloud-init). |
| Host screen check | A **`snapshot` machine option** so a host can boot the desktop disk without writing it, and a long Explicit host test that boots XFCE through the app and checks the frame (2026-10-29). |
| Long tests | OS boot gates are **`[Explicit]`** and run by name (2026-10-29); a plain `dotnet test` must be fast. |
| Test data | TestFloat vectors stay in OneDrive (2026-10-29). |
| Course | Its **own repository**, named **`riscv-course`** (2026-10-29). Learners use the **documented WSL toolchain**; the labs show **VS Code over DAP**. The browser (WASM) host is checked later. |
| Code rules | No duplicated code — one decode tree shared by execute, disassembler and debugger. Decoder is hot-path fast. Comments: short and concrete, no essays. No LINQ / foreach / closures on hot paths. |
| PMP, triggers, misaligned | **64 PMP entries**, four-byte grain. **One Sdtrig trigger** (mcontrol), checked next to the shared `CpuBase.CheckBreakpointAndHaltIfHit` debugger check, no second breakpoint system. **Misaligned loads and stores done in hardware.** Decided 2026-10-26. |

Spec versions pinned: **RISC-V ISA Manual release 20260120** (Volume I Unprivileged and
Volume II Privileged; docs.riscv.org names it the current stable release). Every
`///` reference cites the section of that release.

---

## 3. Known defects in the current CPU

B1–B10 fixed in Phase 0 (each has a test in `CpuRiscVDecodeTests` or
`CpuRiscVPrivilegeTests`). Still open:

- `Cycles` field on the state is unused; it gets a meaning when cycle timing is modelled.
- An SC succeeds after VirtIO DMA wrote the reserved bytes: only SC itself clears the
  reservation. The A-extension chapter (LR/SC) says the SC must fail when another device's write
  to those bytes can be observed between the LR and the SC. Found 2026-10-31 by reading the code;
  no test yet.

---|---|---|
| B1 | `mepc` holds the **next** PC for every synchronous trap except ECALL/EBREAK (PC is advanced before dispatch; only two handlers undo it). | `mepc` = address of the trapping instruction. |
| B2 | A fetch fault enters the trap and then still executes the returned `0` word, causing a second trap that overwrites `mcause`/`mepc`/`MPP`. | A faulting fetch executes nothing. |
| B3 | A faulting load still writes `0` to `rd`. | `rd` unchanged on a trap. |
| B5 | Unimplemented CSRs read 0 and swallow writes; writes to read-only CSRs are swallowed. | Illegal instruction. |
| B6 | No CSR field is limited to legal values (`MPP = 1/2`, odd `mepc`, software-writable `MTIP/MEIP`, writable `misa`). | WARL fields. |
| B7 | `cycle`, `instret`, `time`, `mcycle`, `minstret` never count. | Zicntr. |
| B8 | Interrupts only taken when `mstatus.MIE = 1`, also in U-mode. | M-mode interrupts are always enabled when running in a lower privilege. |
| B9 | `misa` has no `U` bit, but MRET can enter U-mode. | `misa.U` set when U-mode exists. |
| B10 | No privilege check on CSR access, no `mret` check: U-mode can write `mtvec`, set `MPP = 3`, `mret` → M-mode. | CSR privilege = address bits [9:8]; `mret` in U-mode is illegal. |

Also: `InTrap` and `Cycles` fields unused; WFI is a no-op so an idle guest burns a host
core; fault paths build an interpolated log string on every fault.

---

## 4. Decoder — the options (Option 2 chosen 2026-10-25; 1 and 3 kept for the record)

Requirements: one decode tree for execute + disassembler + debugger; easy to read for
every extension; granular enable; very fast on the hot path; no duplicated handlers.

How the other Nuget CPUs do it:

| Pattern | Used by | Definition | Hot path | Disassembler |
|---|---|---|---|---|
| **A. Instruction objects** | 6809, Z80, 8080 | `new Z80Instruction(opcode, "LD A,n", LD_A_n, cycles, len)` rows in `*Instructionset.Init.cs` | `table[opcode].Execute()` — parameterless delegate, object deref, state via fields | Reads `OpCodeName` + operand kind from the same object |
| **B. `[Opcode]` attribute + reflection-built table** | SPARC, PowerPC | `[Opcode(Op=2, Op3=0x00, Mnemonic="ADD", Format=…)] static void OpAdd(ref CpuState, uint ir)` | `Primary[op]` → `Format3[op3]` → `handler(ref cpu, ir)` | `InstructionFormatter` keyed on the same attribute's `Mnemonic` + `Format` |
| **C. Templates + source generator + 64K table** | MC68K | `*.template.cs` with `[Opcode(Mask, Match, Mnemonic, Cpu, SourceEA)]`; Roslyn generator expands variants, fills a 65,536-entry table at compile time | `table[opcode16](ref cpu, opcode)` — one load, one call | From the same table's mnemonic + `InstructionFormatter` |

Why MC68K needs C: a 16-bit opcode where size × direction × addressing mode multiply
one instruction into dozens of specialised handlers, and `ValidEA` must filter illegal
combinations. RISC-V has none of that: a 32-bit word with fixed fields, register numbers
read at run time, no addressing modes. A 4G table is impossible, so the 68K's main gain
(one flat table) does not transfer; the generator machinery would remain without the
payoff.

Why A does not fit: parameterless `Execute()` delegates on objects fit 8-bit CPUs with
a register class; our state is a `ref struct` and every other RISC CPU here passes it.
Also `InstructionBase.OpCode` is a byte-sized concept.

### Option 1 — SPARC/PowerPC style, hand-shaped tables (B as-is)

`[Opcode(Opcode=0x33, Funct3=0, Funct7=0, Mnemonic="add", Ext=IsaExtensions.I, Format=R)]`
on each handler. A builder fills `L1[opcode]` and per-opcode `funct3`/`funct7` tables.

- Read: one attribute + one short method per instruction. Good.
- Speed: 2–3 array loads + call. Good.
- Extensions: each new opcode family (A's `funct5`+`aq/rl`, F's `fmt`/`rm`/`rs2`-as-opcode,
  SYSTEM's `imm12`, V's `funct6`/`vm`) needs a **new hand-written sub-dispatcher** in the
  builder. This is the part Ronny does not like about today's code, moved one level up.
- Duplication: none if the disassembler reads the same tables.

### Option 2 — Mask/Match attributes + builder that derives the table shape (B + the 68K's Mask/Match idea, no generator) — **recommended**

Each handler carries the bit pattern **exactly as the spec's opcode listing prints it**:

```csharp
// ADD  0000000 rs2 rs1 000 rd 0110011          (Vol I, RV32I listing)
[Opcode(Mask = 0xFE00707F, Match = 0x00000033, Mnemonic = "add", Ext = IsaExtensions.I, Format = Fmt.R)]
internal static void OpADD(ref CpuState cpu, uint ir)
{
    RegisterAccess.WriteX(ref cpu, Rd(ir), RegisterAccess.ReadX(ref cpu, Rs1(ir)) + RegisterAccess.ReadX(ref cpu, Rs2(ir)));
}

// ADDIW 000000000000 rs1 000 rd 0011011  RV64 only
[Opcode(Mask = 0x0000707F, Match = 0x0000001B, Mnemonic = "addiw", Ext = IsaExtensions.I, Format = Fmt.I, Xlen = Xlen.Rv64)]
```

At construction the builder gets the enabled flag set and:
1. keeps the rows whose `Ext` and `Xlen` are enabled (disabled → the illegal handler, so
   gating costs **zero** at run time);
2. indexes level 1 on `ir[6:2] | funct3` (10 bits, 1,024 slots);
3. for each slot, looks at which further bits the rows' masks need and builds **one**
   secondary table keyed on exactly those bits (funct7 for OP; `imm12` for SYSTEM;
   `funct5` for AMO; `funct7|rs2` for FP converts). Rows that leave `aq/rl` or `rm`
   unmasked simply fill every matching slot;
4. detects overlapping patterns and throws at construction — a wrong Mask/Match can never
   reach the hot path silently.

Hot path:
```csharp
ref Entry e = ref L1[((ir >> 2) & 0x1F) << 3 | (ir >> 12) & 7];
if (e.Sub != null) e = ref e.Sub[(ir >> e.Shift) & e.SubMask];
e.Exec(ref cpu, ir);
```
Two loads and one predictable branch in the worst case. Reflection runs once per CPU
instance, in milliseconds, and **never during execution** (retrocore-csharp §9: table
built at startup, every slot pre-filled with `OpILLEGAL`, named `OpHandler` delegate,
static handlers only; §28: extension gating at registration, never per instruction).
`delegate*` function pointers only if a benchmark proves a gain over the delegate. (If start-up time ever matters, a source generator can emit the
same tables; the attribute surface does not change.)

- Read: the author copies two hex numbers from the spec table and writes the body.
  **Never touches the decoder**, for any extension.
- Disassembler: generic formatter per `Fmt` (R, I, S, B, U, J, CSR, CSRI, AMO, FP-R, …)
  reading `Mnemonic` from the same entry. No per-instruction disassembly code.
- Compressed (C): a 16-bit table built the same way (`Mask/Match` on 16 bits, quadrant +
  funct3 as L1). Each C row's handler **expands to the 32-bit encoding** the spec defines
  and calls the main table — zero duplicated handler bodies, exactly what hardware does.
  The disassembler shows `c.addi` from the 16-bit entry.
- Debugger / trace: `Decode(ir)` returns the `Entry` + fields; same tables.

### Option 3 — Option 2 plus a Roslyn source generator (the full 68K machinery)

Same attributes, but the tables are emitted at compile time and the XLEN-32/64 and
C-expansion variants can be specialised per handler.

- Gains: no start-up reflection; a few per-variant branches removed.
- Costs: a generator project, generated code to debug, every extension flag combination
  needs its own generated table (or a runtime filter anyway, which gives back the gain).
  Our granular-extension requirement fights this design.

### Recommendation

**Option 2.** It is the house `[Opcode]` pattern (SPARC, PowerPC) with the one 68K idea
that fits (Mask/Match straight from the spec), and it is the only option where adding
an extension never changes decoder code. Option 3 can be added later behind the same
attributes if a measured start-up cost demands it.

---

## 5. Target shape (packages after Phase 0)

| Package | Content | New? |
|---|---|---|
| `CPU.RiscV` | Core, `[Opcode]` tables, CSR file with per-CSR rules, traps, PMP, Sv32/Sv39 built in (`PageTranslation`; not an `IAddressTranslator`, which carries 32-bit addresses only), disassembler, tracer | rename |
| `Machines.RiscV` | `RiscVVirt` base on the QEMU `virt` map, plus one `[Machine]` subclass per scenario: bare, rtos, xv6, linux, desktop (section 2) | rename |
| `Chips.RiscV` | CLINT (ACLINT `mtimer` + `mswi` layout), PLIC | landed |
| `Chips.NationalSemi` | `Ns16550` UART, one chip with 8250 / 16450 / 16550A variants (decided 2026-10-26). The RISC-V machine uses 16550A; the ISA serial card (`isa-plugin-cards-design.md`) and PC/AT use the same chip, never a second copy. Legacy `RiscVUart.cs` is a cross-check only | landed: 16450 and 16550A; 8250 open (BUGS.md) |
| `Chips.RiscV` | QEMU `virt` "test"/syscon device (power off, reboot) at `0x0010_0000` | landed |
| test fixture | HTIF `tohost` watch for `riscv-tests` results — a watched address, not a chip | Phase 0 |
| `Chips.VirtIO` | MMIO transport (virtio v1, legacy off), `blk`, `net`, `gpu`, `input`, `rng` | new |
| `Chips.Google` or `Chips.RiscV` | Goldfish RTC (what `virt` exposes) | new |
| `Common` (`ElfReader`) | ELF32/ELF64 reader with bounds checks and the symbol table; the caller zero-fills BSS. Was planned as a new `Common.Elf`, but `Common` already had an ELF reader (used by Sun-4m), so it was extended instead of copied | landed |
| `Common.SoftFloat` | IEEE 754 f16/f32/f64 with rounding modes, 5 flags, RISC-V canonical NaN. Reusable by 68881, SPARC FPU, PowerPC FPU — one softfloat, never three | new (Phase 5) |
| `src\eng\scripts\riscv\` | `build-guests.ps1` (Windows entry: finds the media root) → `build-guests.sh` (WSL). Today: riscv-tests at commit `3df703cd52d5`, 344 `-p` ELFs plus 148 `-v` ELFs (ui, um, ua, uc; built with the bare-metal GCC and picolibc headers), and the FreeRTOS demo. Later: FreeRTOS demo, xv6, OpenSBI, Buildroot, DTB via `dtc`. Moves to `eng\` in the repo split | landed |

---

## 6. Phases — each ends in something you can see

Gates are tests that run in `dotnet test`. A gate that needs a media-root image fails with
a clear "image missing — run eng/riscv/build-guests.sh" message; it never skips.

Every phase also has a **docs gate** (section 10): the lab chapters and extension pages
mapped to that phase are written from the working code, and matrix cells move to ✔ only
when a test proves them. A phase is not done until its docs gate is.

### Phase 0 — Trustworthy RV32 baseline (rename, decoder, defects, official tests)

Deliverables
- Delete the empty old `RetroCore.CPU.RV32I` folder (a shell held it open).
  Ronny deletes it by hand after the session that has it open ends (2026-10-29).

**Win:** every official `rv32ui/um/mi` test passes; the decoder is the one you will
live with.

### Phase 1 — Granular extensions, RV64, compressed

**Win:** one CPU passes the official tests as RV32IMC **and** RV64IMC, extensions
switchable one flag at a time.

### Phase 2 — Machine, UART, timer, first RTOS

Deliverables
- Both hosts (SDL CLI + Avalonia) show the UART console: the machines are referenced by
  both and found by the catalogue scanner (tested); seeing the console on screen is for
  Ronny to check.

**Win:** an RTOS with a shell running in the RetroCore UI.

### Phase 3 — Virtual memory: xv6

Deliverables: none left. `usertests` prints ALL TESTS PASSED on upstream xv6
(`RiscVXv6Tests.Xv6_UserTests_AllPass`, 47 m 35 s from a Release build on 2026-10-29; QEMU 11
takes 353 s).

**Win:** first OS with paging and a disk, in seconds, oracle-checked against QEMU.

### Phase 4 — OpenSBI + Linux shell

Deliverables: none left.

**Win:** Linux shell on the UART inside RetroCore.

### Phase 5 — Floating point and stock kernels

Deliverables: none left. `Common.SoftFloat` has f16, f32 and f64: 503 TestFloat vector files,
99,999,488 vectors, all pass (2026-10-29; `build-guests.ps1 -Only testfloat` makes them).
The Zfh instructions on the CPU are not planned yet.

**Win:** real distro kernels and userspaces run unmodified.

### Phase 6 — The RISC PC

Deliverables: none left. The Avalonia app draws the XFCE desktop with its wallpaper and the
guest's pointer (the Explicit in-app test `TheDesktopMachine_DrawsXfce_ThroughTheHost`, 29 m 24 s
from a Release build on 2026-10-30; the black square around the pointer was virtio-gpu reading
the cursor's alpha byte as opaque, fixed in `802ff842e`). QEMU 11 boots the same disk to
xfdesktop in 59.6 s with one hart and 39.7 s with four (2026-10-30). The SDL host draws it too: started with
`--machine riscv64-debian-desktop`, its window screenshot holds the whole desktop, 54,777 lit
pixels, the same count as the guest screen (2026-10-29). The SDL host first showed only the
middle of the screen; that was the host, fixed in `39fde6485`.

**Win:** a RISC-V Linux desktop window in the Avalonia and SDL hosts.

### Phase 7 — Parked until the above is stable

Multi-hart (IPIs, reservations, ordering), V, H, RVA23 compliance matrix. Not planned in
detail on purpose. (The riscv-arch-test passes, 918 of 918, 2026-10-30; see the
Machines.RiscV README.)

Faster desktop boot (in progress, 2026-10-30): QEMU boots the same disk to xfdesktop in one
minute. `RiscVBootSpeedTests` (first 2 billion instructions) went from 21.8 to about 69 million
instructions per second: PMP answers kept per page, 16/32-bit bus accesses in one step, the
fetch page kept, handlers called through function pointers, RAM reached straight in its array
while the bus allows it. The in-app desktop test went from 29 m 24 s to 20 m 59 s, and then to
12 m 6 s (first full frame at 7 m 6 s, was 16 m 19 s) after two host fixes: the engine capped
every machine at 2 million cycles per 60 Hz frame (120 MHz), which held the 1 GHz machine to an
eighth of its clock whenever the guest waited in WFI; and the app's DAP session listened to
every bus access with no watchpoint set, which closed the direct RAM window. On 2026-10-31
SFENCE.VMA with an address stopped emptying the whole translation cache, and the hart runs
decoded runs of instructions (`CpuRiscV.ExecuteBlock`): `RiscVBootSpeedTests` 95.4 million
instructions per second, the in-app desktop test 10 m 16 s with the first full frame at 5 m 15 s,
about 5.3 times QEMU's 59.6 s. The profile before the runs was 80-92% the interpreter itself.
The JIT is planned in [riscv-jit-plan.md](riscv-jit-plan.md). Its step J3 is done (2026-10-31):
the `RetroCore.CPU.Jit` package (code pages, block cache, Iced), `CpuRiscV.JitEnabled` and
`JitThreshold`, and the machine option `jit`, with every block empty. With the JIT on at threshold
1, all 918 arch tests, xv6 boot, disk and `usertests`, and the five Linux gates pass; the CPU
suite passes (1,322). `RiscVBootSpeedTests`, Release, two runs each, alternating: 113.7 and 115.9
million instructions per second with the JIT off, 104.5 and 107.0 with it on at threshold 1,000
(11,110 blocks, 298 million calls to empty blocks, about 5 ns a call). The in-app desktop test was
not run with the JIT on.
Step J4 is done (2026-10-31): RV64I and M, their C forms, branches and jumps are translated
(`CpuRiscV.JitTranslate.cs`, guest registers in memory, exact step counting, a byte copy per block),
with a new machine option `entropy` so two machines can run the same guest identically, and
`RiscVJitLockstepTests`, which runs the JIT off and on side by side. Lockstep with the JIT on at
threshold 1: xv6 boot, 600 million instructions (6.5 million in generated code), and the first 2
billion desktop-boot instructions (387 million in generated code, 1.97 million blocks made), the
same on both after every 10,000 instructions. With the JIT on, all 918 arch tests pass, and the
CPU suite passes (1,392). The boot was not timed: integer code alone gives blocks of 2.8
instructions on average (riscv-jit-history.md, section 1), so J5 (loads and stores) comes first.
Step J5 is done (2026-10-31): integer loads and stores run in generated code, straight in the RAM
array through two inline page tables filled by the hart's own load and store paths. Lockstep at
threshold 1: xv6 boot (429 million of 600 million instructions in generated code) and the first 2
billion desktop-boot instructions (1.90 billion in generated code), the same on both. With the JIT
on, all 918 arch tests pass; CPU suite 1,408. `RiscVBootSpeedTests`, Release, two runs each: 109.2
and 118.4 million instructions per second with the JIT off, 237.3 and 209.3 with it on, 1.8 to 2.2
times as fast. The five Linux gates and xv6 boot, disk and `usertests` pass with the JIT on;
`usertests` took 7 m 8 s (16 m with the JIT off, 31 October). The in-app desktop test was not run
with the JIT on.
J6, first part (2026-11-01): measuring the JIT-on boot found two costs outside the generated code.
The first instruction after every jump into another page took the single-step path (31.6 million
of 135 million `ExecuteBlock` calls); `ExecuteBlock` now sets the fetch page from the translation
cache itself, as the next fetch would. And the JIT's direct-mapped block cache kept pushing hot
blocks out; it has 65,536 slots now (was 16,384). `RiscVBootSpeedTests`, JIT on, three runs each
alternating on the same machine: 206.1, 213.0 and 216.4 million instructions per second before,
246.8, 257.1 and 252.0 after. All 918 arch tests pass with the JIT off and on; lockstep xv6 and
desktop the same on both; CPU suite 1,408, machine suite 121; xv6 boot, disk and `usertests` and
the five Linux gates pass with the JIT off and on. `usertests` took 4 m 33 s with the JIT on (7 m 8
s after J5) and 13 m 42 s with it off. Then `ExecuteBlock` runs block after block while budget is
left instead of returning to the run loop for each one: 263.6, 279.5 and 283.4 million
instructions per second before, 293.2, 290.7 and 293.3 after (JIT on, alternating, a quieter
machine than the runs above). All 918 arch tests, lockstep (1.93 billion of the 2 billion desktop
instructions in generated code), xv6 and the five Linux gates pass with the JIT on; `usertests` 3 m
29 s. The Linux image from reset to its login prompt (`LinuxBoot_ToTheLoginPrompt_Speed`, about 2
billion instructions, default threshold, two runs each): 19.8 and 19.5 s with the JIT off, 9.3 and
9.3 s with it on, 1.82 billion of the instructions in generated code. (The Linux gates run the JIT
at threshold 1, a block at the first entry of every start; there making the blocks costs more than
they save, about 3 minutes per boot.) The in-app desktop test was not run with the JIT on.
Then the calls to generated code that ran nothing (8.1 million of 84 million): generated code now
makes a misaligned access inside one page itself, a block whose first segment does not fit the
budget is not called, and the hart writes a misaligned store's bytes straight in the RAM array
(before, through the bus, so the pages the kernel's copy loop fills never entered the JIT's store
table). JIT on, three runs each: 290-292 million instructions per second before the three, 334-346
after; JIT off 131-133 before the last one, 134-135 after. Next: the rest of J6
(riscv-jit-history.md, section 5).

---

## 7. Softfloat — answer to "is there an existing library?"

What I found (web search 2026-10-25):

- **Berkeley SoftFloat-3e** (John Hauser, C, BSD-3): the reference. Spike uses it. All
  five flags, all rounding modes, f16–f128. Not QEMU code (QEMU's `fpu/softfloat.c` is a
  separate descendant of SoftFloat-2; we do not touch it).
- **C#:** no port with rounding modes + flags found. `CodesInChaos/SoftFloat` is f32 only
  and documented as "within one step of correct" — useless for us.
  `NethermindEth/dotnet-riscv` "softfloat" is a .NET-runtime fork feature, not a library.
- **FloppyFloat** (C++): host FPU plus corrections. It is the "host type is not the
  machine type" pattern RULE #0c bans; not considered.

Options: (a) translate SoftFloat-3e to C# as `Common.SoftFloat` and prove it with
TestFloat vectors — recommended; (b) P/Invoke the C library — breaks the pure-managed
chip rule and the WASM host; (c) write from IEEE 754 alone — slower and no reference
vectors. Section 6 Phase 5 assumes (a).

---

## 8. Working rules for this plan

- C# follows the `retrocore-csharp` skill. Points that change the current RV32I code:
  - handlers named `Op` + mnemonic in upper case (`OpADD`, `OpCSRRW`, `OpC_ADDI`);
  - block-scoped namespaces (the current files are file-scoped — converted in the rename commit);
  - x registers as contiguous `ulong X0..X31` fields read with `Unsafe.Add`, x0 kept 0 by
    never writing it — no `fixed` + branch per read;
  - f registers as `ulong F0..F31` for bit-exact NaN-boxing;
  - traps are **not** C# exceptions: a page fault is a normal event under Linux and a
    throw per fault is far too slow. Handlers set the trap and return; `ExecuteOne`
    checks one `TrapPending` field.
- `///` comments follow the `csharp-xml-comments` skill: every tag on its own line, no
  `<list>`/`<item>`, no entity escapes, `<paramref>` for parameter names, spec section in
  one short `<remarks>` line. The current RV32I files break it (225 one-line `<summary>`,
  5 one-line `<param>`/`<returns>`, 3 `<list>` blocks, 1 `&lt;&lt;` in `FieldExtract.cs`).
  Phase 0 rewrites those files anyway, so they are converted there — no separate sweep.
  Text is kept; only the layout changes.
- One decoder tree. If a second place needs to know what an encoding is, it reads the
  table. Adding a per-instruction `case` anywhere outside the table is a defect.
- Spec first, with the section cited in a one-line `///`. Legacy file read afterwards.
  QEMU source read for *behaviour questions only*, never copied, never paraphrased.
- Comments: one line that says the non-obvious thing. No paragraphs.
- Every runtime option = CLI flag + ini key + `--help` line, same commit.
- Perf: the perf gate runs in every phase; a phase that makes the ADDI loop slower
  than the previous phase's number explains why in its commit or fixes it.
- Images: media root + `eng\riscv\build-guests.sh`; small ELFs in `tests\assets\`.
- Processes: `-nodeReuse:false`, kill own workers by PID.
- `sync-port-status.ps1` after every machine-package change.

---

## 9. Open questions (queued; asked when the phase starts)

None open. (On 2026-10-30 the desktop disk had been booted writable by an unknown run and had
lost its first-boot state, so the root login was refused; it was rebuilt and
`RiscVDebianDesktopTests` passed on it in 31 m 22 s without writing it.)

The browser question was answered on 2026-10-29: the Release (AOT) build of the
browser host runs the bare-metal labs. Lab 0's breakpoint, three steps and `cpu.reg` give
the chapter's values, and lab 4 prints `123` on the screen (checked in a headless browser).
An ELF dropped on the page loads, the CLI has the debugger commands, and a machine without a
screen shows its serial console. The Debug build is too slow: one 10 MHz slice took 2.5 s
and the engine stopped the machine. Not checked in the browser: the labs that need a
media-root image (chapter 5 and later), since the browser only has its bundled files.

---

## 10. Documentation and training

Kept **in this plan** (one living plan); the course itself lives in its own repository,
[riscv-course](https://github.com/RetroCoreLabs/riscv-course), published at
<https://retrocorelabs.github.io/riscv-course/> (moved there 2026-10-30). The developer how-to
pages stay here, in `src\docs\riscv\howto\`.

**Audience:** outside learners — students and retro-computing people. **Focus:** learn
RISC-V by running and debugging it in RetroCore, with light pointers into the emulator code.

**Three parts:**

1. **Labs** — one chapter per topic, written after its phase gate passes. Same five steps
   every time: concept (plain words, one picture) → run (committed ELF, one command) →
   debug (guided DAP session: breakpoint, step, ABI-named registers, CSRs, memory, UART) →
   try (change one line, predict, check; a unit test confirms) → under the hood (one link
   to the handler, e.g. `OpECALL`; no code walk-through).
2. **Extensions guide** — one page per extension: what it adds, why it exists, what it is
   used for, key instructions with one example each, who needs it (matrix row), and in
   RetroCore (flag name + a lab that runs the same program with it on and off).
3. **Support matrix** — extensions × OS and chips × OS, kept in **one** file
   (`docs/support-matrix.md` in riscv-course). The plan, the course and the CPU README read from it; nothing is
   copied. A cell moves to ✔ only when a test proves it.

**Lab outline and the phase that unlocks each:**

| Ch | Topic | Lab | Phase |
|---|---|---|---|
| 0 | Registers, formats, encoding | step `add`/`addi`, read the decoded fields | 0 |
| 1 | Loads, stores, branches, calls, ABI | follow a C call frame by frame | 0 |
| 2 | CSRs, M-mode, traps, `ecall`/`mret` | watch `mepc`/`mcause`/`mtvec` on an illegal instruction | 0 |
| 3 | M and C, RV32 vs RV64 | same program as RV32/RV64, compressed or not | 1 |
| 4 | Timers, interrupts, the UART | a CLINT tick firing; the UART at `0x1000_0000` | 2 |
| 5 | RTOS context switch | step FreeRTOS switching tasks | 2 |
| 6 | U/S/M privilege, delegation, `sret` | trap from user into kernel | 3 |
| 7 | Sv39 paging, page faults, TLB | walk a page table by hand vs the MMU view | 3 |
| 8 | PLIC, VirtIO disk | one disk read from request to interrupt | 3 |
| 9 | OpenSBI, device tree, Linux entry | reset to the kernel's first instruction | 4 |
| 10 | Floating point | `fcsr` flags and rounding in the debugger | 5 |

**Debugger requirements the labs create** (part of the phase that needs them):
- UART console in both hosts (Phase 2).

**Developer how-to pages** (separate from the course, short): add an instruction, add an
extension, add a chip, add a machine variant. One page each, written when the thing first
lands.

**Rules:** written after the gate, from the real code; plain words (RULE #1); no drive
letters (`eng/check-docs.py`); licences named per page (spec, `riscv-tests`, SoftFloat);
no QEMU text or code, ever. Boot screens are the exception to hand-taken pictures: the
in-app tests (`RiscVOsInTheHostTests`, and the desktop test) write each checked picture to
`Machines.RiscV/screenshots/`, which the package README shows (Ronny, 2026-10-29). The
`(screenshot: ...)` marks in the lab chapters are still for Ronny to take.
