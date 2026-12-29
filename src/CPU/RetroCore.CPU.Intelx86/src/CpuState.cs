//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using RetroCore.Abstractions;
using RetroCore.Abstractions.Cpu;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Hot-path CPU state for the Intel x86 family (8086 / 8088 / 80186 /
    /// 80286 / 80386 / 80486) — a <b>mutable struct</b> with <b>public
    /// fields</b>. Mirrors the dual-surface pattern used by the Intel 8080
    /// and SPARC packages: instruction handlers on the hot path read / write
    /// the struct fields directly via <c>cpu.State.AX</c> etc., while
    /// debugger UI / reflection consumes the <c>[Register]</c>-decorated
    /// properties on <see cref="Intel8086Registers"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Explicit layout with 16-bit / 32-bit aliasing.</b> The struct uses
    /// <c>[StructLayout(LayoutKind.Explicit)]</c> so that — on the little-
    /// endian platforms the runtime supports — the 16-bit silicon name
    /// (<c>AX</c>, <c>BX</c>, ...) maps to the low 16 bits of its 32-bit
    /// 80386+ counterpart (<c>EAX</c>, <c>EBX</c>, ...) in <b>the same
    /// memory location</b>. Writing <c>EAX = 0x12345678</c> makes <c>AX</c>
    /// read back as <c>0x5678</c>; writing <c>AX = 0xCAFE</c> leaves the
    /// upper half of <c>EAX</c> intact — the exact contract real x86 silicon
    /// implements. This zero-cost aliasing is the reason for the explicit
    /// layout; the alternative (computed properties returning
    /// <c>(ushort)EAX</c>) would impose a method-call boundary the JIT can
    /// inline but the debugger's call sites look heavier. Matches the
    /// approach in the legacy <c>Emulated.HW/Intel/CPU/IX86/Registers.cs</c>.
    /// </para>
    /// <para>
    /// <b>Offset map</b> (byte offsets within the struct; little-endian
    /// platforms only — same as every supported .NET runtime):
    /// </para>
    /// <list type="bullet">
    ///   <item><description><c>0x00</c>: <c>AX</c> (ushort) / <c>EAX</c> (uint) — 4 bytes reserved.</description></item>
    ///   <item><description><c>0x04</c>: <c>BX</c> / <c>EBX</c>.</description></item>
    ///   <item><description><c>0x08</c>: <c>CX</c> / <c>ECX</c>.</description></item>
    ///   <item><description><c>0x0C</c>: <c>DX</c> / <c>EDX</c>.</description></item>
    ///   <item><description><c>0x10</c>: <c>SI</c> / <c>ESI</c>.</description></item>
    ///   <item><description><c>0x14</c>: <c>DI</c> / <c>EDI</c>.</description></item>
    ///   <item><description><c>0x18</c>: <c>BP</c> / <c>EBP</c>.</description></item>
    ///   <item><description><c>0x1C</c>: <c>SP</c> / <c>ESP</c>.</description></item>
    ///   <item><description><c>0x20</c>: <c>IP</c> / <c>EIP</c>.</description></item>
    ///   <item><description><c>0x24</c> .. <c>0x2B</c>: segment registers CS / DS / ES / SS (ushort each; FS / GS placed in the 80386+ slots that follow).</description></item>
    ///   <item><description><c>0x2C</c>: <c>FS</c> (ushort, 80386+).</description></item>
    ///   <item><description><c>0x2E</c>: <c>GS</c> (ushort, 80386+).</description></item>
    ///   <item><description><c>0x30</c>: cycle / exec / flag scalars (no overlap).</description></item>
    ///   <item><description><c>0x58</c> .. <c>0xFF</c>: Phase C control / system registers — CR0..CR4, GDTR/IDTR base+limit, LDTR/TR selector+shadow, DR0..DR7, per-segment shadow descriptors (CS/DS/ES/SS/FS/GS).</description></item>
    ///   <item><description><c>0x100</c> onward: reference fields (Bus, Translator, PhysicalBus, DispatchTable) — non-overlapping (Explicit-layout rule).</description></item>
    /// </list>
    /// <para>
    /// <b>Cache-locality packing:</b> the general-purpose registers and
    /// segment registers — hit by almost every instruction — sit at the
    /// start of the struct, contiguous. Individual flag bools come next;
    /// bus and translator references trail as cold fields.
    /// </para>
    /// <para>
    /// <b>Option E plug-in:</b> <see cref="Translator"/> and
    /// <see cref="PhysicalBus"/> are declared from day one so the
    /// <see cref="MemoryAccess"/> three-tier dispatch never needs retrofitting.
    /// For real-mode 8086 the active segment selector is the side-channel
    /// that <c>RealModeSegmenter</c> reads to compute (seg shifted left 4) plus off.
    /// </para>
    /// </remarks>
    [StructLayout(LayoutKind.Explicit)]
    public struct CpuState8086
    {
        // ────────────────────────────────────────────────────────────────
        //   Constants (see EipMaskHigh at 0x138)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Wrap mask for a 16-bit code segment — IP wraps at 64 KB. See <see cref="EipMaskHigh"/>.</summary>
        public const uint EipMask16 = 0xFFFFu;

        /// <summary>Wrap mask for a 32-bit code segment — EIP wraps at 4 GB. See <see cref="EipMaskHigh"/>.</summary>
        public const uint EipMask32 = 0xFFFFFFFFu;

        /// <summary><see cref="EipMaskHigh"/> value for a 32-bit code segment (the high half of <see cref="EipMask32"/>); 0 is the 16-bit value.</summary>
        public const uint EipMaskHigh32 = 0xFFFF0000u;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x00 — A (Accumulator)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Accumulator (AH:AL). Low 16 bits of <see cref="EAX"/>.</summary>
        [FieldOffset(0x00)] public ushort AX;
        /// <summary>32-bit extended accumulator (80386+). On little-endian (.NET supported platforms), low 16 bits == <see cref="AX"/>.</summary>
        [FieldOffset(0x00)] public uint EAX;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x04 — B (Base)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Base register (BH:BL) — also a memory-address base. Low 16 bits of <see cref="EBX"/>.</summary>
        [FieldOffset(0x04)] public ushort BX;
        /// <summary>32-bit extended base register (80386+).</summary>
        [FieldOffset(0x04)] public uint EBX;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x08 — C (Count)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Count register (CH:CL) — implicit loop counter for LOOP/REP, shift counter for CL. Low 16 bits of <see cref="ECX"/>.</summary>
        [FieldOffset(0x08)] public ushort CX;
        /// <summary>32-bit extended count register (80386+).</summary>
        [FieldOffset(0x08)] public uint ECX;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x0C — D (Data)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Data register (DH:DL) — DX:AX for MUL/DIV, port number for IN/OUT. Low 16 bits of <see cref="EDX"/>.</summary>
        [FieldOffset(0x0C)] public ushort DX;
        /// <summary>32-bit extended data register (80386+).</summary>
        [FieldOffset(0x0C)] public uint EDX;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x10 — SI (Source Index)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Source Index (default segment DS for most string operations). Low 16 bits of <see cref="ESI"/>.</summary>
        [FieldOffset(0x10)] public ushort SI;
        /// <summary>32-bit extended source index (80386+).</summary>
        [FieldOffset(0x10)] public uint ESI;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x14 — DI (Destination Index)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Destination Index (default segment ES for string MOVS/STOS/CMPS/SCAS destination). Low 16 bits of <see cref="EDI"/>.</summary>
        [FieldOffset(0x14)] public ushort DI;
        /// <summary>32-bit extended destination index (80386+).</summary>
        [FieldOffset(0x14)] public uint EDI;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x18 — BP (Base Pointer)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Base Pointer (default segment SS — used for stack-frame addressing). Low 16 bits of <see cref="EBP"/>.</summary>
        [FieldOffset(0x18)] public ushort BP;
        /// <summary>32-bit extended base pointer (80386+).</summary>
        [FieldOffset(0x18)] public uint EBP;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x1C — SP (Stack Pointer)
        // ────────────────────────────────────────────────────────────────

        /// <summary>Stack Pointer (always paired with SS; decremented before PUSH). Low 16 bits of <see cref="ESP"/>.</summary>
        [FieldOffset(0x1C)] public ushort SP;
        /// <summary>32-bit extended stack pointer (80386+).</summary>
        [FieldOffset(0x1C)] public uint ESP;

        // ────────────────────────────────────────────────────────────────
        //   Pair 0x20 — Instruction Pointer
        // ────────────────────────────────────────────────────────────────

        /// <summary>Instruction Pointer — offset within CS. Linear PC is (CS shifted left 4) plus IP. Low 16 bits of <see cref="EIP"/>.</summary>
        [FieldOffset(0x20)] public ushort IP;
        /// <summary>32-bit extended instruction pointer (80386+ protected / flat mode).</summary>
        [FieldOffset(0x20)] public uint EIP;

        // ────────────────────────────────────────────────────────────────
        //   Segment registers — single-width (no 32-bit twin on x86 silicon).
        // ────────────────────────────────────────────────────────────────

        /// <summary>Code Segment — implicit base for instruction fetch.</summary>
        [FieldOffset(0x24)] public ushort CS;
        /// <summary>Data Segment — default base for data operands.</summary>
        [FieldOffset(0x26)] public ushort DS;
        /// <summary>Extra Segment — default base for the string-instruction destination via DI.</summary>
        [FieldOffset(0x28)] public ushort ES;
        /// <summary>Stack Segment — base for SP and BP-relative accesses.</summary>
        [FieldOffset(0x2A)] public ushort SS;
        /// <summary>FS segment register (80386+). Often used for thread-local storage.</summary>
        [FieldOffset(0x2C)] public ushort FS;
        /// <summary>GS segment register (80386+). Often used for system data structures.</summary>
        [FieldOffset(0x2E)] public ushort GS;

        // ────────────────────────────────────────────────────────────────
        //   Packed EFLAGS shadow (80386+ wide path)
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// 32-bit shadow of the EFLAGS register for 80386+ system code that
        /// reads / writes EFLAGS as a packed dword (PUSHFD / POPFD,
        /// PUSHAD / POPAD, system instructions). The individual flag bools
        /// (<see cref="CF"/>, <see cref="ZF"/>, ...) remain the canonical
        /// source of truth on the hot path; this dword is recomputed on
        /// demand by <c>FlagCompute</c> for the 80386+ paths and kept here
        /// so PUSHFD-style instructions don't have to allocate. Reserved
        /// for Wave 4.5b — currently unused on 8086 / 80186 / 80286 paths.
        /// </summary>
        [FieldOffset(0x30)] public uint EFLAGS;

        // ────────────────────────────────────────────────────────────────
        //   Individual flag bits — bools, branch-free (Musashi-style).
        //   Bool in .NET = 1 byte; pack them tightly.
        // ────────────────────────────────────────────────────────────────

        /// <summary>Carry flag (FLAGS bit 0).</summary>
        [FieldOffset(0x34)] public bool CF;
        /// <summary>Parity flag (FLAGS bit 2) — set when low byte of result has even parity.</summary>
        [FieldOffset(0x35)] public bool PF;
        /// <summary>Auxiliary carry (FLAGS bit 4) — carry between bits 3 and 4 (BCD).</summary>
        [FieldOffset(0x36)] public bool AF;
        /// <summary>Zero flag (FLAGS bit 6).</summary>
        [FieldOffset(0x37)] public bool ZF;
        /// <summary>Sign flag (FLAGS bit 7).</summary>
        [FieldOffset(0x38)] public bool SF;
        /// <summary>Trap flag (FLAGS bit 8) — single-step trap fires at instruction boundary when set.</summary>
        [FieldOffset(0x39)] public bool TF;
        /// <summary>Interrupt-enable flag (FLAGS bit 9) — gates the maskable INTR line.</summary>
        [FieldOffset(0x3A)] public bool IF;
        /// <summary>Direction flag (FLAGS bit 10) — 0 = increment, 1 = decrement for string ops.</summary>
        [FieldOffset(0x3B)] public bool DF;
        /// <summary>Overflow flag (FLAGS bit 11).</summary>
        [FieldOffset(0x3C)] public bool OF;

        /// <summary>
        /// True when a real-mode memory operand whose access straddles the
        /// 64 KB segment-end boundary (a word at offset 0xFFFF, a dword at
        /// offset 0xFFFD..0xFFFF) must raise #GP(0) instead of wrapping the
        /// offset to 0. The 8086 / 80186 wrap the offset (silicon behaviour);
        /// the 80286 and later enforce the 0xFFFF segment limit even in real
        /// mode and fault. Latched by <see cref="Cpu8086"/> from its
        /// <c>CpuLevel</c> at construction and on reset (true for 80286+).
        /// Verified against SingleStepTests/80286 (word-form C1.x / D1.x /
        /// D3.x / F7.0-3 / 69 / 6B with an effective offset of 0xFFFF, all of
        /// which capture exception #13).
        /// </summary>
        [FieldOffset(0x3D)] public bool SegmentLimitFaults;

        // ────────────────────────────────────────────────────────────────
        //   Segment-override + active-segment side-channel.
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Active segment selector for the next memory access. The decode loop
        /// resolves this from the operand's default segment plus any prefix
        /// override, then <see cref="MemoryAccess"/> passes it to
        /// <c>IAddressTranslator.Translate</c> as the <c>sideChannel</c>.
        /// Instruction fetch unconditionally sets this to CS before fetching.
        /// </summary>
        [FieldOffset(0x3E)] public ushort ActiveSegment;

        /// <summary>
        /// The segment REGISTER the next memory access goes through (0 = ES, 1 = CS, 2 = SS,
        /// 3 = DS, 4 = FS, 5 = GS; see <see cref="Translation.SegmentRegisterIndex"/>), set
        /// together with <see cref="ActiveSegment"/> by
        /// <see cref="Translation.SegmentRegisterIndex.Use(ref CpuState8086, byte)"/>. The
        /// translators use this register's own cached descriptor, because two registers can
        /// hold the same selector value with different cached descriptors (80386 PRM §5.1.4).
        /// It counts only while that register still holds <see cref="ActiveSegment"/>; a
        /// selector written into <see cref="ActiveSegment"/> on its own (a unit test, a
        /// debugger) falls back to finding a register that holds it. Lives in the free byte
        /// at 0xFE (the old <c>InstructionStartIp</c> slot).
        /// </summary>
        [FieldOffset(0xFE)] public byte ActiveSegmentReg;

        /// <summary>
        /// The privilege level of the processor's own stack accesses while it switches to a
        /// more privileged stack, plus one; 0 = no switch in progress (the level is the CPL in
        /// CS). Interrupt and exception delivery into an inner ring, the virtual-8086 monitor
        /// entry and a call through a call gate push onto the NEW stack while CS still holds
        /// the caller's selector, so the CPL read from CS is still the caller's. The paging unit
        /// must see those pushes as made at the new level: 80386 Programmer's Reference Manual
        /// §6.4.3, "Overrides to Page Protection": "Certain accesses are checked as if they are
        /// privilege-level 0 references, even if CPL = 3: ... Access to inner stack during
        /// ring-crossing CALL/INT." Set by
        /// <see cref="Instructions.Instructions.BeginInnerStackAccess"/> and cleared by
        /// <see cref="Instructions.Instructions.EndInnerStackAccess"/>. Lives in the free byte
        /// at 0xFF.
        /// </summary>
        [FieldOffset(0xFF)] public byte InnerStackCplPlusOne;

        /// <summary>
        /// Segment-override prefix tracker for the current instruction.
        /// <c>-1</c> = no override. <c>0..3</c> = ES / CS / SS / DS resolved from
        /// the latest 0x26 / 0x2E / 0x36 / 0x3E prefix byte. <c>4 / 5</c>
        /// reserved for FS / GS on 80386+. The decoder sets this in the
        /// prefix loop and the EA computer consults it when picking the
        /// default segment.
        /// </summary>
        [FieldOffset(0x40)] public sbyte SegmentOverride;

        /// <summary>REP / REPE / REPNE prefix carry-over for string ops; <c>0</c> = none, <c>0xF2</c> = REPNE, <c>0xF3</c> = REP/REPE.</summary>
        [FieldOffset(0x41)] public byte RepPrefix;

        /// <summary>LOCK prefix latch for one-instruction-scope locking. Unused on real 8086 silicon outside multi-master buses; recorded for trace.</summary>
        [FieldOffset(0x42)] public bool LockPrefix;

        /// <summary>
        /// The eight fields that every new instruction starts with at known values, as one word, so they
        /// are set with one store: <see cref="SegmentOverride"/>, <see cref="RepPrefix"/>,
        /// <see cref="LockPrefix"/>, <see cref="OperandSize"/>, <see cref="AddressSize"/>,
        /// <see cref="EaCycles"/>, <see cref="MemoryOperand"/> and <see cref="BranchTaken"/>.
        /// </summary>
        [FieldOffset(0x40)] internal ulong PrefixFields;

        /// <summary>
        /// <see cref="PrefixFields"/> at the start of an instruction in a 16-bit code segment: no
        /// segment override (-1), both sizes 2, all else 0.
        /// </summary>
        internal const ulong PrefixFields16 = 0x00000002_020000FFul;

        /// <summary>
        /// <see cref="PrefixFields"/> at the start of an instruction in a 32-bit code segment.
        /// </summary>
        internal const ulong PrefixFields32 = 0x00000004_040000FFul;

        /// <summary>
        /// The part of <see cref="PrefixFields"/> that the prefixes and the code segment decide, which the
        /// rest of a repeated string instruction keeps from its first call.
        /// </summary>
        internal const ulong PrefixFieldsKept = 0x000000FF_FFFFFFFFul;

        /// <summary>
        /// The fields that are 0 at the start of every instruction, as one word:
        /// <see cref="DeliveringFaultClass"/>, <see cref="FaultRaisedThisInstruction"/>,
        /// <see cref="RepPaused"/>, <see cref="FirstOpcode"/> and <see cref="Cycles"/>.
        /// </summary>
        [FieldOffset(0x48)] internal ulong ProgressFields;

        /// <summary>
        /// The last byte the prefix loop fetched: the first opcode byte once the prefixes are done. 0 when
        /// even the first fetch faulted. An instruction that faults is charged by it.
        /// </summary>
        [FieldOffset(0x4B)] internal byte FirstOpcode;

        /// <summary>
        /// The fields that can make an instruction boundary more than the fetch of the next instruction,
        /// as one word, so one test tells that none is set: <see cref="Shutdown"/>,
        /// <see cref="RepContinuing"/>, <see cref="Halted"/>, <see cref="InterruptInhibit"/>,
        /// <see cref="NmiPending"/> and <see cref="IntrPending"/>.
        /// </summary>
        [FieldOffset(0x1C8)] internal ulong BoundaryFields;

        // ────────────────────────────────────────────────────────────────
        //   80386+ operand-size / address-size prefix state.
        //   Each holds 2 (16-bit, default real-mode and 80286 protected) or
        //   4 (32-bit, 80386+ default in 32-bit protected / flat mode). The
        //   prefix loop toggles them per instruction; the next ExecuteOne
        //   restores the per-CPU default.
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Effective operand size for the current instruction in bytes:
        /// <c>2</c> for 16-bit (8086 / 80186 / 80286 default; 80386+ with
        /// 0x66 prefix when default is 32-bit), <c>4</c> for 32-bit
        /// (80386+ default in 32-bit modes; 80386+ with 0x66 prefix when
        /// default is 16-bit). The prefix loop in
        /// <c>Cpu8086.ExecuteOne</c> latches the per-CPU default at the
        /// top of each instruction and toggles when 0x66 is seen.
        /// </summary>
        [FieldOffset(0x43)] public byte OperandSize;

        /// <summary>
        /// Effective address size for the current instruction in bytes
        /// (same semantics as <see cref="OperandSize"/> but driven by the
        /// 0x67 prefix). Determines whether <c>ModRm.Decode</c> uses the
        /// 16-bit or 32-bit addressing-mode table.
        /// </summary>
        [FieldOffset(0x44)] public byte AddressSize;

        // ────────────────────────────────────────────────────────────────
        //   Execution state.
        // ────────────────────────────────────────────────────────────────

        /// <summary>Current opcode being executed — used by trace / debug.</summary>
        [FieldOffset(0x83)] public byte CurrentOpcode;

        /// <summary>Halted (HLT) latch. Cleared on interrupt acknowledge.</summary>
        [FieldOffset(0x1CA)] public bool Halted;

        /// <summary>Pending non-maskable interrupt (NMI) latch — serviced regardless of <see cref="IF"/>.</summary>
        [FieldOffset(0x1CC)] public bool NmiPending;

        /// <summary>Pending maskable interrupt request — set by PIC INTR line, cleared on INTA cycle.</summary>
        [FieldOffset(0x1CD)] public bool IntrPending;

        /// <summary>
        /// One-instruction interrupt hold-off after STI (when IF was clear), MOV SS or
        /// POP SS. Set by those instructions; read and cleared by Cpu8086.ExecuteOne at
        /// the next instruction boundary, where no interrupt is taken, so the next
        /// instruction (typically the SP load after an SS load, or the RET or HLT after
        /// STI) runs first. LSS and other SS loads do not set it (i486 PRM 1992,
        /// 486prm.txt lines 10087-10091 and 33646-33649).
        /// </summary>
        [FieldOffset(0x1CB)] public bool InterruptInhibit;

        /// <summary>
        /// Pre-computed PUSH SP quirk adjustment for this CPU instance.
        /// <c>2</c> on 8086 / 8088 silicon (PUSH SP pushes the post-decrement
        /// SP value — a hardware quirk verified by SingleStepTests/8088);
        /// <c>0</c> on 80186 and later (quirk fixed, original SP is pushed).
        /// Latched once by <see cref="Cpu8086"/>'s constructor so the PUSH
        /// SP / Group-5 PUSH r/m16 (rm=4) hot paths can do
        /// <c>v = (ushort)(cpu.SP - cpu.PushSpAdjust)</c> with ZERO per-
        /// instruction <see cref="CpuLevel"/> branch. Wave 4.5b.2 (2026-05-18).
        /// </summary>
        [FieldOffset(0x8F)] public byte PushSpAdjust;

        /// <summary>
        /// Per-instruction cycle accumulator for the "good-enough" timing model
        /// (docs/cycle-timing-good-enough.md). Reset to 0 at the top of
        /// <see cref="Cpu8086.ExecuteOne"/>; instruction handlers add their
        /// <see cref="CycleTiming.CycleSlot"/> cost (plus <see cref="EaCycles"/>
        /// for memory forms) via <see cref="CycleTiming.Timing"/>. ExecuteOne
        /// returns this total (falling back to a default when a handler has not
        /// been wired yet) so a machine scheduler can tick devices.
        /// </summary>
        [FieldOffset(0x4C)] public int Cycles;

        /// <summary>Monotonic retired-instruction counter since last reset.</summary>
        [FieldOffset(0x50)] public long TotalInstructionsExecuted;

        // ════════════════════════════════════════════════════════════════
        //   Phase C — Protected-mode control / system registers (80286+).
        //
        //   Storage-only landing (Phase C-1, 2026-05-18). These fields
        //   default to zero on reset (matching real silicon for everything
        //   except CR0 — see CR0 below). They are not yet read by any
        //   instruction handler; the existing Phase B stubs for
        //   SGDT / SIDT / LGDT / LIDT / SMSW / LMSW / MOV-CR / MOV-DR /
        //   MOV-TR / SLDT / STR / LLDT / LTR / VERR / VERW / LAR / LSL /
        //   CLTS / ARPL still log + discard. Phase C-2 wires those stubs
        //   to actually load and store these fields.
        //
        //   Layout convention: value-typed control / system registers occupy
        //   0x58..0xFF. Reference fields move from the legacy 0x60 base
        //   down to 0x100 so the new value block can grow without
        //   colliding with the Explicit-layout reference slots.
        // ════════════════════════════════════════════════════════════════

        // ─── Control registers (CR0, CR2, CR3, CR4) — 80286+ ───────────

        /// <summary>
        /// Control Register 0. Bit 0 (PE) selects real vs protected mode;
        /// bit 31 (PG) selects whether linear addresses go through the
        /// page-table walk. The 80286 only implements the low 16 bits
        /// (Machine Status Word — what SMSW reads / LMSW writes); 80386+
        /// adds the upper 16 bits including PG. Reset value = 0 for CR0.PE
        /// and CR0.PG (real mode, paging off) per Intel SDM §9.1.1.
        /// </summary>
        [FieldOffset(0x58)] public uint CR0;

        /// <summary>
        /// Control Register 2 (80386+). Holds the linear address that caused
        /// the most recent page fault (#PF). Loaded by the fault delivery
        /// path, never written by software. Reset value = 0.
        /// </summary>
        [FieldOffset(0x5C)] public uint CR2;

        /// <summary>
        /// Control Register 3 (80386+) — Page-Directory Base Register (PDBR).
        /// The upper 20 bits hold the physical address of the active
        /// page directory (4 KB aligned); low 12 bits hold PCD / PWT cache
        /// hints on 80486+. Reset value = 0; the page walker only consults
        /// CR3 when CR0.PG = 1.
        /// </summary>
        [FieldOffset(0x60)] public uint CR3;

        /// <summary>
        /// Control Register 4 (80486+). VME / PVI / PSE / DE / PAE / etc.
        /// Reset value = 0. The page walker only honours CR4.PSE
        /// (4 MB pages) on 80486+ once Phase C-stretch lands; v1
        /// page walks are 4 KB only.
        /// </summary>
        [FieldOffset(0x64)] public uint CR4;

        // ─── GDTR / IDTR — descriptor-table linear base + limit ────────

        /// <summary>
        /// Global Descriptor Table base — linear address of the GDT.
        /// Loaded by LGDT, read by SGDT. 32-bit on 80386+; the 80286
        /// only loads 24 bits (the high byte is zero on LGDT and SGDT
        /// returns 0xFF in the unused byte per Intel SDM Vol 3A §3.5.1).
        /// </summary>
        [FieldOffset(0x68)] public uint GdtrBase;

        /// <summary>
        /// GDT limit (table size in bytes minus one). Loaded by LGDT, read
        /// by SGDT. Always 16 bits regardless of CPU level.
        /// </summary>
        [FieldOffset(0x6C)] public ushort GdtrLimit;

        /// <summary>IDT limit (table size in bytes minus one). Loaded by LIDT, read by SIDT.</summary>
        [FieldOffset(0x6E)] public ushort IdtrLimit;

        /// <summary>Interrupt Descriptor Table base — linear address of the IDT. Loaded by LIDT, read by SIDT.</summary>
        [FieldOffset(0x70)] public uint IdtrBase;

        // ─── LDTR — selector + shadowed descriptor cache ───────────────

        /// <summary>LDT selector — loaded by LLDT, read by SLDT. Index into the GDT.</summary>
        [FieldOffset(0x74)] public ushort LdtrSelector;

        /// <summary>TSS selector — loaded by LTR (or task switch), read by STR.</summary>
        [FieldOffset(0x76)] public ushort TrSelector;

        /// <summary>LDT shadow descriptor — cached linear base, parsed from GDT on LLDT.</summary>
        [FieldOffset(0x78)] public uint LdtrBase;

        /// <summary>LDT shadow descriptor — cached byte limit, parsed from GDT on LLDT (4 KB-multiplied if G=1).</summary>
        [FieldOffset(0x7C)] public uint LdtrLimit;

        /// <summary>LDT shadow descriptor — cached access-rights byte + flags, parsed from GDT on LLDT.</summary>
        [FieldOffset(0x80)] public ushort LdtrAccess;

        /// <summary>
        /// Maximum instruction length in bytes before the CPU raises #GP(0):
        /// <c>0</c> = no limit (8086 / 80186 — these execute arbitrarily long
        /// prefix runs), <c>10</c> on the 80286, <c>15</c> on the 80386 and
        /// later. Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c> at
        /// construction and on reset. The decode / fetch path compares the
        /// running instruction length (<c>IP - InstructionStartIp</c>) against
        /// this and faults when it is exceeded — matching the 80286 #GP on
        /// instructions padded past 10 bytes with redundant prefixes
        /// (SingleStepTests/80286 multi-prefix cases capture exception #13).
        /// Lives in the 0x82..0x83 gap between <see cref="LdtrAccess"/> and
        /// <see cref="TrBase"/>.
        /// </summary>
        [FieldOffset(0x82)] public byte MaxInstructionLength;

        /// <summary>
        /// Effective-address calculation cost (cycles) for the current
        /// instruction's memory operand, set by <c>ModRm.Decode</c> from the
        /// per-level EA table (<see cref="CycleTiming.CycleTables.EaFor"/>) and
        /// consumed by <see cref="CycleTiming.Timing.AddMem"/>. Zero for
        /// register-direct operands and instructions with no ModR/M. Reset to 0
        /// at the top of <see cref="Cpu8086.ExecuteOne"/>. One of the
        /// fields reset together (<see cref="PrefixFields"/>).
        /// </summary>
        [FieldOffset(0x45)] public byte EaCycles;

        // ─── TR — selector cached above + shadowed TSS descriptor ──────

        /// <summary>TSS shadow descriptor — cached linear base, parsed from GDT on LTR / task switch.</summary>
        [FieldOffset(0x84)] public uint TrBase;

        /// <summary>TSS shadow descriptor — cached byte limit, parsed from GDT on LTR / task switch.</summary>
        [FieldOffset(0x88)] public uint TrLimit;

        /// <summary>TSS shadow descriptor — cached access-rights byte + flags, parsed from GDT on LTR / task switch.</summary>
        [FieldOffset(0x8C)] public ushort TrAccess;

        /// <summary>
        /// ModR/M <c>reg</c> field (0-7) of the current instruction, stashed by
        /// <c>ModRm.Decode</c> so the central "good-enough" timing path in
        /// <see cref="Cpu8086.ExecuteOne"/> can index the group sub-op timing
        /// table (Group 1/3/5, whose cost depends on the reg sub-opcode). Stale
        /// for instructions with no ModR/M, but only group opcodes consume it
        /// and those always decode a ModR/M. Offset 0x8E is after
        /// <see cref="TrAccess"/>.
        /// </summary>
        [FieldOffset(0x8E)] public byte ModRmReg;

        /// <summary>
        /// True when the current instruction decoded a MEMORY operand (ModR/M
        /// mod != 3); false for register-direct operands and instructions with
        /// no ModR/M. Set by <c>ModRm.Decode</c>, reset at the top of
        /// <see cref="Cpu8086.ExecuteOne"/>. The central timing path selects the
        /// register-form vs memory-form slot from this — it must NOT infer the
        /// form from <see cref="EaCycles"/>, because the effective-address cost
        /// is legitimately 0 for some operands on the 80286+ (its EA model is
        /// near-free). One of the fields reset together (<see cref="PrefixFields"/>).
        /// </summary>
        [FieldOffset(0x46)] public bool MemoryOperand;

        /// <summary>
        /// True when illegal operand-FORM encodings raise #UD (invalid opcode,
        /// INT 6) instead of executing as the 8086/8088 did. The 80186
        /// introduced the #UD exception; the 8086/8088 have NO #UD and either
        /// executed these encodings or treated them as undefined no-ops.
        /// Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c> at
        /// construction and on reset (true for 80186+). Gates:
        ///  - LES / LDS / LEA with a register source (ModR/M mod == 11).
        ///  - Group-5 far CALL (FF /3) / far JMP (FF /5) with a register operand.
        /// (MOV CS is gated separately by <see cref="MovToCsRaisesUd"/> — it
        /// became illegal only on the 80286, not the 80186.) Lives in the
        /// 0xD2..0xD3 gap between <see cref="EsAccess"/> and <see cref="SsBase"/>
        /// (the 0x8E/0x8F shadow-gap slots are taken by the decode-timing
        /// fields ModRmReg / MemoryOperand).
        /// </summary>
        [FieldOffset(0xD2)] public bool IllegalFormRaisesUd;

        /// <summary>
        /// True when <c>MOV CS, r/m</c> (opcode 0x8E with the reg field == 1)
        /// raises #UD. <c>MOV CS</c> was a valid (undocumented) instruction on
        /// the 8086 / 8088 AND the 80186 — it loaded CS; Intel made it #UD
        /// starting with the 80286 (when segment-load semantics were formalised
        /// for protected mode). Latched true for 80286+ ONLY, distinct from
        /// <see cref="IllegalFormRaisesUd"/> (80186+).
        /// </summary>
        [FieldOffset(0xD3)] public bool MovToCsRaisesUd;

        // ─── DR0..DR7 — Debug Registers (80386+) ───────────────────────

        /// <summary>Debug Register 0 — linear address breakpoint 0.</summary>
        [FieldOffset(0x90)] public uint DR0;
        /// <summary>Debug Register 1 — linear address breakpoint 1.</summary>
        [FieldOffset(0x94)] public uint DR1;
        /// <summary>Debug Register 2 — linear address breakpoint 2.</summary>
        [FieldOffset(0x98)] public uint DR2;
        /// <summary>Debug Register 3 — linear address breakpoint 3.</summary>
        [FieldOffset(0x9C)] public uint DR3;
        /// <summary>Debug Register 4 — aliases DR6 unless CR4.DE = 1 (then #UD). Reserved on 80386.</summary>
        [FieldOffset(0xA0)] public uint DR4;
        /// <summary>Debug Register 5 — aliases DR7 unless CR4.DE = 1 (then #UD). Reserved on 80386.</summary>
        [FieldOffset(0xA4)] public uint DR5;
        /// <summary>Debug Register 6 — debug-status. B0..B3 set on breakpoint match, BD/BS/BT for INT 1 source. Reset value = 0xFFFF0FF0 per Intel SDM Vol 3B §17.2.4.</summary>
        [FieldOffset(0xA8)] public uint DR6;
        /// <summary>Debug Register 7 — debug-control. L0..L3, G0..G3 enables; R/W and LEN fields per breakpoint. Reset value = 0x00000400 per Intel SDM Vol 3B §17.2.4.</summary>
        [FieldOffset(0xAC)] public uint DR7;

        // ─── Shadow segment descriptors (parsed Base / Limit / Access) ──
        //
        // Real silicon parses each selector ONCE on segment-register load
        // and caches the decoded descriptor in a hidden register. Every
        // subsequent memory access reads the cached Base / Limit / Access
        // directly — no GDT walk per access. We mirror that: a 12-byte
        // shadow per segment (Base32 + Limit32 + Access16 + pad16), six
        // segments × 12 = 72 bytes occupying 0xB0..0xF7. The
        // ProtectedModeSegmenter (Phase C-5) reads these on every access;
        // segment-load instructions (MOV seg,r/m; POP seg; far branches;
        // LDS/LES/LFS/LGS/LSS; task switch) write them after the GDT/LDT
        // walk.
        //
        // In real mode the segmenter ignores these and uses (selector<<4)
        // directly, so the shadows are inert. They are zero on reset and
        // remain zero until protected mode is entered.

        /// <summary>CS shadow descriptor base.</summary>
        [FieldOffset(0xB0)] public uint CsBase;
        /// <summary>CS shadow descriptor byte limit (G-bit expanded).</summary>
        [FieldOffset(0xB4)] public uint CsLimit;
        /// <summary>CS shadow descriptor access-rights byte + parsed flags.</summary>
        [FieldOffset(0xB8)] public ushort CsAccess;

        /// <summary>
        /// True when the CPU has the FS and GS segment registers (80386+).
        /// Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c>. Used by
        /// MOV Sreg (0x8E): segment-register encodings 4 (FS) and 5 (GS) are
        /// valid only on the 80386+; on the 80286 they (and 6 / 7) raise #UD.
        /// Lives in the 0xBA..0xBB gap between <see cref="CsAccess"/> and
        /// <see cref="DsBase"/>.
        /// </summary>
        [FieldOffset(0xBA)] public bool HasFsGs;

        /// <summary>DS shadow descriptor base.</summary>
        [FieldOffset(0xBC)] public uint DsBase;
        /// <summary>DS shadow descriptor byte limit (G-bit expanded).</summary>
        [FieldOffset(0xC0)] public uint DsLimit;
        /// <summary>DS shadow descriptor access-rights byte + parsed flags.</summary>
        [FieldOffset(0xC4)] public ushort DsAccess;

        /// <summary>
        /// True when a divide-error (#DE, INT 0 from DIV / IDIV / AAM) is a
        /// FAULT that pushes the FAULTING instruction's start IP. The 80286+
        /// model #DE as a fault (restartable); the 8086 / 8088 pushed the IP of
        /// the NEXT instruction (a microcode quirk — the pushed-IP byte differs
        /// from the 286 by exactly the DIV's encoded length). Latched by
        /// <see cref="Cpu8086"/> from its <c>CpuLevel</c> at construction and on
        /// reset (true for 80286+). Lives in the 0xC6..0xC7 gap between
        /// <see cref="DsAccess"/> and <see cref="EsBase"/>.
        /// </summary>
        [FieldOffset(0xC6)] public bool DivideErrorPushesStartIp;

        /// <summary>ES shadow descriptor base.</summary>
        [FieldOffset(0xC8)] public uint EsBase;
        /// <summary>ES shadow descriptor byte limit (G-bit expanded).</summary>
        [FieldOffset(0xCC)] public uint EsLimit;
        /// <summary>ES shadow descriptor access-rights byte + parsed flags.</summary>
        [FieldOffset(0xD0)] public ushort EsAccess;

        /// <summary>SS shadow descriptor base.</summary>
        [FieldOffset(0xD4)] public uint SsBase;
        /// <summary>SS shadow descriptor byte limit (G-bit expanded).</summary>
        [FieldOffset(0xD8)] public uint SsLimit;
        /// <summary>SS shadow descriptor access-rights byte + parsed flags.</summary>
        [FieldOffset(0xDC)] public ushort SsAccess;

        /// <summary>
        /// True when the BCD adjust instructions (DAA / DAS / AAA / AAS) use
        /// the Intel-standard adjust producing the architectural AX result of
        /// the 80286+, rather than the AMD-D8088 quirk the 8086/8088 path
        /// reproduces. The differences are:
        ///  - AAA / AAS: the 80286 adds / subtracts <c>0x106</c> to the whole
        ///    AX (so a carry/borrow out of AL+6 / AL-6 propagates into AH); the
        ///    8088 adjusts AL (byte) and AH (±1) separately, dropping that carry.
        ///  - DAA / DAS: the 80286 second-step compare is the documented
        ///    <c>old_AL &gt; 0x99 OR old_CF</c>; the 8088 path uses the
        ///    AF-dependent 0x9F-boundary quirk.
        /// Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c> (true for
        /// 80286+). Lives in the 0xDE..0xDF gap between <see cref="SsAccess"/>
        /// and <see cref="FsBase"/>.
        /// </summary>
        [FieldOffset(0xDE)] public bool BcdStandardAdjust;

        /// <summary>FS shadow descriptor base (80386+).</summary>
        [FieldOffset(0xE0)] public uint FsBase;
        /// <summary>FS shadow descriptor byte limit (80386+).</summary>
        [FieldOffset(0xE4)] public uint FsLimit;
        /// <summary>FS shadow descriptor access-rights byte (80386+).</summary>
        [FieldOffset(0xE8)] public ushort FsAccess;

        /// <summary>
        /// True when a LOCK prefix on an instruction that cannot be locked
        /// raises #UD. LOCK is legal only on a read-modify-write to a MEMORY
        /// destination from a fixed set (ADD/ADC/AND/OR/SBB/SUB/XOR, NOT/NEG,
        /// INC/DEC, BTS/BTR/BTC, XCHG, and the 80486 XADD/CMPXCHG); LOCK on
        /// anything else — or on a register-destination form — is #UD. The
        /// 8086/8088/80186/80286 accept (and merely assert the bus lock for)
        /// any real-mode LOCK; the 80386+ enforce the validity check (verified:
        /// gating at 80286 regressed the 286 real-mode corpus, which does NOT
        /// #UD an invalid LOCK). Latched by
        /// <see cref="Cpu8086"/> from its <c>CpuLevel</c> (true for 80386+).
        /// Lives in the 0xEA..0xEB gap between <see cref="FsAccess"/> and
        /// <see cref="GsBase"/>.
        /// </summary>
        [FieldOffset(0xEA)] public bool LockUdChecks;

        /// <summary>
        /// Which rule sets the officially "undefined" CF/PF/AF/ZF/SF/OF after a
        /// successful unsigned DIV. Latched by <see cref="Cpu8086"/> from its
        /// <c>CpuLevel</c> at construction and on reset:
        /// <list type="bullet">
        ///   <item><description><c>0</c> — 8086 / 8088 / 80186: flags left as they were. This is NOT what the
        ///   8088 does (its measured flags fit neither rule below); open defect in Nuget/BUGS.md.</description></item>
        ///   <item><description><c>1</c> — 80286 rule (see <c>InstructionsMulDiv.SetDivFlags286</c>).</description></item>
        ///   <item><description><c>2</c> — 80386 / 80486 rule (see <c>InstructionsMulDiv.SetDivFlags386</c>).</description></item>
        /// </list>
        /// Lives in the last byte of the 0xEA..0xEB gap.
        /// </summary>
        [FieldOffset(0xEB)] public byte DivFlagsRule;

        /// <summary>GS shadow descriptor base (80386+).</summary>
        [FieldOffset(0xEC)] public uint GsBase;
        /// <summary>GS shadow descriptor byte limit (80386+).</summary>
        [FieldOffset(0xF0)] public uint GsLimit;
        /// <summary>GS shadow descriptor access-rights byte (80386+).</summary>
        [FieldOffset(0xF4)] public ushort GsAccess;

        /// <summary>
        /// Reserved-bit baseline OR-ed into the packed FLAGS word by
        /// <see cref="FlagCompute.PackFlags"/>. Captures the silicon-specific
        /// behaviour of the always-1 / always-0 reserved bits: 8086 / 80186
        /// force bits 12–15 to 1 (baseline <c>0xF002</c>), whereas 80286 and
        /// later leave bit 15 at 0 and bits 12–14 (IOPL / NT) reflecting their
        /// real value (baseline <c>0x0002</c> — only the always-1 bit 1).
        /// Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c> at
        /// construction and on reset. A value of 0 means "unset" and
        /// <see cref="FlagCompute.PackFlags"/> falls back to the 8086 baseline,
        /// preserving behaviour for any state constructed without a CPU.
        /// </summary>
        [FieldOffset(0xF6)] public ushort FlagsBaseline;

        /// <summary>
        /// Real-mode linear-address mask applied after the (seg &lt;&lt; 4) + off
        /// computation. Captures the silicon's physical address-bus width:
        /// 8086 / 80186 wrap at 1 MB (<c>0x000FFFFF</c>, 20-bit), the 80286 has
        /// a 24-bit bus (<c>0x00FFFFFF</c> — real-mode addresses above 1 MB do
        /// NOT wrap, the basis of the HMA / "unreal-mode" range), and 80386+
        /// expose the full 32 bits (<c>0xFFFFFFFF</c>). Latched by
        /// <see cref="Cpu8086"/> from its <c>CpuLevel</c> at construction and on
        /// reset. A value of 0 means "unset" and the inline fast paths fall back
        /// to the 20-bit mask, preserving behaviour for a state built without a
        /// CPU. The machine's A20 gate (when modelled) further constrains this.
        /// </summary>
        [FieldOffset(0xF8)] public uint RealModeAddressMask;

        /// <summary>
        /// Selects the meaning of the Group-2 shift/rotate <c>reg=6</c>
        /// encoding (opcodes <c>0xC0/0xC1/0xD0..0xD3</c>). On 8086 / 8088 it is
        /// the undocumented SETMO / SETMOC (set-minus-one); on 80186 and later
        /// it is SAL — an exact alias of SHL (<c>reg=4</c>). Latched by
        /// <see cref="Cpu8086"/> from its <c>CpuLevel</c> at construction and on
        /// reset (true for 80186+). Verified against SingleStepTests/80286
        /// (<c>C0.6 / C1.6 / D0.6 / D1.6 / D2.6 / D3.6</c>).
        /// </summary>
        [FieldOffset(0xFC)] public bool ShiftReg6IsSal;

        /// <summary>
        /// Mask applied to the Group-2 shift/rotate-by-CL count (opcodes
        /// <c>0xD2/0xD3</c>). 8086 / 8088 do NOT mask the count — the full
        /// 8-bit CL is used (<c>0xFF</c>); 80186 and later mask the count to 5
        /// bits, i.e. modulo 32 (<c>0x1F</c>), so e.g. <c>CL=32</c> is a no-op.
        /// Latched by <see cref="Cpu8086"/> from its <c>CpuLevel</c> at
        /// construction and on reset. The <c>0xC0/0xC1</c> shift-by-imm8 forms
        /// are 80186+ only and already mask to 5 bits at the fetch site.
        /// Verified against SingleStepTests/80286 (<c>D2.x / D3.x</c>).
        /// </summary>
        [FieldOffset(0xFD)] public byte ShiftCountMask;

        /// <summary>
        /// Logical IP of the instruction currently being decoded — captured at
        /// the top of <see cref="Cpu8086.ExecuteOne"/> BEFORE the prefix loop
        /// advances IP, so it points at the first prefix / opcode byte. Used by
        /// fault delivery (e.g. BOUND's #BR and the BOUND register-form #UD) to
        /// push the faulting-instruction address on the stack — x86 faults
        /// (unlike traps such as INT n) save the address of the instruction
        /// that faulted, not the address of the next one.
        /// Phase 1 of the 32-bit-EIP work (2026-09-06): this is now the LOW
        /// HALF of <see cref="InstructionStartEip"/> at the same offset
        /// (0x134), exactly like <see cref="IP"/> aliases the low half of
        /// <see cref="EIP"/>. Readers that only care about 16-bit code keep
        /// working unchanged; 32-bit code must use the wide twin. The old
        /// slot at 0xFE is free again.
        /// </summary>
        [FieldOffset(0x134)] public ushort InstructionStartIp;

        /// <summary>
        /// Full 32-bit EIP of the instruction currently being decoded — the
        /// wide twin of <see cref="InstructionStartIp"/> (same offset, 0x134).
        /// Captured at the top of <see cref="Cpu8086.ExecuteOne"/> before the
        /// prefix loop advances EIP. Every fault rewind (<c>RaiseFault</c>,
        /// #UD, #DE, BOUND, the max-instruction-length #GP) restores
        /// <see cref="EIP"/> from this so a fault in a flat 32-bit code segment
        /// pushes the full 32-bit faulting address, not a 16-bit truncation.
        /// Intel SDM Vol 3A §6.5: a fault's return pointer is the faulting
        /// instruction. dosbox-x analogue: <c>SAVEIP</c> restoring
        /// <c>reg_eip</c> in the exception path.
        /// </summary>
        [FieldOffset(0x134)] public uint InstructionStartEip;

        /// <summary>
        /// High half of the wrap mask applied to every EIP advance
        /// (<c>EIP = (EIP + n) &amp; (EipMask16 | EipMaskHigh)</c>):
        /// <c>0</c> while the code segment is 16-bit (real mode, V86, 16-bit
        /// protected mode, every pre-386 part — IP wraps at 64 KB) and
        /// <c>0xFFFF0000</c> in a 32-bit code segment (CS descriptor D bit
        /// set, protected mode, 80386+ — EIP wraps at 4 GB). Stored as the
        /// HIGH half rather than the whole mask so that the all-zero default
        /// of a freshly constructed <see cref="CpuState8086"/> (unit tests that
        /// build the struct by hand without a <see cref="Cpu8086"/>) means
        /// "16-bit", the behaviour every such test was written against.
        /// Recomputed by <see cref="RefreshEipMask"/> on every CS shadow store
        /// and on every CR0 change, and again at the top of each instruction
        /// (cheap: one compare + one store) so a test that writes
        /// <c>CsAccess</c> straight into the shadow cannot leave a stale mask
        /// behind. Intel SDM Vol 1 §3.6 (D flag selects 16/32-bit code);
        /// dosbox-x: <c>cpu.code.big = cs_desc.Big()</c> on every CS load
        /// (cpu.cpp).
        /// </summary>
        [FieldOffset(0x138)] public uint EipMaskHigh;

        // ─── Shadow-descriptor selector tags (Phase 1b, 2026-09-06) ─────
        //
        // The selector value each hidden descriptor (CsBase/CsLimit/...,
        // DsBase/..., ...) was loaded FROM. Silicon has no such tag — the
        // hidden part is always valid because nothing but a segment load
        // can change the visible selector. Our state struct is different:
        // unit tests, the corpus harnesses and the debugger register
        // setters poke `State.CS = x` straight into the selector field
        // (134 sites across the repo; see the design note above the
        // segment-register properties in Intel8086Registers.cs). Before
        // Phase 1b that was harmless in real mode, since every real-mode
        // address was computed as `selector << 4`. Now that 80386+ real
        // mode addresses through the cached base (so the base survives a
        // CR0.PE clear until CS is reloaded — the way real silicon and
        // both dosbox-x `Segs.phys[]` and MAME `m_sreg[].base` behave),
        // a poked selector would otherwise be paired with a stale base.
        // The tag lets the real-mode address path tell the two apart with
        // one compare: `selector == tag` means the hidden part belongs to
        // this selector and is used as is; anything else means the
        // selector was written behind the loader's back, and the address
        // falls back to `selector << 4` with a 64 KB limit — exactly what
        // a real-mode load of that selector would have produced.
        //
        // Six ushorts at 0x13C..0x147, past every earlier field (0x138 +
        // 4 = 0x13C is the first free byte; REMAINING-WORK §X.1: verify an
        // offset is unused before adding one).

        /// <summary>Selector the CS shadow descriptor was loaded from (see the block comment above; Phase 1b).</summary>
        [FieldOffset(0x13C)] public ushort CsShadowSelector;

        /// <summary>Selector the DS shadow descriptor was loaded from (Phase 1b).</summary>
        [FieldOffset(0x13E)] public ushort DsShadowSelector;

        /// <summary>Selector the ES shadow descriptor was loaded from (Phase 1b).</summary>
        [FieldOffset(0x140)] public ushort EsShadowSelector;

        /// <summary>Selector the SS shadow descriptor was loaded from (Phase 1b).</summary>
        [FieldOffset(0x142)] public ushort SsShadowSelector;

        /// <summary>Selector the FS shadow descriptor was loaded from (Phase 1b).</summary>
        [FieldOffset(0x144)] public ushort FsShadowSelector;

        /// <summary>Selector the GS shadow descriptor was loaded from (Phase 1b).</summary>
        [FieldOffset(0x146)] public ushort GsShadowSelector;

        /// <summary>
        /// ESP at the start of the instruction being executed, captured next to
        /// <see cref="InstructionStartEip"/> at the top of <see cref="Cpu8086.ExecuteOne"/>.
        /// A fault thrown in the middle of the instruction puts it back before the fault is
        /// delivered, so a PUSH or CALL whose stack write faults (a copy-on-write page after
        /// fork, say) is restarted with the stack it started with. 80386 Programmer's
        /// Reference Manual (1986) §9.8 and §9.8.12. Offset 0x174: the last of the eight registers
        /// that <see cref="SaveRestartState"/> copies as one block.
        /// </summary>
        [FieldOffset(0x174)] public uint InstructionStartEsp;

        /// <summary>
        /// The address bits the board's A20 line takes away from every PHYSICAL address the
        /// processor puts on the bus: 0 while the line is high (the default), 0x00100000 while
        /// the board holds it low.
        /// </summary>
        /// <remarks>
        /// On the IBM PC/AT the gate is an AND on address line 20 between the processor and the
        /// rest of the board, driven by the 8042 output port bit 1 (IBM PC AT Technical
        /// Reference, keyboard controller output port) and, on later boards, port 92h bit 1.
        /// The i486 has the same gate as an input pin, A20M#: "When asserted, the i486 CPU
        /// masks physical address bit 20 (A20)" (i486 Microprocessor data sheet, pin
        /// descriptions). Either way it acts on the physical address after segmentation and
        /// paging, never on the linear address, so it is applied where a physical address
        /// leaves the processor: the real-mode address, the protected-mode translator's
        /// result, the page-table reads and writes, and the processor's own reads of its
        /// tables. Set by <see cref="Cpu8086.SetA20Line"/>; a processor reset does not change
        /// it, because the line belongs to the board. Offset 0x14C was the first free slot
        /// after <see cref="InstructionStartEsp"/> (0x148).
        /// </remarks>
        [FieldOffset(0x14C)] public uint A20ClearMask;

        /// <summary>
        /// Non-zero when the instruction now running took its branch: a conditional jump, JCXZ
        /// or JECXZ, LOOP, LOOPE or LOOPNE that went to its target, an INTO that raised its
        /// interrupt, or a SALC run with carry set (the real 8086, 8088 and 80286 take a
        /// different time on that path; measured, see the SALC label).
        /// </summary>
        /// <remarks>
        /// Cleared before each instruction by <see cref="Cpu8086.ExecuteOne"/> and set by those
        /// handlers. The instruction loop then charges the label's taken cost
        /// (<see cref="CycleTiming.CyclesAttribute.Taken"/>) instead of its not-taken cost. The
        /// manuals print the two as a pair, for example "7,noj=3" for Jcc on the 80286 (80286
        /// PRM 1987, page B-54) and "7+m,3" on the 80386 (80386 PRM 1986, Jcc). One of the
        /// fields reset together (<see cref="PrefixFields"/>).
        /// </remarks>
        [FieldOffset(0x47)] public byte BranchTaken;

        /// <summary>
        /// True when the REP string instruction now running stopped after one repetition with
        /// more left to do: CX / ECX is not zero (and, for REPE / REPNE CMPS and SCAS, the
        /// condition still holds).
        /// </summary>
        /// <remarks>
        /// <para>Cleared before each instruction by <see cref="Cpu8086.ExecuteOne"/> and set by
        /// the string handlers. ExecuteOne then puts EIP back on the first prefix byte of the
        /// instruction, so the next boundary sees the same REP instruction again, with the
        /// registers set for the next repetition.</para>
        /// <para>Why the string stops after every repetition: 80386 PRM (1986), REP
        /// (386INTEL.PT2 lines 8311-8331), "The precise action for each iteration is as
        /// follows: ... 2. Check CX. If it is zero, exit the iteration ... 3. Acknowledge any
        /// pending interrupts. 4. Perform the string operation once."; and section 9.2
        /// (386INTEL.PT1 lines 7808-7812): "When the repeat prefix is used to repeat a string
        /// instruction, interrupts and exceptions may occur between repetitions." The machine
        /// moves its chips on by the cycles of each <see cref="Cpu8086.ExecuteOne"/> call
        /// only, so an interrupt can only become pending BETWEEN two calls. Until 2026-11-20
        /// every repetition ran inside one call, the chips stood still for the whole string,
        /// and the timer interrupt waited until it was done (BUGS.md row "x86 CPU: REP string
        /// instructions take no interrupt between repetitions").</para>
        /// <para>One of the fields reset together (<see cref="ProgressFields"/>).</para>
        /// </remarks>
        [FieldOffset(0x4A)] public bool RepPaused;

        /// <summary>
        /// True when the instruction at CS:EIP is a REP string instruction that stopped after a
        /// repetition (<see cref="RepPaused"/>) and has not been interrupted since: the next
        /// <see cref="Cpu8086.ExecuteOne"/> goes on with it.
        /// </summary>
        /// <remarks>
        /// <para>Used for the clock count only. The manuals print a REP string instruction as
        /// a start cost plus a cost per repetition ("5+4*(E)CX" for REP MOVS on the 80386,
        /// 386INTEL.PT2 line 8217); a string done in several calls pays the start cost in the
        /// first and only the repetitions in the others, so the total is what the manual
        /// prints. The instruction bytes are not fetched again either, so the later calls
        /// pay no fetch cost and no segment-override cost.</para>
        /// <para>Cleared when an interrupt or exception is taken in between, or when a
        /// repetition faults: the processor then starts the instruction again from its first
        /// byte after the handler's IRET, and that start pays the start cost again.</para>
        /// <para>One of the fields looked at together (<see cref="BoundaryFields"/>).</para>
        /// </remarks>
        [FieldOffset(0x1C9)] public bool RepContinuing;

        /// <summary>
        /// The number of repetitions a REP-prefixed string instruction has done so far in the
        /// instruction now running (MOVS, STOS, LODS, CMPS, SCAS, INS, OUTS).
        /// </summary>
        /// <remarks>
        /// Cleared before each instruction by <see cref="Cpu8086.ExecuteOne"/> and counted up
        /// once per repetition where the handler decrements CX or ECX. The instruction loop then
        /// charges the label's REP cost: <see cref="CycleTiming.CyclesAttribute.Repeated"/> plus
        /// this count times <see cref="CycleTiming.CyclesAttribute.PerRepeat"/>, as the manuals
        /// print it, for example "5+4*CX" for REP MOVS on the 80286 (80286 PRM 1987, page B-92).
        /// For REPE and REPNE it is the "N" of the manuals, the repetitions actually done.
        /// Offset 0x154, before <see cref="RestartEax"/>.
        /// </remarks>
        [FieldOffset(0x154)] public uint RepeatCount;

        /// <summary>
        /// The general registers (ESP apart, which <see cref="InstructionStartEsp"/> keeps) and
        /// the flags as they were when the instruction now running began, or, inside a REP
        /// string instruction, when its current repetition began.
        /// </summary>
        /// <remarks>
        /// <para>Saved by <see cref="SaveRestartState"/> at the top of
        /// <see cref="Cpu8086.ExecuteOne"/> and again after each completed repetition of a REP
        /// string instruction; put back by <see cref="RestoreRestartState"/> when the
        /// instruction faults, before the fault is delivered (so the FLAGS it pushes are the old
        /// ones too). i486 Programmer's Reference Manual (1992), section 9.2 (486prm.txt lines
        /// 9979-9988): "If the instruction has a repeat prefix, transfer takes place at the end
        /// of the current iteration with the registers set to execute the next iteration. But
        /// if the exception is a fault, the processor registers are restored to the state they
        /// held before execution of the instruction began. This permits instruction
        /// restart."</para>
        /// <para>Until 2026-11-10 only EIP and ESP were put back. An instruction that changed
        /// a register or a flag before its memory write faulted kept the change, and the
        /// restarted instruction computed a different result: XADD to memory had already
        /// loaded the register, ADC to memory had already replaced CF
        /// (FaultRestoresRegistersTests). Offsets from 0x158, in the
        /// order of <see cref="EAX"/> to <see cref="ESP"/>, so they are copied as one block.</para>
        /// </remarks>
        [FieldOffset(0x158)] public uint RestartEax;
        /// <summary>ECX at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x160)] public uint RestartEcx;
        /// <summary>EDX at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x164)] public uint RestartEdx;
        /// <summary>EBX at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x15C)] public uint RestartEbx;
        /// <summary>EBP at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x170)] public uint RestartEbp;
        /// <summary>ESI at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x168)] public uint RestartEsi;
        /// <summary>EDI at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x16C)] public uint RestartEdi;
        /// <summary>
        /// The eight flag bytes <see cref="CF"/> to <see cref="DF"/> (0x34 to 0x3B) at the
        /// restart point, copied as one 8-byte word (see <see cref="RestartEax"/>).
        /// </summary>
        [FieldOffset(0x178)] public ulong RestartFlags;
        /// <summary><see cref="OF"/> (0x3C) at the restart point (see <see cref="RestartEax"/>).</summary>
        [FieldOffset(0x180)] public bool RestartOf;

        /// <summary>
        /// Set by every fault raised while the current instruction runs (Instructions.RaiseFault,
        /// whether the fault was thrown or raised in place, as the divide error is); cleared at
        /// the start of each instruction by Cpu8086.ExecuteOne.
        /// </summary>
        /// <remarks>
        /// The single-step trap is taken only after an instruction that was executed, and a
        /// faulting instruction was not (i486 PRM 1992, section 11.3.1.4). INT n, INT 3 and INTO
        /// do not set it: they complete, and a step over INT n traps at the first instruction
        /// of its handler.
        /// </remarks>
        [FieldOffset(0x49)] public bool FaultRaisedThisInstruction;

        /// <summary>
        /// How the ModR/M byte of the instruction gave its operand; only of use together with
        /// <see cref="MemoryOperand"/>, as an instruction without a ModR/M byte leaves it as it was.
        /// </summary>
        [FieldOffset(0x148)] public CycleTiming.AddressForm AddressForm;
        /// <summary>
        /// The general registers the last instruction wrote, one bit each in the order of the ModR/M
        /// byte (<see cref="CycleTiming.ExtraClocks486"/>). Kept on the 486 only.
        /// </summary>
        [FieldOffset(0x149)] internal byte WrittenRegisters;
        /// <summary>
        /// The clocks of the last instruction after its first one, up to 255, in which the decoder can
        /// take the next instruction's prefixes. Kept on the 486 only.
        /// </summary>
        [FieldOffset(0x14A)] internal byte SpareClocks;

        // ────────────────────────────────────────────────────────────────
        //   The 80486 code block being fetched from (MemoryAccess.FetchInstruction).
        //
        //   The i486 does not fetch single instruction bytes: it prefetches aligned
        //   16-byte blocks, and a jump or call fetches the whole block holding the
        //   destination (i486 PRM 1992, section 2.3, 486prm.txt lines 2624-2633). The
        //   prefetch unit is emptied whenever the next instruction is not in sequence:
        //   jumps, task switches, exceptions and interrupts (i486 Hardware Reference
        //   Manual 1990, section 2.4). So the block's address goes through the
        //   segment and page translation once, and the following bytes of the same
        //   block are read from it until the block runs out or the processor jumps.
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// The EIP of the next byte of the current code block; a fetch at any other EIP leaves
        /// the block.
        /// </summary>
        [FieldOffset(0x184)] internal uint FetchBlockNextEip;
        /// <summary>
        /// The physical address of the next byte of the current code block.
        /// </summary>
        [FieldOffset(0x188)] internal uint FetchBlockNextPhysical;
        /// <summary>
        /// The physical address space the current code block was translated into.
        /// </summary>
        [FieldOffset(0x18C)] internal int FetchBlockSpace;
        /// <summary>
        /// The code segment base the current code block was translated with.
        /// </summary>
        [FieldOffset(0x190)] internal uint FetchBlockCsBase;
        /// <summary>
        /// Bytes of the current code block not fetched yet and inside the code segment
        /// limit; 0 means there is no block and the next fetch translates.
        /// </summary>
        [FieldOffset(0x194)] internal uint FetchBlockBytesLeft;

        /// <summary>
        /// The page table of the board's memory decoder, which a memory read on the flat bus
        /// takes plain memory from straight while the bus says that is the same as a bus read
        /// (<see cref="RetroCore.SystemBus.PagedMemoryWindow"/>); null when the
        /// machine gave none, and every read goes through <see cref="Bus"/>. Set by the machine
        /// (the 486 PC/AT board with the CS4031 chipset). Reference field, after the value fields
        /// above and pointer-aligned, per the Explicit-layout rules.
        /// </summary>
        [FieldOffset(0x198)] public RetroCore.SystemBus.PagedMemoryWindow? PagedMemory;

        /// <summary>
        /// The floating-point unit fitted to the processor (the i486 DX's on-chip unit), or null
        /// when there is none (the 486 SX, a 386 without an 80387): ESC instructions then behave
        /// as on a processor with no math unit. Set by <see cref="Cpu8086.FitMathUnit"/>.
        /// Reference field, pointer-aligned after the one above, per the Explicit-layout rules.
        /// </summary>
        [FieldOffset(0x1A0)] public RetroCore.CPU.Intelx86.MathUnit.X87MathUnit? FloatUnit;

        /// <summary>
        /// The EIP just past a REP string instruction stopped between two repetitions
        /// (<see cref="RepPaused"/>), saved before EIP goes back to its first prefix byte.
        /// </summary>
        /// <remarks>
        /// The next call goes on with the instruction without fetching its bytes again
        /// (<see cref="RepContinuing"/>) and starts from this EIP, so the instruction keeps the
        /// length it had. Offset 0x1A8, after the reference at 0x1A0.
        /// </remarks>
        [FieldOffset(0x1A8)] public uint RepEndEip;

        /// <summary>
        /// The 486's cache and write buffers, with the clocks they make it wait; null on the other
        /// processors and on a board that does not say how long its memory takes
        /// (<see cref="Cpu8086.MemoryBusTiming"/>). Reference field, pointer-aligned, per the
        /// Explicit-layout rules.
        /// </summary>
        [FieldOffset(0x1B0)] internal CycleTiming.MemoryClock486? MemoryClock;

        // ── The bytes of that code block ───────────────────────────────
        //   A write into the block being executed is not seen before the prefetch unit is emptied:
        //   "if the instruction was prefetched before the write, the old version of the instruction
        //   could be the one executed. To prevent this, flush the instruction prefetch unit by coding a
        //   jump instruction" (i486 PRM 1990, section 12.2.3, page 12-3). The chip's queue holds two
        //   blocks (Embedded Intel486 Developer's Manual 273021-001, section 3.3); one is kept here, so
        //   a write into the block after the current one is always seen, where on the chip that depends
        //   on whether the bus had time to fetch it.

        /// <summary>
        /// The first eight bytes of the current code block, the lowest address in the low 8 bits, as the
        /// prefetch unit took them from memory.
        /// </summary>
        [FieldOffset(0x1B8)] internal ulong FetchBlockLow;
        /// <summary>
        /// The second eight bytes, right after <see cref="FetchBlockLow"/>.
        /// </summary>
        [FieldOffset(0x1C0)] internal ulong FetchBlockHigh;
        /// <summary>
        /// True when the bytes of the block are held and nothing sees them being read; false when each
        /// fetch also goes over the bus (<see cref="MemoryAccess"/>, <c>FetchSeen</c>).
        /// </summary>
        [FieldOffset(0x14B)] internal bool FetchBlockIsHeld;

        // ────────────────────────────────────────────────────────────────
        //   Reference fields — non-overlapping per Explicit-layout rules.
        //   IntPtr-sized slot per reference; 0x100 base leaves padding
        //   above the Phase C system-register block at 0x58..0xFF.
        // ────────────────────────────────────────────────────────────────

        /// <summary>
        /// The bus for the program's data on the flat-bus fallback path: <see cref="Bus"/>, or the object that stands
        /// in front of it while a debugger watches the data (<see cref="Cpu8086.WatchLogicalAccesses"/>).
        /// </summary>
        [FieldOffset(0x100)] internal ISystemBus DataBus;

        // The machine's bus itself; the property Bus reads it.
        [FieldOffset(0x1D0)] private ISystemBus _machineBus;

        /// <summary>
        /// System bus for the flat-bus fallback path and IN/OUT port access. Setting it sets
        /// <see cref="DataBus"/> too.
        /// </summary>
        public ISystemBus Bus
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly get => _machineBus;
            set
            {
                _machineBus = value;
                DataBus = value;
            }
        }

        /// <summary>
        /// Pluggable address translator. For 8086 real-mode this points at
        /// <see cref="Translation.RealModeSegmenter"/>; for a future 80286
        /// protected-mode follow-up it would point at a
        /// <c>ProtectedModeSegmenter</c> consulting LDT / GDT descriptors.
        /// Wired by <see cref="Cpu8086"/> at construction time.
        /// </summary>
        [FieldOffset(0x108)] public IAddressTranslator? Translator;

        /// <summary>
        /// Concrete-typed SystemBus reference for post-translation dispatch.
        /// Required when <see cref="Translator"/> is non-null. Kept as the
        /// concrete <c>RetroCore.SystemBus.SystemBus</c> type
        /// so <c>ReadPhysical</c> / <c>WritePhysical</c> — which are
        /// <c>AggressiveInlining</c>-decorated — fold into the hot path as
        /// direct calls.
        /// </summary>
        [FieldOffset(0x110)] public RetroCore.SystemBus.SystemBus? PhysicalBus;

        /// <summary>
        /// Reference to the per-<see cref="Cpu8086"/>-instance opcode
        /// dispatch table. Wired by <see cref="Cpu8086"/> at construction
        /// time. Reachable from <c>ref CpuState8086</c>-only handlers so
        /// that the <c>0x0F</c> two-byte escape handler (which lives on
        /// the table itself) can chain into the per-instance
        /// <c>Secondary</c> array without needing a back-reference to the
        /// owning <see cref="Cpu8086"/>. Reference field, so non-
        /// overlapping with the value-type fields above per the Explicit-
        /// layout rules.
        /// </summary>
        [FieldOffset(0x118)] internal DispatchTable? DispatchTable;

        /// <summary>
        /// Phase C-5 (2026-05-18) — back-reference to the owning Cpu8086
        /// instance. Reachable from <c>ref CpuState8086</c>-only handlers
        /// so that the <c>MOV CR0, r32</c> and <c>LMSW</c> handlers can
        /// invoke <see cref="Cpu8086.OnCr0Changed"/> after writing the
        /// new CR0 value — the helper inspects CR0.PE and swaps
        /// <see cref="Translator"/> between the real-mode and protected-
        /// mode segmenters. Reference field, non-overlapping per the
        /// Explicit-layout rules.
        /// </summary>
        [FieldOffset(0x120)] internal Cpu8086? OwningCpu;

        // ════════════════════════════════════════════════════════════════
        //   Phase 1 (mode-handling fix, docs/protected-mode.md) —
        //   80286+ system / 80386+ extended EFLAGS fields + the single mode
        //   authority. Placed as a contiguous COLD block after the reference
        //   slots (0x128+) so they never displace the hot register/flag area.
        //   The nine arithmetic bools at 0x34..0x3C remain the source of truth;
        //   these are the rarely-changing SYSTEM bits (written only by
        //   POPF/IRET/INT/task-switch), so plain fields cost nothing hot-path.
        // ════════════════════════════════════════════════════════════════

        /// <summary>
        /// I/O privilege level (EFLAGS bits 12-13, value 0-3) — 80286+. Gates
        /// CLI/STI/IN/OUT and (with CPL) the POPF/IRET IF/IOPL write mask.
        /// Forced 0 on 8086/80186 (those parts force bits 12-15 set on read via
        /// the baseline) and on a 80286 in real mode.
        /// </summary>
        [FieldOffset(0x128)] public byte Iopl;

        /// <summary>Nested-task flag (EFLAGS bit 14) — 80286+. Set on a CALL through a task gate / interrupt task switch; consulted by IRET to take the task-return path.</summary>
        [FieldOffset(0x129)] public bool Nt;

        /// <summary>Virtual-8086 mode flag (EFLAGS bit 17) — 80386+. Set inside protected mode to run an 8086 task; pins CPL to 3 and selects real-mode-style segment bases (still paged).</summary>
        [FieldOffset(0x12A)] public bool Vm;

        /// <summary>Resume flag (EFLAGS bit 16) — 80386+. Suppresses an instruction-breakpoint debug fault for one instruction; cleared in the PUSHFD image.</summary>
        [FieldOffset(0x12B)] public bool Rf;

        /// <summary>Alignment-check flag (EFLAGS bit 18) — 80486+. With CR0.AM and CPL 3, an unaligned memory operand raises #AC (vector 17).</summary>
        [FieldOffset(0x12C)] public bool Ac;

        /// <summary>
        /// Canonical "protected mode active" authority (CR0.PE reflected). Set
        /// in exactly one place — the CR0-changed handler — and read everywhere
        /// instead of re-deriving <c>(CR0 &amp; 1)</c> at each site. The
        /// <see cref="Translator"/> swap is kept as a performance mirror of this
        /// flag, never a second source of truth. dosbox-x analogue:
        /// <c>cpu.pmode</c> (cpu.cpp CPU_SET_CRX).
        /// </summary>
        [FieldOffset(0x12D)] public bool Pmode;

        /// <summary>
        /// The owning CPU's <see cref="CpuLevel"/> as a byte, latched by
        /// <see cref="Cpu8086"/> at construction and on reset. Lets the
        /// generation-specific FLAGS rule in
        /// <see cref="FlagCompute.SetFlagsMasked"/> distinguish an 80286 (IOPL/NT
        /// only in protected mode) from an 80386+ (IOPL/NT in real mode too)
        /// without a back-reference to the CPU object on the hot path.
        /// </summary>
        [FieldOffset(0x12E)] public byte Level;

        /// <summary>Virtual Interrupt Flag (EFLAGS bit 19) — 80486+/Pentium VME. STORED ONLY (round-trips through PUSHFD/POPFD); the VME virtual-interrupt behaviour is not modelled (neither MAME nor dosbox-x model it).</summary>
        [FieldOffset(0x12F)] public bool Vif;

        /// <summary>Virtual Interrupt Pending (EFLAGS bit 20) — 80486+/Pentium VME. STORED ONLY — see <see cref="Vif"/>.</summary>
        [FieldOffset(0x130)] public bool Vip;

        /// <summary>Identification flag (EFLAGS bit 21) — 80486+. Software toggles it to probe CPUID support. Writable by POPFD on the 80386+; round-trips through PUSHFD/POPFD.</summary>
        [FieldOffset(0x131)] public bool Id;

        /// <summary>
        /// Phase C-8 (2026-05-18) — a count of CPU faults raised minus IRETs
        /// executed while it is above zero. DIAGNOSTIC ONLY: it decides
        /// nothing. Real-mode interrupts and INT n software interrupts do
        /// NOT touch it — only CPU-raised faults.
        /// <para>
        /// Until 2026-11-02 it also drove escalation: any fault raised while
        /// it was 1 became #DF, and any fault at 2 shut the CPU down. Intel
        /// has no such rule — a double fault is a second exception raised
        /// WHILE THE PROCESSOR IS DELIVERING the first (80386 Programmer's
        /// Reference Manual, interrupt 8; Intel SDM Vol 3A §6.15 Table 6-5),
        /// and that is modelled by <see cref="DeliveringFaultClass"/>. A
        /// fault inside a handler is an ordinary fault. Operating systems
        /// leave fault handlers without an IRET (task switches, a return
        /// to user mode through another path), so the count stays above
        /// zero for good: SCO Xenix 386 and QNX 4 had an ordinary demand
        /// page fault promoted to #DF and then to a shutdown.
        /// </para>
        /// </summary>
        [FieldOffset(0x132)] public byte FaultDepth;

        /// <summary>
        /// Phase 2 (2026-09-06) — the class of the fault whose delivery is in
        /// progress right now, or <see cref="FaultClassNone"/> when no
        /// delivery is under way. Set by <c>Instructions.RaiseFault</c> just
        /// before it walks the IDT, cleared when the walk lands in the handler
        /// and again at the top of every <c>ExecuteOne</c> (so a stale value
        /// from an earlier instruction can never escalate a later fault). A
        /// second fault raised while this is non-zero is escalated by Intel
        /// SDM Vol 3A §6.15 Table 6-5: contributory-while-contributory or
        /// (contributory or page)-while-page → #DF; anything while #DF →
        /// shutdown (see <see cref="Shutdown"/>). One of the
        /// fields reset together (<see cref="ProgressFields"/>).
        /// </summary>
        [FieldOffset(0x48)] public byte DeliveringFaultClass;

        /// <summary>
        /// Phase 2 (2026-09-06) — the CPU has entered SHUTDOWN (a fault raised
        /// while delivering #DF: the "triple fault"). Intel SDM Vol 3A §6.15
        /// "#DF": the processor stops fetching and executing until RESET#. On
        /// a PC/AT the board wires shutdown to the CPU reset line, so the
        /// machine sees <see cref="Cpu8086.OnShutdown"/> and pulses
        /// <see cref="Cpu8086.Reset"/>. While set, <c>ExecuteOne</c> retires
        /// nothing; only <see cref="Cpu8086.Reset"/> clears it (the NMI /
        /// INIT# wake-up that later parts allow is not modelled).
        /// </summary>
        [FieldOffset(0x1C8)] public bool Shutdown;

        /// <summary>No fault delivery in progress (<see cref="DeliveringFaultClass"/>).</summary>
        public const byte FaultClassNone = 0;
        /// <summary>Benign fault class (Intel SDM Vol 3A §6.15 Table 6-4): every exception not listed below, plus all interrupts.</summary>
        public const byte FaultClassBenign = 1;
        /// <summary>Contributory fault class (Table 6-4): #DE, #TS, #NP, #SS, #GP.</summary>
        public const byte FaultClassContributory = 2;
        /// <summary>Page-fault class (Table 6-4): #PF.</summary>
        public const byte FaultClassPageFault = 3;
        /// <summary>Double-fault delivery in progress: any further fault is a triple fault → <see cref="Shutdown"/>.</summary>
        public const byte FaultClassDoubleFault = 4;

        /// <summary>
        /// Recompute <see cref="EipMaskHigh"/> from the current mode and the CS
        /// shadow descriptor. 32-bit (high half 0xFFFF0000) only when protected
        /// mode is active, the part is an 80386 or later, and the CS
        /// descriptor's D bit is set (bit 2 of the <see cref="CsAccess"/>
        /// high byte — the G/D/L/AVL nibble); otherwise 16-bit (0xFFFF).
        /// This is the same test <see cref="Cpu8086.ExecuteOne"/> uses to
        /// pick the 32-bit default operand size. Called from every CS shadow
        /// store (<c>SegmentLoader</c>), from the CR0-changed handler, from
        /// the constructor / <c>Reset</c>, and once per instruction.
        /// Intel SDM Vol 3A §3.4.5 (D/B flag); dosbox-x
        /// <c>cpu.code.big = cs_desc.Big()</c>.
        /// </summary>
        /// <param name="s">CPU state whose mask is refreshed in place.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void RefreshEipMask(ref CpuState8086 s)
        {
            bool big = s.Pmode && s.Level >= (byte)CpuLevel.Intel80386 && ((s.CsAccess >> 8) & 0x04) != 0;
            s.EipMaskHigh = big ? EipMaskHigh32 : 0u;
        }

        /// <summary>
        /// Phase 1b (2026-09-06) — the linear base of a real-mode segment
        /// on an 80386 or later. Real silicon addresses real mode through
        /// the hidden descriptor, not through the selector: after
        /// <c>MOV CR0</c> clears PE the CS base stays whatever the last
        /// protected-mode load put there (the Bochs rombios returns to
        /// real mode from selector 0x20 with base 0xF0000 and expects the
        /// next fetch at 0xF9EAD, not 0x00200 + 0x9EAD), and a data segment
        /// loaded with a 4 GB limit keeps it ("unreal mode", HIMEM / EMM386
        /// era). dosbox-x keeps <c>Segs.phys[]</c> across
        /// <c>CPU_SET_CRX</c> and only <c>CPU_SetSegGeneral</c> /
        /// the far-transfer paths rewrite it (cpu.cpp); MAME
        /// <c>i386_load_segment_descriptor</c> real-mode branch does the
        /// same with <c>m_sreg[].base</c> (i386segs.hxx). Intel SDM Vol 3A
        /// §9.9.2 (switching back to real mode: reload every segment
        /// register after clearing PE — the hidden parts are not touched by
        /// the CR0 write).
        /// </summary>
        /// <remarks>
        /// <para>
        /// The shadow is used only when its selector tag matches the
        /// selector in <paramref name="sideChannel"/> (see the field block comment on
        /// <see cref="CsShadowSelector"/>); a selector poked straight into
        /// the register field by a test or the debugger falls back to the
        /// classic <c>selector &lt;&lt; 4</c>. Pre-386 parts never reach this
        /// (their address paths keep the <c>selector &lt;&lt; 4</c> shift
        /// inline, so the 8086 / 80186 / 80286 corpora are untouched).
        /// CS is checked first because instruction fetch is the hottest
        /// caller; DS next because it is the default data segment.
        /// </para>
        /// <para>
        /// When <paramref name="sideChannel"/> names the segment REGISTER (bits 16-23, see
        /// <see cref="Translation.SegmentRegisterIndex"/>), that register's own shadow is used
        /// and no other register is looked at: two registers can hold the same number with
        /// different cached bases (one loaded in protected mode with a 4 GB limit, the other
        /// loaded in real mode), and the hardware uses the one the instruction names. Only a
        /// bare selector (bits 16-23 = 0, from a test or a debugger) is matched against the
        /// shadow selector tags in the order above.
        /// </para>
        /// </remarks>
        /// <param name="s">CPU state carrying the shadow descriptors.</param>
        /// <param name="sideChannel">The selector the access names (bits 0-15), plus the segment register number + 1 in bits 16-23 when known.</param>
        /// <returns>The linear base to add the segment offset to.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint RealModeBase(ref CpuState8086 s, int sideChannel)
        {
            ushort selector = (ushort)sideChannel;
            int tag = (sideChannel >> Translation.SegmentRegisterIndex.RegisterTagShift) & 0xFF;
            if (tag != 0)
            {
                byte index = (byte)(tag - 1);
                if (Translation.SegmentRegisterIndex.ShadowSelectorOf(ref s, index) != selector)
                {
                    return (uint)selector << 4;
                }
                Translation.SegmentRegisterIndex.Shadow(ref s, index, out uint taggedBase, out _, out _);
                return taggedBase;
            }
            if (selector == s.CsShadowSelector) return s.CsBase;
            if (selector == s.DsShadowSelector) return s.DsBase;
            if (selector == s.SsShadowSelector) return s.SsBase;
            if (selector == s.EsShadowSelector) return s.EsBase;
            if (selector == s.FsShadowSelector) return s.FsBase;
            if (selector == s.GsShadowSelector) return s.GsBase;
            return (uint)selector << 4;
        }

        /// <summary>
        /// The base of the active segment in real mode on an 80386 or later: what
        /// <see cref="RealModeBase"/> gives for <see cref="Translation.SegmentRegisterIndex.ActiveSideChannel"/>.
        /// </summary>
        /// <remarks>
        /// The usual case - the register is known, holds the selector of the access and its shadow
        /// belongs to that selector - is one switch here, against three on the way through the side
        /// channel. Every data byte goes through this.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        /// <returns>The segment base.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ActiveRealModeBase(ref CpuState8086 s)
        {
            switch (s.ActiveSegmentReg)
            {
                case Translation.SegmentRegisterIndex.Ds:
                    if (s.DS == s.ActiveSegment && s.DsShadowSelector == s.ActiveSegment) return s.DsBase;
                    break;
                case Translation.SegmentRegisterIndex.Ss:
                    if (s.SS == s.ActiveSegment && s.SsShadowSelector == s.ActiveSegment) return s.SsBase;
                    break;
                case Translation.SegmentRegisterIndex.Es:
                    if (s.ES == s.ActiveSegment && s.EsShadowSelector == s.ActiveSegment) return s.EsBase;
                    break;
                case Translation.SegmentRegisterIndex.Cs:
                    if (s.CS == s.ActiveSegment && s.CsShadowSelector == s.ActiveSegment) return s.CsBase;
                    break;
                case Translation.SegmentRegisterIndex.Fs:
                    if (s.FS == s.ActiveSegment && s.FsShadowSelector == s.ActiveSegment) return s.FsBase;
                    break;
                case Translation.SegmentRegisterIndex.Gs:
                    if (s.GS == s.ActiveSegment && s.GsShadowSelector == s.ActiveSegment) return s.GsBase;
                    break;
            }

            return ActiveRealModeBaseBySelector(ref s);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint ActiveRealModeBaseBySelector(ref CpuState8086 s)
        {
            return RealModeBase(ref s, Translation.SegmentRegisterIndex.ActiveSideChannel(ref s));
        }

        /// <summary>
        /// Phase 1b (2026-09-06) — the byte limit of a real-mode segment on
        /// an 80386 or later: the cached limit when the shadow's selector
        /// tag matches (a 4 GB "unreal mode" limit survives the PE clear,
        /// as on silicon, dosbox-x and MAME — see <see cref="RealModeBase"/>),
        /// otherwise the 64 KB real-mode default.
        /// </summary>
        /// <param name="s">CPU state carrying the shadow descriptors.</param>
        /// <param name="sideChannel">The selector the access names (bits 0-15), plus the segment register number + 1 in bits 16-23 when known (that register's shadow is then the only one used, as in <see cref="RealModeBase"/>).</param>
        /// <returns>The highest valid offset in the segment.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint RealModeLimit(ref CpuState8086 s, int sideChannel)
        {
            ushort selector = (ushort)sideChannel;
            int tag = (sideChannel >> Translation.SegmentRegisterIndex.RegisterTagShift) & 0xFF;
            if (tag != 0)
            {
                byte index = (byte)(tag - 1);
                if (Translation.SegmentRegisterIndex.ShadowSelectorOf(ref s, index) != selector)
                {
                    return 0xFFFFu;
                }
                Translation.SegmentRegisterIndex.Shadow(ref s, index, out _, out uint taggedLimit, out _);
                return taggedLimit;
            }
            if (selector == s.CsShadowSelector) return s.CsLimit;
            if (selector == s.DsShadowSelector) return s.DsLimit;
            if (selector == s.SsShadowSelector) return s.SsLimit;
            if (selector == s.EsShadowSelector) return s.EsLimit;
            if (selector == s.FsShadowSelector) return s.FsLimit;
            if (selector == s.GsShadowSelector) return s.GsLimit;
            return 0xFFFFu;
        }

        /// <summary>
        /// Copy the general registers and the flags into the restart copy
        /// (<see cref="RestartEax"/> and the fields after it).
        /// </summary>
        /// <remarks>
        /// The eight registers stand in the same order in both places and are copied as two blocks of 16
        /// bytes: this runs for every instruction, and one by one they were 16 host instructions.
        /// A repeated string instruction calls it after each repetition; no string instruction moves ESP,
        /// so <see cref="InstructionStartEsp"/> keeps its value there.
        /// </remarks>
        /// <param name="s">CPU state.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SaveRestartState(ref CpuState8086 s)
        {
            Unsafe.As<uint, Vector128<uint>>(ref s.RestartEax) = Unsafe.As<uint, Vector128<uint>>(ref s.EAX);
            Unsafe.As<uint, Vector128<uint>>(ref s.RestartEsi) = Unsafe.As<uint, Vector128<uint>>(ref s.ESI);
            // CF, PF, AF, ZF, SF, TF, IF and DF are the eight bytes at 0x34 to 0x3B.
            s.RestartFlags = Unsafe.As<bool, ulong>(ref s.CF);
            s.RestartOf = s.OF;
        }

        /// <summary>
        /// Put the general registers (ESP apart) and the flags back from the restart copy,
        /// for a fault (see <see cref="RestartEax"/>).
        /// </summary>
        /// <param name="s">CPU state.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void RestoreRestartState(ref CpuState8086 s)
        {
            s.EAX = s.RestartEax;
            s.ECX = s.RestartEcx;
            s.EDX = s.RestartEdx;
            s.EBX = s.RestartEbx;
            s.EBP = s.RestartEbp;
            s.ESI = s.RestartEsi;
            s.EDI = s.RestartEdi;
            Unsafe.As<bool, ulong>(ref s.CF) = s.RestartFlags;
            s.OF = s.RestartOf;
        }
    }
}
