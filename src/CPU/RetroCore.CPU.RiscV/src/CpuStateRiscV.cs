//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.CPU.Base;
using RetroCore.SystemBus;

namespace RetroCore.CPU.RiscV
{
    /// <summary>
    /// Mutable RISC-V hart state. Public fields, accessed by ref from the dispatch loop and
    /// every instruction handler.
    /// </summary>
    /// <remarks>
    /// <para><b>Cache locality.</b></para>
    /// Hot fields (x registers, PC, IR, PrivMode, stopMode) come first so the per-instruction
    /// working set sits in as few cache lines as possible.
    /// <para><b>Heap references.</b></para>
    /// No properties on the hot path. No heap references other than <see cref="Bus"/>,
    /// <see cref="Translator"/>, <see cref="PhysicalBus"/> and <see cref="Csrs"/> (documented
    /// exceptions; the SPARC port has the same pattern).
    /// <para><b>x0 enforcement.</b></para>
    /// The struct does not enforce x0 == 0. Writes to x0 are allowed and
    /// <see cref="CpuRiscV.ExecuteOne"/> zeroes <see cref="X0"/> after every instruction, so
    /// reads never need a branch (see <see cref="RegisterAccess"/>).
    /// <para><b>Option E plug-in.</b></para>
    /// Translator and PhysicalBus are declared from day 1, and the RISC-V machines leave
    /// <c>Translator == null</c>. Sv32 and Sv39 paging is built into the CPU
    /// (<see cref="PageTranslation"/>) and runs before any translator. The side channel for
    /// <see cref="RetroCore.Abstractions.Cpu.IAddressTranslator.Translate"/> is the
    /// current privilege mode (0 = U, 1 = S, 3 = M).
    /// </remarks>
    public struct CpuStateRiscV
    {
        // ── Integer register file ──────────────────────────────────
        // x0..x31, contiguous so RegisterAccess indexes them with Unsafe.Add.
        // 64 bits wide; in RV32 each value is kept sign-extended from bit 31.
        /// <summary>
        /// Integer registers x0 to x31. x0 reads as zero (see the remarks on the struct).
        /// </summary>
        public ulong X0, X1, X2, X3, X4, X5, X6, X7,
                     X8, X9, X10, X11, X12, X13, X14, X15,
                     X16, X17, X18, X19, X20, X21, X22, X23,
                     X24, X25, X26, X27, X28, X29, X30, X31;

        // ── Program counter ─────────────────────────────────────────
        /// <summary>
        /// Program counter. In RV32 it holds a 32-bit address, zero-extended.
        /// </summary>
        public ulong PC;

        /// <summary>
        /// Address of the instruction now running. ExecuteOne advances PC by its length (2 or 4)
        /// before the handler runs; branches, JAL and AUIPC work from this address instead.
        /// </summary>
        public ulong InstrPc;

        // ── Privilege mode ──────────────────────────────────────────
        /// <summary>
        /// Current privilege mode: 0 = User, 1 = Supervisor, 3 = Machine. Side channel for IAddressTranslator.
        /// </summary>
        public byte PrivMode;

        // ── Cycle counting ──────────────────────────────────────────
        /// <summary>
        /// Cycles remaining on the current instruction (kept for parity with other CPUs; fixed 1 cycle per instruction today).
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Monotonic retired-instruction counter since last reset.
        /// </summary>
        public long TotalInstructionsExecuted;

        // ── Halt / wait state ──────────────────────────────────────
        /// <summary>
        /// CPU-wide stop/halt latch.
        /// </summary>
        public StopMode stopMode;

        // ── Pending trap (traps are not C# exceptions) ──────────────
        /// <summary>
        /// Non-zero when the current instruction raised an exception; ExecuteOne enters it.
        /// </summary>
        /// <remarks>
        /// Replaces the unused InTrap guard: without the Smdbltrp extension RISC-V has no
        /// double-fault state, a trap inside a handler simply traps again.
        /// </remarks>
        public byte TrapPending;

        /// <summary>
        /// Set by <see cref="CpuRiscV.SignalNoMemory"/> when the bus found nothing at an address
        /// the hart was accessing. The hart clears it before each of its own bus accesses and
        /// checks it after, so a miss by anything else on the bus (a DMA device, a debugger
        /// read) is never taken for the hart's.
        /// </summary>
        public byte NoMemory;

        /// <summary>
        /// Set by every load, store and fetch that is not to RAM. <see cref="CpuRiscV.RunAhead"/> clears it
        /// before a run and ends the run after an instruction that set it, since a device reached that way
        /// may have changed something the run depends on (an interrupt line, a reset, power).
        /// </summary>
        public byte LeftRam;

        /// <summary>
        /// The first address of the machine's RAM, where no access reaches a device. See <see cref="CpuRiscV.SetRam"/>.
        /// </summary>
        public uint RamStart;

        /// <summary>
        /// The size of that RAM in bytes; 0 when the hart knows of none, or while its data is watched.
        /// </summary>
        public uint RamLength;

        /// <summary>
        /// The machine's answer to "is anything mapped at this physical address", or null when
        /// everything is taken to answer. See <see cref="CpuRiscV.MemoryAt"/>.
        /// </summary>
        public PhysicalMemoryQuery? MemoryAt;

        /// <summary>
        /// The RAM array generated code works in, or null. The hart itself never uses it: its fetches, loads and
        /// stores call the bus. See <see cref="CpuRiscV.DirectRam"/>.
        /// </summary>
        public DirectMemoryWindow? DirectRam;

        /// <summary>
        /// The JIT's inline page tables while the JIT is on, else null. The load and store paths
        /// fill them after an access straight in the RAM array (see <see cref="JitMemoryTables"/>).
        /// </summary>
        internal JitMemoryTables? JitMemory;

        /// <summary>
        /// The host address of the RAM array's first byte while a generated block runs (the array
        /// is pinned for the call); generated loads and stores add a page's RAM offset to it.
        /// </summary>
        public nint JitRamBase;

        /// <summary>
        /// The host address of the first byte of the 4 KiB guest page a generated block was
        /// entered in, while it runs and that page lies wholly in the RAM array; else 0. A block
        /// another block jumps into in the same page compares its guest bytes there
        /// (RetroCore.NativeCode.X64Block.ChainEntry).
        /// </summary>
        public nint JitPage;

        /// <summary>
        /// The guest physical address of the RAM array's first byte while a generated block runs;
        /// generated LR and SC add a page's RAM offset to it to get the physical address the
        /// reservation is kept by (<see cref="ReservationAddress"/>).
        /// </summary>
        public ulong JitRamStart;

        /// <summary>
        /// The count of jumps generated code made from one block into another in the same call.
        /// </summary>
        public long JitChains;

        /// <summary>
        /// The host address of mstatus (CSRFile.MstatusAddress) while a generated block runs; the
        /// translated sstatus instructions read and write it there.
        /// </summary>
        public nint JitStatus;

        /// <summary>
        /// Set to 1 by generated code that left after an sstatus write which turned SIE on or
        /// changed a bit of the block's mode word: the hart's loop between blocks then stops, so
        /// RunAhead looks at the interrupts and the mode again before the next instruction.
        /// The loop clears it.
        /// </summary>
        public byte JitRecheck;

        /// <summary>
        /// Where in the code pages the exit generated code last left through stores itself, for
        /// the CPU to write a direct jump over (X64Block.UseExitSites): the site's offset from the
        /// pages' first byte, or 0 when the block left through any other exit. The CPU sets it to
        /// 0 before each call.
        /// </summary>
        public int JitExitSite;

        /// <summary>
        /// How many instructions generated code noted for the debugger's list of the last ones and then did not run,
        /// because it left in the middle of a segment. The CPU sets it to 0 before each call.
        /// </summary>
        public int JitNotRun;

        /// <summary>
        /// Not 0 while generated code must not run: the CPU is stopped for the debugger, somebody
        /// watches its instructions, its data or the bus, or a debugger client has come or gone and the code has to be
        /// made anew. Any thread may set it. Generated code
        /// reads it where one block goes on into another and at the start of each loop in a block,
        /// and leaves; the hart reads it before each call.
        /// </summary>
        public byte JitStop;

        /// <summary>
        /// mcause value of the pending exception.
        /// </summary>
        public uint TrapCause;

        /// <summary>
        /// mtval value of the pending exception.
        /// </summary>
        public ulong TrapValue;

        /// <summary>
        /// Number of traps entered since reset, exceptions and interrupts alike.
        /// </summary>
        /// <remarks>
        /// Counted on the trap path only. The tracer compares it before and after an
        /// instruction to see whether that instruction trapped, or an interrupt came in between.
        /// </remarks>
        public ulong TrapCount;

        // ── LR/SC reservation (A extension) ────────────────────────
        /// <summary>
        /// Physical address of the reservation set that the last LR registered.
        /// </summary>
        public ulong ReservationAddress;

        /// <summary>
        /// Size in bytes of the reservation set (4 or 8), or 0 when this hart holds no reservation.
        /// </summary>
        public byte ReservationSize;

        // ── Currently-decoded instruction word ─────────────────────
        /// <summary>
        /// Instruction word fetched for the current ExecuteOne (kept for tracer / debugger introspection).
        /// </summary>
        public uint IR;

        // ── Floating-point register file (F and D) ─────────────────
        // f0..f31, contiguous so RegisterAccess indexes them with Unsafe.Add. FLEN is 64 when
        // the hart has D; a single-precision value is kept NaN-boxed (bits 63:32 all ones,
        // Vol I "NaN Boxing of Narrower Values"), which is also how an F-only hart keeps it.
        /// <summary>
        /// Floating-point registers f0 to f31, raw IEEE 754 bits. Used only with F or D.
        /// </summary>
        public ulong F0, F1, F2, F3, F4, F5, F6, F7,
                     F8, F9, F10, F11, F12, F13, F14, F15,
                     F16, F17, F18, F19, F20, F21, F22, F23,
                     F24, F25, F26, F27, F28, F29, F30, F31;

        // ── Bus (single heap reference — documented exception) ────
        /// <summary>
        /// The system bus the CPU reads memory through. Set in the concrete CPU's constructor.
        /// </summary>
        public ISystemBus Bus;

        /// <summary>
        /// The bus for loads and stores: <see cref="Bus"/>, or the object that stands in front of it while a debugger
        /// watches the program's data (<see cref="CpuRiscV.WatchLogicalAccesses"/>).
        /// </summary>
        internal ISystemBus DataBus;

        // ── MMU plug-in (Option E, mandatory from day 1) ───────────
        // Translator: optional address-translation plug-in. When non-null,
        // MemoryAccess routes every load / store / instruction-fetch through
        // it with cpu.PrivMode as the side-channel and dispatches the
        // resulting (pa, space) to PhysicalBus.ReadPhysical* / WritePhysical*.
        // When null, MemoryAccess falls through to cpu.Bus.ReadMemory*.
        // See retrocore-cpu-mmu skill + the SPARC port for the canonical shape.
        /// <summary>
        /// Optional address translator, applied after the built-in Sv32 / Sv39 paging. Null on the RISC-V machines.
        /// </summary>
        public RetroCore.Abstractions.Cpu.IAddressTranslator? Translator;

        // PhysicalBus: concrete-typed SystemBus reference for post-translation
        // dispatch. Required when Translator is non-null. Kept as the concrete
        // type (not ISystemBus) so SystemBus.ReadPhysical* — which is
        // AggressiveInlined — folds into the hot path as a direct call.
        /// <summary>
        /// Concrete-typed physical bus used after translation. Required when <see cref="Translator"/> is non-null.
        /// </summary>
        public RetroCore.SystemBus.SystemBus? PhysicalBus;

        // ── Cached CSR file ────────────────────────────────────────
        /// <summary>
        /// Control / status register file. Reference-typed because 4096 sparse entries don't fit a packed struct.
        /// </summary>
        public CSRFile Csrs;

        // ── Privilege-mode constants ───────────────────────────────
        /// <summary>
        /// User privilege mode (0).
        /// </summary>
        public const byte PRIV_U = 0;

        /// <summary>
        /// Supervisor privilege mode (1). Reserved for v2.
        /// </summary>
        public const byte PRIV_S = 1;

        /// <summary>
        /// Machine privilege mode (3).
        /// </summary>
        public const byte PRIV_M = 3;
    }
}
