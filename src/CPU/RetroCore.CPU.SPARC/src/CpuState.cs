//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.SPARC;

/// <summary>
/// Mutable SPARC CPU state. Passed by ref for zero-allocation hot path.
/// All fields are public for direct access - no properties on the hot path.
///
/// Register window design:
/// - Physical register file stored in RegFile array (up to 136 registers for 8 windows)
/// - 8 globals (g0-g7) are always at index 0-7, g0 hardwired to zero on read
/// - 24 windowed registers (o0-o7, l0-l7, i0-i7) are accessed via WindowBase offset
/// - WindowBase = CWP * 16 + 8, gives the base index of outs for the current window
/// - Overlapping: caller's outs = callee's ins (o0-o7 of window N = i0-i7 of window N-1)
///
/// SPARC v9: registers are 64-bit wide, stored as ulong in RegFile64.
/// SPARC v7/v8: registers are 32-bit wide, stored as uint in RegFile.
/// For v7/v8, RegFile64 is unused. For v9, RegFile is unused.
/// </summary>
public struct CpuState
{
    // ── Maximum constants ────────────────────────────────────────────
    /// <summary>
    /// Maximum number of SPARC register windows supported by this implementation.
    /// </summary>
    public const int MaxWindows = 16;

    /// <summary>
    /// Maximum number of physical integer registers (windows plus the 8 globals).
    /// </summary>
    public const int MaxPhysicalRegs = MaxWindows * 16 + 8; // 264 max

    /// <summary>
    /// Maximum number of trap levels (v9 trap stack depth).
    /// </summary>
    public const int MaxTrapLevels = 8;

    // ── Physical Register File (32-bit, for v7/v8) ──────────────────
    // Layout: [g0..g7][window0_outs(8) window0_locals(8)][window1_outs(8) window1_locals(8)]...
    // Ins of window N overlap with outs of window N+1
    /// <summary>
    /// Physical integer register file for v7/v8 (32-bit registers, indexed via <see cref="WindowBase"/>).
    /// </summary>
    public unsafe fixed uint RegFile[MaxPhysicalRegs];

    // ── Physical Register File (64-bit, for v9) ─────────────────────
    /// <summary>
    /// Physical integer register file for v9 (64-bit registers).
    /// </summary>
    public unsafe fixed ulong RegFile64[MaxPhysicalRegs];

    // ── Floating-Point Registers ─────────────────────────────────────
    // Stored as uint for bit-exact access; 32 single-precision registers (v7/v8)
    // v9 extends to 64 registers (f32-f63 are double-only)
    /// <summary>
    /// Floating-point register file stored as raw 32-bit words for bit-exact access.
    /// </summary>
    public unsafe fixed uint FRegFile[64];

    // ── Window State ─────────────────────────────────────────────────
    /// <summary>Current Window Pointer (0 to NWindows-1)</summary>
    public int CWP;

    /// <summary>Base index into RegFile for the current window's outs.
    /// Computed as: CWP * 16 + 8 (for v7/v8) or (NWindows-1-CWP) * 16 + 8 (for v9)</summary>
    public int WindowBase;

    /// <summary>Number of register windows for this CPU variant</summary>
    public int NWindows;

    // ── Program Counters ─────────────────────────────────────────────
    /// <summary>
    /// Program counter (v7/v8, 32-bit): address of the instruction being executed.
    /// </summary>
    public uint PC;

    /// <summary>
    /// Next program counter (v7/v8, 32-bit): supports the SPARC delay-slot model.
    /// </summary>
    public uint NPC;

    // ── v9 64-bit Program Counters ───────────────────────────────────
    /// <summary>
    /// Program counter (v9, 64-bit).
    /// </summary>
    public ulong PC64;

    /// <summary>
    /// Next program counter (v9, 64-bit).
    /// </summary>
    public ulong NPC64;

    // ── Special Registers (v7/v8) ────────────────────────────────────
    /// <summary>Processor State Register (v7/v8): IMPL|VER|ICC|EC|EF|PIL|S|PS|ET|CWP</summary>
    public uint PSR;

    /// <summary>Window Invalid Mask (v7/v8): one bit per window</summary>
    public uint WIM;

    /// <summary>Trap Base Register (v7/v8): TBA | TT | 0000</summary>
    public uint TBR;

    /// <summary>Y register (multiply/divide)</summary>
    public uint Y;

    // ── Special Registers (v9) ───────────────────────────────────────
    /// <summary>Processor State (v9): CLE|TLE|MM|RED|PEF|AM|PRIV|IE|AG</summary>
    public uint PSTATE;

    /// <summary>Trap Base Address (v9, 64-bit)</summary>
    public ulong TBA64;

    /// <summary>Current Trap Level (v9, 0 to MAXTL)</summary>
    public int TL;

    /// <summary>Maximum trap level</summary>
    public int MaxTL;

    /// <summary>Trap PC stack (v9)</summary>
    public unsafe fixed ulong TPC[MaxTrapLevels];

    /// <summary>Trap nPC stack (v9)</summary>
    public unsafe fixed ulong TNPC[MaxTrapLevels];

    /// <summary>Trap state stack (v9): CCR|ASI|PSTATE|CWP packed</summary>
    public unsafe fixed ulong TSTATE[MaxTrapLevels];

    /// <summary>Trap type stack (v9, 9-bit trap types)</summary>
    public unsafe fixed ushort TT[MaxTrapLevels];

    /// <summary>Condition Code Register (v9): XCC(7-4) | ICC(3-0)</summary>
    public byte CCR;

    /// <summary>Address Space Identifier register (v9)</summary>
    public byte ASI;

    /// <summary>Processor Interrupt Level (v9)</summary>
    public byte PIL_V9;

    /// <summary>FP Register State (v9): DL|DU|FEF</summary>
    public byte FPRS;

    /// <summary>Window state (v9): NORMAL(2-0) | OTHER(5-3)</summary>
    public byte WSTATE;

    /// <summary>Version register (v9, read-only)</summary>
    public ulong VER;

    /// <summary>Tick counter (v9)</summary>
    public ulong TICK;

    /// <summary>Windows available for SAVE (v9)</summary>
    public byte CANSAVE;

    /// <summary>Windows available for RESTORE (v9)</summary>
    public byte CANRESTORE;

    /// <summary>Other windows (v9)</summary>
    public byte OTHERWIN;

    /// <summary>Clean windows (v9)</summary>
    public byte CLEANWIN;

    // ── Floating-Point State Register ────────────────────────────────
    /// <summary>
    /// Floating-Point State Register: holds FPU rounding mode, condition codes and trap flags.
    /// </summary>
    public uint FSR;

    /// <summary>
    /// The FPU on the board, a <see cref="SparcFpuModel"/> value; 0 is the host-float path.
    /// </summary>
    public int FpuModel;

    /// <summary>
    /// The deferred-trap state of a microSPARC FPU: 0 fp_execute, 1 fp_exception_pending,
    /// 2 fp_exception (microSPARC Reference Guide 3.0.3, Figure 3.3).
    /// </summary>
    public int FpState;

    /// <summary>
    /// The address of the FPop held in the 1-entry floating-point deferred-trap queue.
    /// </summary>
    public uint FqAddress;

    /// <summary>
    /// The FPop instruction word held in the 1-entry floating-point deferred-trap queue.
    /// </summary>
    public uint FqInstruction;

    // ── ICC flags (extracted for branch-free access, v7/v8) ──────────
    // These are kept in sync with PSR bits 23-20
    /// <summary>
    /// Integer condition code Negative flag, extracted for branch-free access (kept in sync with PSR bit 23).
    /// </summary>
    public int ICC_N;  // Negative

    /// <summary>
    /// Integer condition code Zero flag (kept in sync with PSR bit 22).
    /// </summary>
    public int ICC_Z;  // Zero (inverted: non-zero means Z is clear)

    /// <summary>
    /// Integer condition code Overflow flag (kept in sync with PSR bit 21).
    /// </summary>
    public int ICC_V;  // Overflow

    /// <summary>
    /// Integer condition code Carry flag (kept in sync with PSR bit 20).
    /// </summary>
    public int ICC_C;  // Carry

    // ── Execution State ──────────────────────────────────────────────
    /// <summary>
    /// Current instruction word (the most recently fetched 32-bit opcode).
    /// </summary>
    public uint IR;      // Current instruction word

    /// <summary>
    /// Special execution flags (interrupt pending, halt, trap, etc.).
    /// </summary>
    public int SpcFlags; // Special flags (interrupt pending, halt, etc.)

    // ── Cycle Counting ───────────────────────────────────────────────
#if CYCLE_ACCURATE
    /// <summary>
    /// Cycle budget for the current step (cycle-accurate builds only).
    /// </summary>
    public int Cycles;
#endif
    /// <summary>
    /// Total cycles executed since reset.
    /// </summary>
    public long TotalCycles;

    // ── CPU Level ────────────────────────────────────────────────────
    /// <summary>
    /// CPU privilege / operating level.
    /// </summary>
    public CpuLevel Level;

    // ── SPARC Version (cached for fast checks: 7, 8, or 9) ──────────
    /// <summary>
    /// Cached SPARC architecture version (7, 8 or 9) for fast version checks on the hot path.
    /// </summary>
    public int Version;

    // ── System Bus (single heap reference - documented exception) ────
    /// <summary>
    /// System bus used for memory and I/O accesses (the flat-bus fall-through path).
    /// </summary>
    public ISystemBus Bus;

    /// <summary>
    /// The CPU this state belongs to, so that the static call and return handlers reach its
    /// <see cref="RetroCore.CPU.Base.CpuBase.CallStack"/>. Set once by the constructor.
    /// </summary>
    public SPARCCpu? Owner;

    // ── MMU plug-in (Option E architecture) ──────────────────────────
    // Translator: optional address-translation plug-in. When non-null,
    // MemoryAccess routes every load / store / instruction-fetch through
    // it with cpu.ActiveASI as the side-channel and dispatches the
    // resulting (pa, space) to PhysicalBus.ReadPhysical* / WritePhysical*.
    // When null, MemoryAccess falls through to cpu.Bus.ReadMemory* (the
    // flat-bus path the 940 CPU-only tests exercise — zero regression).
    // See retrocore-cpu-mmu skill + src/docs/architecture/sun4c-machine-port-briefing.md.
    /// <summary>
    /// Optional address-translation plug-in (Option-E MMU). When non-null, every memory
    /// access is routed through it with <see cref="ActiveASI"/> as the side-channel.
    /// </summary>
    public RetroCore.Abstractions.Cpu.IAddressTranslator? Translator;

    // PhysicalBus: concrete-typed SystemBus reference for post-translation
    // dispatch. Required when Translator is non-null. Kept as the concrete
    // type (not ISystemBus) so SystemBus.ReadPhysical* — which is
    // AggressiveInlined — folds into the hot path as a direct call.
    /// <summary>
    /// Concrete-typed system bus used for post-translation physical dispatch.
    /// Required when <see cref="Translator"/> is non-null; kept concrete so the inlined
    /// physical read/write paths fold into the hot path as direct calls.
    /// </summary>
    public RetroCore.SystemBus.SystemBus? PhysicalBus;

    /// <summary>
    /// Optional whole memory path of a machine whose cache is looked up by virtual address
    /// (<see cref="ISparcMemoryPath"/>). When non-null it takes every fetch, load and store in
    /// the default spaces, ahead of <see cref="Translator"/> and <see cref="PhysicalBus"/>.
    /// </summary>
    public ISparcMemoryPath? MemoryPath;

    /// <summary>
    /// The block of the last fetch, while <see cref="MemoryPath"/> would only give it again; null
    /// when the machine has none. For a v7 or v8 CPU only: the core takes the mode from PSR.S.
    /// </summary>
    public InstructionWindow? FetchWindow;

    /// <summary>
    /// The lines of the data cache that loads and stores use straight away, on a machine that has them.
    /// </summary>
    public DataWindow? DataWindow;

    // ── Active ASI (Address Space Identifier) ──────────────────────
    // Set before every bus access, read by the machine memory handler.
    // This is the SPARC equivalent of the 68K FunctionCode side-channel:
    //   - 68K: CPU sets CpuState.FunctionCode, memory reads _cpuRegs.FunctionCode
    //   - SPARC: CPU sets CpuState.ActiveASI, memory reads it from CPU state
    // Default values for normal (non-alt-space) loads/stores:
    //   0x09 = Supervisor Instruction (instruction fetch)
    //   0x0B = Supervisor Data (normal load/store in supervisor mode)
    //   0x0A = User Data (normal load/store in user mode)
    // Alt-space instructions (LDA/STA) set this to the explicit ASI from
    // the instruction encoding before calling the normal ISystemBus methods.
    /// <summary>
    /// Active Address Space Identifier for the next bus access (SPARC side-channel,
    /// the equivalent of the 68K function-code lines).
    /// </summary>
    public int ActiveASI;

    // ── Legacy ASI callbacks (kept for backward compat, prefer ActiveASI pattern) ──
    /// <summary>
    /// Legacy delegate for an alternate-space read (kept for backward compatibility).
    /// </summary>
    /// <param name="address">
    /// Address to read.
    /// </param>
    /// <param name="asi">
    /// Address Space Identifier selecting the target space.
    /// </param>
    /// <param name="sizeBytes">
    /// Access size in bytes.
    /// </param>
    /// <returns>
    /// The value read from the selected address space.
    /// </returns>
    public delegate uint AsiReadDelegate(uint address, int asi, int sizeBytes);

    /// <summary>
    /// Legacy delegate for an alternate-space write (kept for backward compatibility).
    /// </summary>
    /// <param name="address">
    /// Address to write.
    /// </param>
    /// <param name="asi">
    /// Address Space Identifier selecting the target space.
    /// </param>
    /// <param name="sizeBytes">
    /// Access size in bytes.
    /// </param>
    /// <param name="value">
    /// Value to write.
    /// </param>
    public delegate void AsiWriteDelegate(uint address, int asi, int sizeBytes, uint value);

    /// <summary>
    /// Optional legacy alternate-space read callback; prefer the <see cref="ActiveASI"/> pattern.
    /// </summary>
    public AsiReadDelegate? AsiRead;

    /// <summary>
    /// Optional legacy alternate-space write callback; prefer the <see cref="ActiveASI"/> pattern.
    /// </summary>
    public AsiWriteDelegate? AsiWrite;

    // ── FLUSH plug-in ────────────────────────────────────────────────
    /// <summary>
    /// Flushes the instruction memory a FLUSH instruction addresses.
    /// </summary>
    /// <param name="address">
    /// The FLUSH effective address, r[rs1] plus the second operand.
    /// </param>
    public delegate void InstructionFlush(uint address);

    /// <summary>
    /// Optional FLUSH callback for a machine that models an instruction cache; null makes FLUSH do nothing.
    /// </summary>
    /// <remarks>
    /// The microSPARC clears the instruction cache line at VA 11:5 (TMS390S10 6.0.7).
    /// </remarks>
    public InstructionFlush? FlushHandler;

    // ── Halt/Stop State ──────────────────────────────────────────────
    /// <summary>
    /// Non-zero when the CPU is halted/stopped.
    /// </summary>
    public int HaltedFlag;

    // ── Annulled flag for delay slot ─────────────────────────────────
    /// <summary>
    /// Non-zero when the delay-slot instruction is annulled (skipped).
    /// </summary>
    public int Annulled;

    // ── Access trap taken by the current instruction ─────────────────
    /// <summary>
    /// Non-zero once a memory access of the current instruction has entered an
    /// access trap (instruction_access_exception or data_access_exception).
    /// </summary>
    /// <remarks>
    /// SPARC V8 manual §7.2 (p. 71): in the default trap model every trap is
    /// precise. A precise trap leaves no program-visible change from the
    /// trapping instruction, and the instructions after it do not run (§7.1,
    /// pp. 69-70). The memory path enters the trap itself (window moved,
    /// PC = TBR) before it returns, so every load / store / atomic handler
    /// checks this flag after each access and returns at once — no register
    /// write-back, no further memory access, and no register read that would
    /// now come from the trap window. <see cref="SPARCCpu.ExecuteOne"/> clears
    /// the flag before each fetch and, when it is set, skips the dispatch
    /// (fetch fault) and the PC / nPC advance. A second fault inside the same
    /// instruction does not enter a second trap.
    /// </remarks>
    public int AccessTrapTaken;

    // ── Instruction timing (see SparcTiming.cs) ──────────────────────
    /// <summary>
    /// The <see cref="SparcTimingModel"/> whose cycle costs <see cref="SPARCCpu.ExecuteOne"/> returns.
    /// </summary>
    public int TimingModel;

    /// <summary>
    /// Non-zero once the current step has entered a trap (set by the v7/v8 trap entry,
    /// cleared before each step). The timing model charges a trap entry instead of the
    /// instruction's own cost.
    /// </summary>
    public int TrapEntered;

    /// <summary>
    /// The integer register the previous instruction loaded, when using it in the next
    /// instruction costs a cycle; 0 when there is none (a load into g0 never does).
    /// </summary>
    public int LoadUseReg;

    /// <summary>
    /// What the microSPARC-II model remembers of the instructions before; null with every other model.
    /// </summary>
    internal MicroSparc2Timing? MicroSparc2;

    /// <summary>
    /// 1 when the last UDIV, SDIV, UDIVcc or SDIVcc overflowed (its quotient did not fit and
    /// was saturated), else 0. Timing models whose divide stops early on an overflow read it.
    /// </summary>
    public int DivideOverflowed;

    /// <summary>
    /// Non-zero only while <see cref="SPARCCpu.ExecuteOne"/> fetches the next instruction.
    /// A memory error signalled then is an instruction access fault; at any other time it
    /// is a data access fault, whatever the ASI (an LDA from ASI 0x08 / 0x09 is a load).
    /// </summary>
    public int Fetching;

    // ── SpcFlags bit definitions ─────────────────────────────────────
    /// <summary>
    /// <see cref="SpcFlags"/> bit: an external interrupt is pending.
    /// </summary>
    public const int SPC_INTERRUPT = 1;

    /// <summary>
    /// <see cref="SpcFlags"/> bit: a trap is pending.
    /// </summary>
    public const int SPC_TRAP = 2;

    /// <summary>
    /// A data_store_error (tt 0x2B) waits to be taken.
    /// </summary>
    public const int SPC_DATA_STORE_ERROR = 4;

    // ── PSR field masks (v7/v8) ──────────────────────────────────────
    /// <summary>
    /// PSR mask: implementation field (bits 31-28).
    /// </summary>
    public const uint PSR_IMPL = 0xF0000000;

    /// <summary>
    /// PSR mask: version field (bits 27-24).
    /// </summary>
    public const uint PSR_VER = 0x0F000000;

    /// <summary>
    /// PSR mask: integer condition code Negative flag (bit 23).
    /// </summary>
    public const uint PSR_ICC_N = 1u << 23;

    /// <summary>
    /// PSR mask: integer condition code Zero flag (bit 22).
    /// </summary>
    public const uint PSR_ICC_Z = 1u << 22;

    /// <summary>
    /// PSR mask: integer condition code Overflow flag (bit 21).
    /// </summary>
    public const uint PSR_ICC_V = 1u << 21;

    /// <summary>
    /// PSR mask: integer condition code Carry flag (bit 20).
    /// </summary>
    public const uint PSR_ICC_C = 1u << 20;

    /// <summary>
    /// PSR mask covering all four integer condition code flags (bits 23-20).
    /// </summary>
    public const uint PSR_ICC = PSR_ICC_N | PSR_ICC_Z | PSR_ICC_V | PSR_ICC_C;

    /// <summary>
    /// PSR mask: enable coprocessor (bit 13).
    /// </summary>
    public const uint PSR_EC = 1u << 13;

    /// <summary>
    /// PSR mask: enable floating-point unit (bit 12).
    /// </summary>
    public const uint PSR_EF = 1u << 12;

    /// <summary>
    /// PSR mask: Processor Interrupt Level field (bits 11-8).
    /// </summary>
    public const uint PSR_PIL = 0x00000F00;

    /// <summary>
    /// PSR mask: supervisor mode flag (bit 7).
    /// </summary>
    public const uint PSR_S = 1u << 7;

    /// <summary>
    /// PSR mask: previous supervisor flag (bit 6).
    /// </summary>
    public const uint PSR_PS = 1u << 6;

    /// <summary>
    /// PSR mask: enable traps flag (bit 5).
    /// </summary>
    public const uint PSR_ET = 1u << 5;

    /// <summary>
    /// PSR mask: Current Window Pointer field (bits 4-0).
    /// </summary>
    public const uint PSR_CWP = 0x0000001F;

    // ── v9 PSTATE field masks ────────────────────────────────────────
    /// <summary>
    /// PSTATE mask: current little-endian flag (bit 9).
    /// </summary>
    public const uint PSTATE_CLE = 1u << 9;

    /// <summary>
    /// PSTATE mask: trap little-endian flag (bit 8).
    /// </summary>
    public const uint PSTATE_TLE = 1u << 8;

    /// <summary>
    /// PSTATE mask: memory model field (bits 7-6).
    /// </summary>
    public const uint PSTATE_MM = 3u << 6;

    /// <summary>
    /// PSTATE mask: RED (reset/error/debug) state flag (bit 5).
    /// </summary>
    public const uint PSTATE_RED = 1u << 5;

    /// <summary>
    /// PSTATE mask: enable floating-point flag (bit 4).
    /// </summary>
    public const uint PSTATE_PEF = 1u << 4;

    /// <summary>
    /// PSTATE mask: 32-bit address-mask flag (bit 3).
    /// </summary>
    public const uint PSTATE_AM = 1u << 3;

    /// <summary>
    /// PSTATE mask: privileged mode flag (bit 2).
    /// </summary>
    public const uint PSTATE_PRIV = 1u << 2;

    /// <summary>
    /// PSTATE mask: interrupt enable flag (bit 1).
    /// </summary>
    public const uint PSTATE_IE = 1u << 1;

    /// <summary>
    /// PSTATE mask: alternate globals flag (bit 0).
    /// </summary>
    public const uint PSTATE_AG = 1u << 0;

    // ── v9 CCR field masks ───────────────────────────────────────────
    /// <summary>
    /// CCR mask: extended (64-bit) condition code Negative flag (bit 7).
    /// </summary>
    public const byte CCR_XCC_N = 1 << 7;

    /// <summary>
    /// CCR mask: extended (64-bit) condition code Zero flag (bit 6).
    /// </summary>
    public const byte CCR_XCC_Z = 1 << 6;

    /// <summary>
    /// CCR mask: extended (64-bit) condition code Overflow flag (bit 5).
    /// </summary>
    public const byte CCR_XCC_V = 1 << 5;

    /// <summary>
    /// CCR mask: extended (64-bit) condition code Carry flag (bit 4).
    /// </summary>
    public const byte CCR_XCC_C = 1 << 4;

    /// <summary>
    /// CCR mask: 32-bit integer condition code Negative flag (bit 3).
    /// </summary>
    public const byte CCR_ICC_N = 1 << 3;

    /// <summary>
    /// CCR mask: 32-bit integer condition code Zero flag (bit 2).
    /// </summary>
    public const byte CCR_ICC_Z = 1 << 2;

    /// <summary>
    /// CCR mask: 32-bit integer condition code Overflow flag (bit 1).
    /// </summary>
    public const byte CCR_ICC_V = 1 << 1;

    /// <summary>
    /// CCR mask: 32-bit integer condition code Carry flag (bit 0).
    /// </summary>
    public const byte CCR_ICC_C = 1 << 0;
}
