//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
// Based on Musashi (https://github.com/kstenerud/Musashi),
// Copyright (c) 1998-2001 Karl Stenerud, MIT licence. See THIRD-PARTY-NOTICES.txt.
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;
using RetroCore.SystemBus;

namespace RetroCore.CPU.MC68K
{
    /// <summary>
    /// Hot-path CPU state struct for the MC68000 family.
    /// Public fields for zero-overhead access. Mutable by design.
    ///
    /// Flag storage uses individual int fields (Musashi-style) for branch-free flag setting.
    /// SR is reconstructed on demand via SRHelpers.GetSR/SetSR.
    ///
    /// ISystemBus Bus is the single documented exception to the no-heap-references rule.
    /// </summary>
    public struct CpuState
    {
        // Data registers — contiguous for Span indexing via Unsafe.As
        /// <summary>
        /// Data registers D0-D7. Laid out contiguously so they can be indexed via a <c>Span</c> created with <c>Unsafe.As</c>.
        /// </summary>
        public uint D0, D1, D2, D3, D4, D5, D6, D7;

        // Address registers — contiguous for Span indexing via Unsafe.As
        // A7 is NOT here; it resolves to USP/SSP/MSP based on supervisor mode
        /// <summary>
        /// Address registers A0-A6, laid out contiguously for <c>Span</c> indexing. A7 is not included here; it resolves to USP/SSP/MSP based on the supervisor mode.
        /// </summary>
        public uint A0, A1, A2, A3, A4, A5, A6;

        // Stack pointers — A7 maps to one of these based on SupervisorFlag/MasterFlag
        /// <summary>
        /// User Stack Pointer. A7 maps here when the CPU is in user mode.
        /// </summary>
        public uint USP;

        /// <summary>
        /// Supervisor (interrupt) Stack Pointer. A7 maps here in supervisor mode when the master flag is clear.
        /// </summary>
        public uint SSP;

        /// <summary>
        /// Master Stack Pointer (68020+). A7 maps here in supervisor mode when the master flag is set.
        /// </summary>
        public uint MSP;

        // Program counters
        /// <summary>
        /// Program Counter — address of the next instruction to fetch.
        /// </summary>
        public uint PC;

        /// <summary>
        /// Previous Program Counter — address of the instruction currently executing.
        /// </summary>
        public uint PPC;

        // Individual flag fields (Musashi-style, branch-free)
        // N: bit 7 (byte), bit 15 (word), bit 31 (long) encodes negative
        // NotZ: any non-zero value means Z=0; zero value means Z=1 (inverted for speed)
        // V: bit 7 encodes overflow
        // C: bit 8 encodes carry
        // X: bit 8 encodes extend (same as C for arithmetic ops)
        /// <summary>
        /// Extend (X) flag store. Bit 8 encodes extend (same as carry for arithmetic ops).
        /// </summary>
        public int XFlag;

        /// <summary>
        /// Negative (N) flag store. Bit 7 (byte), bit 15 (word) or bit 31 (long) encodes the sign.
        /// </summary>
        public int NFlag;

        /// <summary>
        /// Inverted Zero flag store. Any non-zero value means Z=0; a zero value means Z=1 (inverted for speed).
        /// </summary>
        public int NotZFlag;

        /// <summary>
        /// Overflow (V) flag store. Bit 7 encodes overflow.
        /// </summary>
        public int VFlag;

        /// <summary>
        /// Carry (C) flag store. Bit 8 encodes carry.
        /// </summary>
        public int CFlag;

        // Supervisor/system state flags
        /// <summary>
        /// Supervisor-mode flag. Non-zero selects supervisor mode.
        /// </summary>
        public int SupervisorFlag;   // Non-zero = supervisor mode

        /// <summary>
        /// T1 trace flag (trace on any instruction).
        /// </summary>
        public int TraceFlag;        // T1 trace flag

        /// <summary>
        /// T0 trace flag (trace on change of flow, 68020+).
        /// </summary>
        public int TraceFlagT0;      // T0 trace flag (68020+)

        /// <summary>
        /// M (master/interrupt) state flag, 68020+.
        /// </summary>
        public int MasterFlag;       // M flag (68020+)

        /// <summary>
        /// Interrupt priority mask (I0-I2, values 0-7).
        /// </summary>
        public int InterruptMask;    // I0-I2 (0-7)

        // Cycle tracking
        /// <summary>
        /// Cycle accumulator for the instruction currently being executed.
        /// </summary>
        public int Cycles;

        /// <summary>
        /// Running total of cycles executed since reset.
        /// </summary>
        public long TotalCycles;

        // 68010+ special registers
        /// <summary>
        /// Vector Base Register (68010+) — base address of the exception vector table.
        /// </summary>
        public uint VBR;

        /// <summary>
        /// Source Function Code register (68010+), used by MOVES.
        /// </summary>
        public uint SFC;

        /// <summary>
        /// Destination Function Code register (68010+), used by MOVES.
        /// </summary>
        public uint DFC;

        // 68020+ registers
        /// <summary>
        /// Cache Control Register (68020+).
        /// </summary>
        public uint CACR;

        /// <summary>
        /// Cache Address Register (68020/030 only; removed in the 68040).
        /// </summary>
        public uint CAAR;  // 68020/030 only, removed in 68040

        // 68020/030 on-chip instruction cache (256 bytes = 128 16-bit word entries,
        // direct-mapped, LOGICAL-address tagged). Gated by CACR bit 0 (EI). When
        // disabled (EI=0, the default and every non-030-boot test) ICacheEnabled is
        // 0 and the fetch hot path never touches these — zero behavioural change.
        // The cache is logical (tagged by the virtual fetch address + FC), so a data
        // write to a DIFFERENT logical address that aliases the same physical (e.g.
        // a framebuffer fill overwriting RAM that also holds a running loop) does NOT
        // disturb the cached instruction stream — matching real 68030 behaviour
        // (the I-cache does not snoop data writes; self-modifying code needs a CACR
        // CI/CINV flush). Arrays are heap refs, lazily allocated once when EI is first
        // set; see the ISystemBus note above for the heap-ref policy in this struct.
        /// <summary>
        /// Per-entry instruction-cache tag: <c>(logicalAddr &amp; 0xFFFFFF00) | (fc==6 ? 2 : 0) | 1</c> when valid; <c>0</c> = invalid. Heap ref, lazily allocated.
        /// </summary>
        public uint[]? ICacheTag;     // per entry: (logicalAddr & 0xFFFFFF00) | (fc==6 ? 2 : 0) | 1(valid); 0 = invalid

        /// <summary>
        /// Cached instruction word for each instruction-cache entry. Heap ref, lazily allocated.
        /// </summary>
        public ushort[]? ICacheWord;  // cached instruction word for the entry

        /// <summary>
        /// Mirror of the CACR EI bit (bit 0); a fast gate on the fetch hot path.
        /// </summary>
        public uint ICacheEnabled;    // mirror of CACR EI (bit 0); fast gate on the fetch hot path

        // 68040+ MMU/cache registers (accessed via MOVEC)
        /// <summary>
        /// Translation Control register (MOVEC <c>0x003</c>).
        /// </summary>
        public uint TC;    // Translation Control (0x003)

        /// <summary>
        /// Instruction Transparent Translation register 0 (MOVEC <c>0x004</c>).
        /// </summary>
        public uint ITT0;  // Instruction Transparent Translation 0 (0x004)

        /// <summary>
        /// Instruction Transparent Translation register 1 (MOVEC <c>0x005</c>).
        /// </summary>
        public uint ITT1;  // Instruction Transparent Translation 1 (0x005)

        /// <summary>
        /// Data Transparent Translation register 0 (MOVEC <c>0x006</c>).
        /// </summary>
        public uint DTT0;  // Data Transparent Translation 0 (0x006)

        /// <summary>
        /// Data Transparent Translation register 1 (MOVEC <c>0x007</c>).
        /// </summary>
        public uint DTT1;  // Data Transparent Translation 1 (0x007)

        /// <summary>
        /// MMU Status Register (MOVEC <c>0x805</c>).
        /// </summary>
        public uint MMUSR; // MMU Status Register (0x805)

        /// <summary>
        /// User Root Pointer (MOVEC <c>0x806</c>).
        /// </summary>
        public uint URP;   // User Root Pointer (0x806)

        /// <summary>
        /// Supervisor Root Pointer (MOVEC <c>0x807</c>).
        /// </summary>
        public uint SRP;   // Supervisor Root Pointer (0x807)

        /// <summary>
        /// CPU/User Root Pointer (68030 via PMOVE; the 68040 uses URP instead).
        /// </summary>
        public uint CRP;   // CPU/User Root Pointer (68030 via PMOVE, 68040 uses URP)

        /// <summary>
        /// Upper 32 bits of the SRP descriptor (type + limit, 68030).
        /// </summary>
        public uint SRPLimit; // SRP upper 32 bits (descriptor type + limit, 68030)

        /// <summary>
        /// Upper 32 bits of the CRP descriptor (type + limit, 68030).
        /// </summary>
        public uint CRPLimit; // CRP upper 32 bits (descriptor type + limit, 68030)

        // ── The translation PLOAD brought in ─────────────────────────────────
        // The Mac IIci's ROM changes its tables in three steps: PLOAD of the address the new TC value is read
        // from, PMOVEFD to CRP (FD = keep the translations), PMOVE of that value to TC. In the last step CRP is new
        // and TC still old, so a search of the tables would give nonsense: the translation from the PLOAD must be
        // used. The other translations are forgotten on every change of a root pointer, also with FD.
        /// <summary>
        /// 1 when <see cref="AtcTag"/>, <see cref="AtcEntry"/> and <see cref="AtcPsBits"/> hold the translation PLOAD brought in.
        /// </summary>
        public int AtcValid;

        /// <summary>
        /// The page size of that translation, as the number of bits.
        /// </summary>
        public int AtcPsBits;

        /// <summary>
        /// The logical page and the function code of that translation.
        /// </summary>
        public uint AtcTag;

        /// <summary>
        /// The physical page of that translation, with the marks of <see cref="MmuTranslator"/> in the low bits.
        /// </summary>
        public uint AtcEntry;

        // The translations that are kept. Without them the tables are searched for every fetch and every access: on a
        // machine whose MMU is always on, such as the Mac IIci, that was most of the time of a start.
        /// <summary>
        /// The logical page and function code of each translation that is kept; <c>0xFFFFFFFF</c> for none. Null until the first one.
        /// </summary>
        public uint[] MmuTlbTag;

        /// <summary>
        /// The physical page of each translation that is kept, with the marks of <see cref="MmuTranslator"/> in the low bits.
        /// </summary>
        public uint[] MmuTlbEntry;

        // What the 68040 and 68060 tell about an access that failed. See AccessErrorFrames.
        /// <summary>
        /// The logical address of the last access that went through the MMU of a 68040 or 68060.
        /// </summary>
        public uint AccessLogical;

        /// <summary>
        /// The size in bytes of that access.
        /// </summary>
        public int AccessBytes;

        /// <summary>
        /// How many bytes of the same operand came before it, when an operand lies in two pages.
        /// </summary>
        public int AccessBytesBefore;

        /// <summary>
        /// Why the MMU refused it: a bit of <see cref="Mc68040Mmu"/>, or 0 when the error came from the bus.
        /// </summary>
        public uint FaultReason;

        /// <summary>
        /// Processor Configuration Register (68060, MOVEC <c>0x808</c>).
        /// </summary>
        /// <remarks>
        /// M68060 User's Manual, section 3.2.2.5:
        ///  - bits 31 to 16: the identification, <c>$0430</c>; read only.
        ///  - bits 15 to 8: the revision number; read only.
        ///  - bit 7, EDEBUG: debug information on the bus in idle cycles.
        ///  - bit 1, DFP: 1 switches the floating point unit off.
        ///  - bit 0, ESS: 1 lets two instructions run in one clock.
        /// </remarks>
        public uint PCR;

        /// <summary>
        /// The frame the line F exception that waits must get: 0 for the plain one, or one of
        /// <see cref="LineFNotInTheChip"/> and <see cref="LineFUnitOff"/>.
        /// </summary>
        public int LineFFrame;

        /// <summary>
        /// The address of the memory operand of that instruction, or 0 when it has none.
        /// </summary>
        public uint LineFAddress;

        /// <summary>
        /// A floating point instruction that the unit inside a 68040 or 68060 does not run: a frame of format 2
        /// with the address of the next instruction and the address of the memory operand.
        /// </summary>
        public const int LineFNotInTheChip = 1;

        /// <summary>
        /// A floating point instruction on a 68060 with its unit switched off: a frame of format 4 with the address
        /// of the next instruction, the address of the memory operand and the address of the instruction.
        /// </summary>
        public const int LineFUnitOff = 2;

        // CPU state
        /// <summary>
        /// STOP-state flag. Non-zero means the CPU is in the STOP state.
        /// </summary>
        public int StopFlag;         // Non-zero = CPU in STOP state

        /// <summary>
        /// Halt flag. Non-zero means the CPU is halted (double bus fault).
        /// </summary>
        public int HaltedFlag;       // Non-zero = CPU halted (double bus fault)

        /// <summary>
        /// Address bus mask: <c>0x00FFFFFF</c> for the 68000/010, <c>0xFFFFFFFF</c> for the 68020 and later.
        /// </summary>
        public uint AddressMask;     // 0x00FFFFFF for 68000/010, 0xFFFFFFFF for 020+

        /// <summary>
        /// Non-zero when the CPU is a 68060 (removed instructions, PCR register).
        /// </summary>
        public int Is060;            // Non-zero = 68060 (removed instructions, PCR register)

        /// <summary>
        /// Non-zero when the CPU is a 68040 or later (MOVE16, cache ops, integrated FPU/MMU).
        /// </summary>
        public int Is040Plus;        // Non-zero = 68040+ (MOVE16, cache ops, integrated FPU/MMU)

        /// <summary>
        /// Non-zero when the CPU is a 68020 or later (enables scaled indexing, full extension words).
        /// </summary>
        public int Is020Plus;        // Non-zero = 68020+ (enables scale, full extension words)

        /// <summary>
        /// Non-zero when the CPU is a 68030 or later, which have no CALLM and RTM.
        /// </summary>
        internal int IsAfter020;

        /// <summary>
        /// Non-zero when the CPU is a 68010 or later (format word in exceptions, VBR, MOVEC/MOVES).
        /// </summary>
        public int Is010Plus;        // Non-zero = 68010+ (format word in exceptions, VBR, MOVEC/MOVES)

        /// <summary>
        /// Exact CPU level, used to select register-set and behavioural differences.
        /// </summary>
        public CpuLevel CpuLevel;    // Exact CPU level for register-set differences

        // Function code output on FC2:FC0 pins during bus cycles.
        // Automatically set per-access by MemoryAccess methods:
        //   FetchWord/FetchLong → program space (supervisor=6, user=2)
        //   Read/Write          → data space    (supervisor=5, user=1)
        // During MOVES, FunctionCodeOverride takes priority over auto-FC.
        /// <summary>
        /// Function code presented on FC2:FC0 during a bus cycle. Set per-access by the memory helpers (program vs data space, supervisor vs user).
        /// </summary>
        public int FunctionCode;

        /// <summary>
        /// The trap the running instruction ends in, or 0. A handler that finds a reason to trap sets
        /// it and returns; the step then enters the exception.
        /// </summary>
        /// <remarks>
        /// A trap is an everyday instruction: TOS 2.06 on the Atari ST takes 9000 a second. Throwing a .NET
        /// exception for each costs far more than the instruction, so only bus and address errors, which stop
        /// a handler in the middle of an access, are thrown.
        /// </remarks>
        public TrapVector PendingTrap;

        // MOVES instruction override: when HasFunctionCodeOverride is set,
        // FunctionCodeOverride value (0-7) takes priority over auto-FC.
        // Set by MOVES before memory access, cleared after.
        /// <summary>
        /// Function-code override value (0-7) applied during MOVES when <see cref="HasFunctionCodeOverride"/> is set.
        /// </summary>
        public int FunctionCodeOverride;

        /// <summary>
        /// Non-zero while a MOVES function-code override is active.
        /// </summary>
        public int HasFunctionCodeOverride; // Non-zero = override active

        // Reserved SR bits (5-7, 11) — stored to allow exact SR round-trip.
        // Real 68000 silicon stores all 16 SR bits; reserved bits are unused but preserved.
        /// <summary>
        /// Reserved Status Register bits (5-7, 11) preserved so the SR round-trips exactly, matching real silicon.
        /// </summary>
        public int ReservedSRBits;

        // RESET instruction flag: set by OpRESET, checked/cleared by external adapter.
        // Allows the host system to fire device-reset callbacks without coupling
        // the NuGet CPU to the machine's specific reset requirements.
        /// <summary>
        /// RESET-instruction pending flag, set by OpRESET and checked/cleared by the host adapter to fire device-reset callbacks.
        /// </summary>
        public int ResetPending;

        // Flow-change flag: set by branch/jump/return instructions for T0 trace detection.
        // Cleared at start of each instruction execution cycle.
        /// <summary>
        /// Flow-change flag, set by branch/jump/return instructions for T0 trace detection and cleared at the start of each execution cycle.
        /// </summary>
        public int FlowChangeFlag;

        /// <summary>
        /// What the clocks of a 68020 or later depend on besides the first word, left by the instructions of
        /// that kind: the second word (MOVEC, MOVES, CHK2, DIVL, the memory management unit), the number of
        /// registers (MOVEM), the frame's format (RTE), or a number other than 0 for the longer case (CAS that
        /// does not match, a bit field in five bytes, a shift by more than the operand's size, a DBcc that has
        /// counted down). Only read by a core that counts those clocks (<see cref="Mc68030Clocks"/>).
        /// </summary>
        public uint InstructionDetail;

        /// <summary>
        /// The extension words of the indexed addresses of this instruction on a 68020 or later, the last in
        /// the low half: a full-format one has clocks of its own (<see cref="Mc68030Clocks"/>).
        /// </summary>
        public uint IndexWords;

        // Instruction register (current opcode being executed)
        /// <summary>
        /// Instruction register — the opcode word currently being executed.
        /// </summary>
        public ushort IR;

        // FPU state (68881/68882/68040 integrated)
        /// <summary>
        /// Floating-point unit state (68881/68882 coprocessor or 68040 integrated FPU).
        /// </summary>
        public FpuState Fpu;

        // MMU state — ATC (Address Translation Cache)
        // Page table walking is handled externally via ISystemBus
        // These fields track MMU operational state beyond the MOVEC registers
        /// <summary>
        /// Non-zero when MMU translation is active (TC bit 31).
        /// </summary>
        public int MmuEnabled; // Non-zero = MMU translation active (TC bit 31)

        /// <summary>
        /// Non-zero for a 68030 without MMU, the 68EC030. Set through <see cref="MC68KCpu.HasMmu"/>.
        /// </summary>
        public int IsWithoutMmu;

        // System bus — single documented exception to no-heap rule
        /// <summary>
        /// System bus used for memory access. This heap reference is the single documented exception to the no-heap-reference rule for this struct.
        /// </summary>
        public ISystemBus Bus;

        // ── Reporting each access (MC68KCpu.AttachAccessClock) ─────────────
        /// <summary>
        /// Receives the clocks of each memory access; null when nobody asked for them.
        /// </summary>
        public RetroCore.Abstractions.Scheduling.ICpuAccessClock? AccessClock;

        /// <summary>
        /// Clocks of the bus cycles done so far in this instruction, without waits.
        /// </summary>
        public int BusCycleClocks;

        /// <summary>
        /// Clocks of this instruction already given to <see cref="AccessClock"/>, without waits.
        /// </summary>
        public int ReportedClocks;

        /// <summary>
        /// Clocks without the bus at the end of the last instruction that are not reported yet: the
        /// 68000 fetches the next word before them.
        /// </summary>
        public int OverlapClocks;

        /// <summary>
        /// Clocks this instruction has waited for the bus.
        /// </summary>
        public int WaitClocks;

        /// <summary>
        /// Clocks of one bus cycle without waits: 4 on a 68000 and 68010, 3 on a 68020, 2 on a 68030.
        /// </summary>
        public int ClocksPerBusCycle;

        /// <summary>
        /// How many of the <see cref="BusCycleClocks"/> the timing table of a 68020 has in the time of the
        /// instruction: two for the first bus cycle of each operand, none for a fetch of code that was not in the
        /// cache or for a second cycle of one operand.
        /// </summary>
        public int ClocksInTable;

        /// <summary>
        /// What the timing tables of this processor have for the first bus cycle of an operand: 2 clocks for a 68020 and
        /// 68030, none for a 68040 and 68060, whose tables are for operands in the cache.
        /// </summary>
        public int TableClocksPerCycle;

        /// <summary>
        /// Non-zero while the data cache of a 68040 or 68060 is on and somebody takes the clocks.
        /// </summary>
        public int DataCacheOn;

        /// <summary>
        /// Non-zero while the instruction cache of a 68040 or 68060 is on and somebody takes the clocks.
        /// </summary>
        public int InstructionCacheOn;

        /// <summary>
        /// How a 68040 or 68060 caches the address it translated last: bits 6 and 5 of a page descriptor.
        /// </summary>
        public uint CacheMode;

        /// <summary>
        /// The clocks that a 68060 takes more in this instruction for operands that are not aligned.
        /// </summary>
        internal int MisalignedClocks;

        // The last operand counted in them: its physical address, its bytes (0 for none), and if it was written.
        internal uint MisalignedAddress;
        internal uint MisalignedBytes;
        internal bool MisalignedIsWritten;

        /// <summary>
        /// Not 0 when this instruction uses the data cache in a special way.
        /// </summary>
        internal int CacheUse;

        // The lines that the two caches of a 68040 or 68060 hold; null until a clock is attached.
        internal Mc68040Cache? DataCache;
        internal Mc68040Cache? InstructionCache;

        /// <summary>
        /// The value of <see cref="FetchedAddress"/> when no long is held: no fetch is at an odd address.
        /// </summary>
        public const uint NothingFetched = 1;

        /// <summary>
        /// Address of the instruction long a 68020 fetched last, or <see cref="NothingFetched"/>.
        /// </summary>
        public uint FetchedAddress;

        /// <summary>
        /// The instruction long at <see cref="FetchedAddress"/>.
        /// </summary>
        public uint FetchedLong;

        // ── MMU plug-in (Option E architecture) ───────────────────────────
        // Translator: optional address-translation plug-in. When non-null,
        // MemoryAccess routes every access through it and dispatches the
        // resulting (pa, space) to PhysicalBus.ReadPhysical*. When null,
        // MemoryAccess uses cpu.Bus.ReadMemory* directly (flat machines).
        // See retrocore-cpu-mmu skill for the per-architecture playbooks.
        /// <summary>
        /// Optional address-translation plug-in (Option E MMU architecture). When non-null, memory access is routed through it and dispatched to <see cref="PhysicalBus"/>; when null, access uses <see cref="Bus"/> directly.
        /// </summary>
        public IAddressTranslator? Translator;

        // PhysicalBus: concrete-typed SystemBus reference for post-translation
        // dispatch. Required when Translator is non-null. Kept as the concrete
        // type (not ISystemBus) so SystemBus.ReadPhysical* — which is
        // AggressiveInlined — folds into the hot path as a direct call.
        /// <summary>
        /// Concrete-typed SystemBus used for post-translation dispatch. Required when <see cref="Translator"/> is non-null; kept as the concrete type so the AggressiveInlined ReadPhysical* calls fold into the hot path.
        /// </summary>
        public global::RetroCore.SystemBus.SystemBus? PhysicalBus;

        // ── Exception-entry observer (heap ref, documented exception) ─────
        // Optional delegate fired by ExceptionHandling.Process* after the new
        // handler PC is loaded. Used by unit tests + boot-diagnostic tooling
        // to trace the first exception fired after a given state transition
        // (e.g. "first exception after VBR is moved off 0"). Null when no
        // subscriber is attached -- the Process* methods skip the invocation,
        // so the cost on the hot path is one null-check.
        /// <summary>
        /// Optional observer fired after an exception handler PC is loaded. Used by tests and boot diagnostics to trace the first exception after a state transition. Null when no subscriber is attached.
        /// </summary>
        public Mc68KExceptionEnteredHandler? ExceptionEntered;

        // ── Owner backref (heap ref, documented exception) ────────────────
        // Backref to the owning MC68KCpu so static instruction handlers,
        // CALL/RET tracker hooks, and exception entry helpers can reach the
        // ICallStackTracker / IDebuggerHost / Tracer hung off CpuBase without
        // threading a second parameter through every dispatch path.
        // Set once by MC68KCpu's constructor; never mutated thereafter.
        /// <summary>
        /// Backref to the owning <see cref="MC68KCpu"/> so static handlers and hooks can reach the call-stack tracker, debugger host and tracer without threading an extra parameter. Set once by the constructor and never mutated.
        /// </summary>
        public MC68KCpu? Owner;

#if PREFETCH_ENABLED
        // 2-word prefetch queue for test accuracy
        /// <summary>
        /// Address of the word held in the prefetch queue (test-accuracy build only).
        /// </summary>
        public uint PrefetchAddress;

        /// <summary>
        /// Word held in the prefetch queue (test-accuracy build only).
        /// </summary>
        public uint PrefetchData;
#endif
    }
}
