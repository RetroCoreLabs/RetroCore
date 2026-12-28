//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Common;
using RetroCore.CPU.Intelx86.Instructions;
using RetroCore.CPU.Intelx86.CycleTiming;

namespace RetroCore.CPU.Intelx86
{
    /// <summary>
    /// Per-<see cref="Cpu8086"/>-instance opcode dispatch table. Carries the
    /// primary 256-entry opcode array, the secondary 256-entry 0x0F-escape
    /// array, and the five Group-1..5 ModR/M.reg sub-dispatch arrays. The
    /// instruction-set partial classes populate these in the constructor;
    /// the CPU's <see cref="Cpu8086.ExecuteOne"/> reads them without further
    /// indirection.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Why per-instance, not static.</b> Wave 4.5b.1 (2026-05-18) converted
    /// the original static-shared table into per-instance tables so each
    /// <see cref="Cpu8086"/> can carry an opcode map tuned for its
    /// <see cref="CpuLevel"/> at construction time. The legacy
    /// <c>Emulated.HW/Intel/CPU/IX86/InstructionSet.Init.cs</c> registers a
    /// number of opcode slots only when CpuType is at least CPU80186
    /// (PUSHA / POPA / BOUND / ENTER / LEAVE / PUSH imm / three-operand IMUL /
    /// INSB / INSW / OUTSB / OUTSW / shift-by-imm8). On 8086 / 8088 silicon
    /// those same opcode bytes either alias other instructions (the 8088 RET
    /// aliases at <c>0xC0..0xC1</c> / <c>0xC8..0xC9</c>, the Jcc aliases at
    /// <c>0x60..0x6F</c>) or decode as undefined / silent-NOP. A single
    /// shared static table cannot express this divergence; one-table-per-CPU
    /// can. Per-instance allocation is ~2 KB and happens once at construction
    /// — no hot-path cost; the JIT folds the field load and array index into
    /// a single addressing-mode operation.
    /// </para>
    /// <para>
    /// <b>Group dispatch layout</b> (per the Intel 8086 Family User's Manual,
    /// Appendix A — opcode chart):
    /// </para>
    /// <list type="bullet">
    ///   <item><description>Group 1 — <c>0x80 / 0x81 / 0x82 / 0x83</c> (immediate arithmetic): ADD / OR / ADC / SBB / AND / SUB / XOR / CMP.</description></item>
    ///   <item><description>Group 2 — <c>0xD0 / 0xD1 / 0xD2 / 0xD3</c> (shift / rotate): ROL / ROR / RCL / RCR / SHL / SHR / SAL / SAR.</description></item>
    ///   <item><description>Group 3 — <c>0xF6 / 0xF7</c> (unary + TEST): TEST / -- / NOT / NEG / MUL / IMUL / DIV / IDIV.</description></item>
    ///   <item><description>Group 4 — <c>0xFE</c> (byte INC / DEC): INC / DEC / (illegal).</description></item>
    ///   <item><description>Group 5 — <c>0xFF</c> (word INC / DEC / CALL / JMP / PUSH): INC / DEC / CALL / CALLF / JMP / JMPF / PUSH / (illegal).</description></item>
    /// </list>
    /// <para>
    /// <b>Backing store rationale.</b> The arrays are plain <c>OpHandler[]</c>
    /// indexed directly by the opcode byte. We do NOT use a
    /// <see cref="System.Collections.Generic.Dictionary{TKey, TValue}"/> keyed by opcode byte — that would add a hash + probe
    /// + boxed-key dance on every instruction dispatch. The legacy used a
    /// dictionary; that's a documented future-perf TODO (see
    /// <c>intel8086-decoder-performance-research.md</c>) which this refactor
    /// inherits the right answer for.
    /// </para>
    /// </remarks>
    internal sealed class DispatchTable
    {
        /// <summary>Primary opcode → handler delegate; 256 entries.</summary>
        public readonly OpHandler[] Primary = new OpHandler[256];

        /// <summary>
        /// Secondary opcode → handler delegate; 256 entries. Reached via
        /// the 0x0F escape (80286+). On 8086 / 80186 silicon the byte
        /// 0x0F is the POP CS instruction; on 80286+ it becomes a two-
        /// byte instruction escape. Wave 4.5b.1 wires
        /// <see cref="Primary"/>[0x0F] to <see cref="OpTwoByteEscape"/>
        /// only for <see cref="CpuLevel.Intel80286"/> and later — pre-286
        /// the slot stays at <see cref="OpInvalid"/> (silicon-correct
        /// stub for POP CS, which no production code uses).
        /// </summary>
        public readonly OpHandler[] Secondary = new OpHandler[256];

        /// <summary>Group sub-dispatch tables — indexed <c>[group-1][reg(3 bits)]</c>. Five groups, eight slots each.</summary>
        public readonly OpHandler[][] Groups = new OpHandler[5][];

        /// <summary>
        /// Per-level instruction-cycle base table for the "good-enough" timing
        /// model, indexed by <see cref="CycleTiming.CycleSlot"/>. Selected from
        /// <see cref="CycleTiming.CycleTables.For"/> at construction.
        /// Instruction handlers read it via <see cref="CycleTiming.Timing"/>.
        /// </summary>
        public readonly byte[] Timing;

        /// <summary>
        /// Cost of each primary opcode with register operands or no operand, from the
        /// instruction handlers' <see cref="CycleTiming.CyclesAttribute"/> labels for this CPU
        /// (built once by <see cref="CycleTiming.CycleLabels.Build"/>).
        /// </summary>
        public readonly int[] CostReg = new int[256];

        /// <summary>
        /// Cost of each primary opcode with a memory operand, without the effective-address cost
        /// (the instruction loop adds that).
        /// </summary>
        public readonly int[] CostMem = new int[256];

        /// <summary>
        /// Cost of each primary opcode when its branch is taken (a conditional jump, JCXZ, LOOP,
        /// LOOPE, LOOPNE or INTO that sets <see cref="CpuState8086.BranchTaken"/>), from the
        /// label's Taken count; the register cost when the label gives none.
        /// </summary>
        public readonly int[] CostTaken = new int[256];

        /// <summary>
        /// Start cost of each primary string opcode with a REP prefix (the label's Repeated
        /// count), or -1 when the label gives none and the instruction is charged its plain cost.
        /// </summary>
        public readonly int[] RepeatStart = new int[256];

        /// <summary>
        /// Cost of each repetition of a REP-prefixed primary string opcode (the label's
        /// PerRepeat count).
        /// </summary>
        public readonly int[] RepeatPer = new int[256];

        /// <summary>
        /// Cost of a REP-prefixed primary string opcode that does no repetition (count 0).
        /// </summary>
        public readonly int[] RepeatNone = new int[256];

        /// <summary>
        /// Cost of a REP-prefixed primary string opcode that does one repetition (count 1).
        /// </summary>
        public readonly int[] RepeatOnce = new int[256];

        /// <summary>
        /// True for a primary opcode whose cost depends on the ModR/M reg field (its handler's
        /// labels carry a sub-operation); its costs are in <see cref="GroupCostReg"/> and
        /// <see cref="GroupCostMem"/>.
        /// </summary>
        public readonly bool[] IsGroup = new bool[256];

        /// <summary>
        /// Cost of a group opcode with register operands, indexed opcode times 8 plus the ModR/M
        /// reg field.
        /// </summary>
        public readonly int[] GroupCostReg = new int[256 * 8];

        /// <summary>
        /// Cost of a group opcode with a memory operand, indexed opcode times 8 plus the ModR/M
        /// reg field, without the effective-address cost.
        /// </summary>
        public readonly int[] GroupCostMem = new int[256 * 8];

        /// <summary>
        /// Cost of each 0x0F two-byte opcode with register operands, indexed by the second byte.
        /// </summary>
        public readonly int[] SecondaryCostReg = new int[256];

        /// <summary>
        /// Cost of each 0x0F two-byte opcode with a memory operand, indexed by the second byte,
        /// without the effective-address cost.
        /// </summary>
        public readonly int[] SecondaryCostMem = new int[256];

        /// <summary>
        /// Cost of each 0x0F two-byte opcode when its branch is taken (the 0F 80-8F Jcc), indexed
        /// by the second byte; the register cost when the label gives no Taken count.
        /// </summary>
        public readonly int[] SecondaryCostTaken = new int[256];

        /// <summary>
        /// True for a 0x0F two-byte opcode whose cost depends on the ModR/M reg field (0F 00,
        /// 0F 01 and 0F BA, whose handlers' labels carry a sub-operation); its costs are in
        /// <see cref="SecondaryGroupCostReg"/> and <see cref="SecondaryGroupCostMem"/>.
        /// </summary>
        public readonly bool[] SecondaryIsGroup = new bool[256];

        /// <summary>
        /// Cost of a 0x0F group opcode with register operands, indexed second byte times 8 plus
        /// the ModR/M reg field.
        /// </summary>
        public readonly int[] SecondaryGroupCostReg = new int[256 * 8];

        /// <summary>
        /// Cost of a 0x0F group opcode with a memory operand, indexed second byte times 8 plus
        /// the ModR/M reg field.
        /// </summary>
        public readonly int[] SecondaryGroupCostMem = new int[256 * 8];

        /// <summary>
        /// Cost of a segment-override prefix. Prefixes have no handler to carry a label, so this
        /// stays in <see cref="CycleTiming.CycleTables"/>.
        /// </summary>
        public readonly int OverrideCost;

        /// <summary>
        /// The clocks of every opcode and what the 486's extra clocks depend on, all that the end of an
        /// instruction looks up, in one place: indexed by the opcode (<see cref="TwoByteOpcodes"/> plus the
        /// second byte of a two-byte opcode) times 8 plus the ModR/M reg field. Made from the arrays above.
        /// </summary>
        internal readonly CycleTiming.InstructionClocks[] Clocks;

        /// <summary>
        /// Added to the second byte of a two-byte opcode for its place in <see cref="Clocks"/>.
        /// </summary>
        internal const int TwoByteOpcodes = 256;

        /// <summary>
        /// True on the processors with the extra clocks of <see cref="CycleTiming.ExtraClocks486"/>; the
        /// manuals of the older ones have no such rules.
        /// </summary>
        internal readonly bool HasExtraClocks;

        /// <summary>
        /// True when <see cref="PrefetchBase"/> or <see cref="PrefetchPerByte"/> is not 0.
        /// </summary>
        internal readonly bool HasFetchCost;

        /// <summary>
        /// The wired handlers with no cycle label for this CPU or an older one; each costs
        /// <see cref="CycleTiming.CycleLabels.FallbackCycles"/>.
        /// </summary>
        public readonly string[] MissingCycleLabels;

        /// <summary>
        /// Per-level effective-address cost table, indexed <c>[mod * 8 + rm]</c>.
        /// Selected from <see cref="CycleTiming.CycleTables.EaFor"/>; read by
        /// the ModR/M decoder to set <see cref="CpuState8086.EaCycles"/>.
        /// </summary>
        public readonly byte[] Ea;

        /// <summary>
        /// Per-level opcode → timing slot, register / no-memory operand form.
        /// Built once at construction (the alias region 0x60-0x6F / 0xC0-0xC9
        /// is level-dependent — see <see cref="CycleTiming.CycleTables.BuildOpSlotMap"/>).
        /// </summary>
        public readonly CycleTiming.CycleSlot[] OpReg;

        /// <summary>
        /// Per-level opcode → timing slot, memory operand form (the effective-
        /// address cost is added on top by <c>ExecuteOne</c>).
        /// </summary>
        public readonly CycleTiming.CycleSlot[] OpMem;

        /// <summary>
        /// Per-level 0x0F two-byte EU cycle table, indexed by the second opcode
        /// byte. Corpus-derived for the 80386 / 80486; all-zero otherwise. See
        /// <see cref="CycleTiming.CycleTables.SecondaryEuFor"/>.
        /// </summary>
        public readonly byte[] SecondaryEu;

        /// <summary>
        /// Fixed instruction-fetch cost (cycles) added once per instruction to
        /// approximate prefetch/bus time — see
        /// <see cref="CycleTiming.CycleTables.PrefetchBaseFor"/>.
        /// </summary>
        public readonly int PrefetchBase;

        /// <summary>
        /// Per-instruction-byte fetch cost (cycles) — see
        /// <see cref="CycleTiming.CycleTables.PrefetchPerByteFor"/>.
        /// </summary>
        public readonly int PrefetchPerByte;

        /// <summary>The silicon level this dispatch table was populated for. Self-documenting; not consulted at dispatch time.</summary>
        public CpuLevel Level { get; }

        /// <summary>
        /// Construct an opcode dispatch table populated for
        /// <paramref name="level"/>. CpuLevel-specific filtering happens here,
        /// ONCE at construction; the hot-path dispatch is a single
        /// <c>_table.Primary[opcode](ref state)</c> call with zero
        /// per-instruction <see cref="CpuLevel"/> branching.
        /// </summary>
        /// <param name="level">Silicon variant — controls which opcode slots get the 80186+ handlers (PUSHA / POPA / ENTER / LEAVE / etc.) vs the 8088 aliases (RET aliases, Jcc aliases at <c>0x60..0x6F</c>).</param>
        public DispatchTable(CpuLevel level)
        {
            Level = level;

            // "Good-enough" timing tables for this silicon level — selected
            // once at construction; read on the hot path with no per-
            // instruction CpuLevel branch (see docs/cycle-timing-good-enough.md).
            Timing = CycleTiming.CycleTables.For(level);
            Ea = CycleTiming.CycleTables.EaFor(level);
            PrefetchBase = CycleTiming.CycleTables.PrefetchBaseFor(level);
            PrefetchPerByte = CycleTiming.CycleTables.PrefetchPerByteFor(level);
            HasFetchCost = PrefetchBase != 0 || PrefetchPerByte != 0;
            OpReg = CycleTiming.CycleTables.BuildOpSlotMap(memoryForm: false, level);
            OpMem = CycleTiming.CycleTables.BuildOpSlotMap(memoryForm: true, level);
            SecondaryEu = CycleTiming.CycleTables.SecondaryEuFor(level);
            HasExtraClocks = level >= CpuLevel.Intel80486;

            // Default-fill every slot with OpInvalid so any opcode an agent
            // forgets to wire produces a clean trace-log entry instead of a
            // NullReferenceException.
            for (int i = 0; i < 256; i++)
            {
                Primary[i] = OpInvalid;
                Secondary[i] = OpInvalid;
            }
            for (int g = 0; g < 5; g++)
            {
                Groups[g] = new OpHandler[8];
                for (int r = 0; r < 8; r++)
                {
                    Groups[g][r] = OpInvalid;
                }
            }

            // NOP — opcode 0x90 — common to every silicon variant. Wired
            // before the per-family register calls so families that touch
            // 0x90 (e.g. the XCHG-AX-r16 strip whose r=0 alias IS NOP) see
            // a consistent baseline.
            Primary[0x90] = OpNop;

            // ── Common (8086 / 8088 / 80186 / 80286 / 80386 / 80486) ──
            // These families exist on every silicon variant we model — the
            // 8086 base ISA which forms the lower bound of the family.
            RegisterMovOpcodes();
            RegisterArithmeticOpcodes();
            RegisterLogicalOpcodes();
            RegisterFlagsOpcodes();
            RegisterStackOpcodes();
            RegisterShiftOpcodes();
            RegisterControlFlowOpcodes(level);
            RegisterStringOpcodes();
            RegisterInterruptsOpcodes();
            RegisterIoOpcodes();
            RegisterBcdOpcodes();
            RegisterMiscOpcodes();

            // ── 80286+: the 0x0F two-byte instruction escape ──────────
            // On 8086 / 80186 silicon byte 0x0F was POP CS (undocumented
            // on 8086/8088/80186; left as OpInvalid per fidelity audit).
            // On 80286+ it becomes the two-byte instruction escape and
            // routes through the Secondary table.
            if (level >= CpuLevel.Intel80286)
            {
                Primary[0x0F] = OpTwoByteEscape;

                // Group 6 — 0x0F 0x00 sub-dispatch on ModR/M.reg:
                // /0=SLDT, /1=STR, /2=LLDT, /3=LTR, /4=VERR, /5=VERW.
                // Wave 4.5b — InstructionsSystem.cs ships the real
                // handler (a single primary that switches on the reg
                // field, matching the Group 1/3/4/5 pattern used
                // elsewhere in this dispatch table).
                Secondary[0x00] = Instructions.Instructions.OpGroup6_0F00_Rm16;

                // Group 7 — 0x0F 0x01 sub-dispatch on ModR/M.reg:
                // /0=SGDT, /1=SIDT, /2=LGDT, /3=LIDT, /4=SMSW, /6=LMSW
                // (Phase B-5, 2026-05-18). Real-mode stubs; Phase C wires
                // the real GDTR/IDTR/CR0 when ProtectedModeSegmenter lands.
                Secondary[0x01] = Instructions.Instructions.OpGroup7_0F01_Rm;

                // Phase B-10 (2026-05-18) — 80286 cleanup family.
                Secondary[0x02] = Instructions.Instructions.OpLar_0F02;   // LAR r16, r/m16
                Secondary[0x03] = Instructions.Instructions.OpLsl_0F03;   // LSL r16, r/m16
                Secondary[0x06] = Instructions.Instructions.OpClts_0F06;  // CLTS
                // ARPL is a Primary-table opcode (0x63), not Secondary;
                // it was OpInvalid on 8086 (DispatchTable.cs:470 audit
                // confirms). Wired here so it picks up the 80286 gate.
                Primary[0x63] = Instructions.Instructions.OpArpl_63;
            }

            // ── 80286-ONLY: LOADALL286 at Secondary[0x05] (Phase B-11) ─
            // Intel dropped LOADALL286 on the 80386; the 0x0F 0x05 slot
            // became reserved (and SYSCALL on later Intel + AMD silicon).
            // We wire ONLY on exact CpuLevel.Intel80286 to match
            // historical fidelity.
            if (level == CpuLevel.Intel80286)
            {
                Secondary[0x05] = Instructions.Instructions.OpLoadall286_0F05;
            }

            // ── 80386+: ICEBP + LOADALL386 (Phase B-11) ───────────────
            if (level >= CpuLevel.Intel80386)
            {
                Primary[0xF1] = Instructions.Instructions.OpIcebp_F1;        // ICEBP
                Secondary[0x07] = Instructions.Instructions.OpLoadall386_0F07; // LOADALL386
            }

            // ── 80386+: compiler-emitted secondary opcodes ───────────
            // Phase B-1 (2026-05-18, docs/instruction-set-audit-2026-05-18.md
            // top-3 priorities). InstructionsX386.cs hosts the handlers.
            // All handlers gate on level >= Intel80386 — pre-386 silicon
            // raises #UD on these encodings.
            if (level >= CpuLevel.Intel80386)
            {
                // Jcc near rel16/rel32 — 16 condition variants share one handler;
                // condition selector is the low nibble of the secondary opcode.
                for (int op = 0x80; op <= 0x8F; op++)
                {
                    Secondary[op] = Instructions.Instructions.OpJcc_0F80_Rel;
                }

                // SETcc r/m8 — 16 condition variants share one handler.
                for (int op = 0x90; op <= 0x9F; op++)
                {
                    Secondary[op] = Instructions.Instructions.OpSetcc_0F90_Rm8;
                }

                // MOVZX (0xB6 byte→r16/32, 0xB7 word→r32) and
                // MOVSX (0xBE byte→r16/32, 0xBF word→r32).
                Secondary[0xB6] = Instructions.Instructions.OpMovzx_0FB6_RRm8;
                Secondary[0xB7] = Instructions.Instructions.OpMovzx_0FB7_R32Rm16;
                Secondary[0xBE] = Instructions.Instructions.OpMovsx_0FBE_RRm8;
                Secondary[0xBF] = Instructions.Instructions.OpMovsx_0FBF_R32Rm16;

                // Phase B-3 (2026-05-18) — bit-test family + bit-scan + double-shift.
                // Register-form bit-test ops (bit index from r):
                Secondary[0xA3] = Instructions.Instructions.OpBt_0FA3_RmR;
                Secondary[0xAB] = Instructions.Instructions.OpBts_0FAB_RmR;
                Secondary[0xB3] = Instructions.Instructions.OpBtr_0FB3_RmR;
                Secondary[0xBB] = Instructions.Instructions.OpBtc_0FBB_RmR;
                // Group 8 (imm8 bit index): 0x0F 0xBA /4=BT /5=BTS /6=BTR /7=BTC.
                Secondary[0xBA] = Instructions.Instructions.OpGroup8_0FBA_RmImm;
                // Bit-scan forward / reverse.
                Secondary[0xBC] = Instructions.Instructions.OpBsf_0FBC_RRm;
                Secondary[0xBD] = Instructions.Instructions.OpBsr_0FBD_RRm;
                // Double-precision shifts (SHLD / SHRD) — imm8 and CL variants.
                Secondary[0xA4] = Instructions.Instructions.OpShld_0FA4_RmRImm;
                Secondary[0xA5] = Instructions.Instructions.OpShld_0FA5_RmRCl;
                Secondary[0xAC] = Instructions.Instructions.OpShrd_0FAC_RmRImm;
                Secondary[0xAD] = Instructions.Instructions.OpShrd_0FAD_RmRCl;
                // Two-operand IMUL r, r/m — Phase B-4.
                Secondary[0xAF] = Instructions.Instructions.OpImul_0FAF_RRm;
                // Phase B-8 (2026-05-18) — FS/GS PUSH/POP + LFS/LGS/LSS.
                Secondary[0xA0] = Instructions.Instructions.OpPush_0FA0_Fs;
                Secondary[0xA1] = Instructions.Instructions.OpPop_0FA1_Fs;
                Secondary[0xA8] = Instructions.Instructions.OpPush_0FA8_Gs;
                Secondary[0xA9] = Instructions.Instructions.OpPop_0FA9_Gs;
                Secondary[0xB2] = Instructions.Instructions.OpLss_0FB2;
                Secondary[0xB4] = Instructions.Instructions.OpLfs_0FB4;
                Secondary[0xB5] = Instructions.Instructions.OpLgs_0FB5;
                // Phase B-9 (2026-05-18) — MOV r, CRn / DRn (TR variants below).
                Secondary[0x20] = Instructions.Instructions.OpMovRegFromCr_0F20;
                Secondary[0x21] = Instructions.Instructions.OpMovRegFromDr_0F21;
                Secondary[0x22] = Instructions.Instructions.OpMovCrFromReg_0F22;
                Secondary[0x23] = Instructions.Instructions.OpMovDrFromReg_0F23;
            }

            // ── 80486+: CPUID + BSWAP r32 + MOV r, TRn ───────────────
            // Wave 4.5b — InstructionsX486.cs ships the real handlers
            // (replacing the Wave 4.5b.1 Op486Placeholder stubs). CPUID
            // returns "GenuineIntel" + baseline 486DX feature flags;
            // BSWAP r32 byte-swaps the full 32-bit register encoded in
            // the low 3 bits of the secondary opcode.
            if (level >= CpuLevel.Intel80486)
            {
                // Phase B-9 (2026-05-18) — TR access. 80386 had TR6/TR7
                // but the test-register interface stabilised on 486.
                Secondary[0x24] = Instructions.Instructions.OpMovRegFromTr_0F24;
                Secondary[0x26] = Instructions.Instructions.OpMovTrFromReg_0F26;

                // No CPUID on CpuLevel.Intel80486: it is the early i486 SX the 1992 manual
                // describes, which has no CPUID instruction (Early486Tests). The later 486 DX
                // (CpuLevel.Intel80486DX, an SL Enhanced part) has it: "The SL Enhanced Intel486
                // microprocessor family implements a new instruction that makes information
                // available to software about the family, model and stepping of the
                // microprocessor on which it is executing" (SL Enhanced Intel486 data sheet
                // addendum, 241696-002, November 1993, section 5.4.1, page 2-755).
                if (level >= CpuLevel.Intel80486DX)
                {
                    Secondary[0xA2] = Instructions.Instructions.OpCpuid_0FA2;
                }
                for (int op = 0xC8; op <= 0xCF; op++)
                {
                    Secondary[op] = Instructions.Instructions.OpBswap_0FC8; // BSWAP r32
                }
                // Phase B-6 (2026-05-18) — locking primitives.
                Secondary[0xB0] = Instructions.Instructions.OpCmpxchg_0FB0_RmR_Byte;
                Secondary[0xB1] = Instructions.Instructions.OpCmpxchg_0FB1_RmR_Word;
                Secondary[0xC0] = Instructions.Instructions.OpXadd_0FC0_RmR_Byte;
                Secondary[0xC1] = Instructions.Instructions.OpXadd_0FC1_RmR_Word;
                // Phase B-7 (2026-05-18) — cache management. INVLPG (/7 of
                // Group 7 at 0x0F 0x01) is routed inside the Group 7 handler;
                // it lights up at level >= Intel80286 in the existing wiring
                // but is documented as 486+ in Intel SDM. INVD / WBINVD have
                // their own Secondary slots.
                Secondary[0x08] = Instructions.Instructions.OpInvd_0F08;
                Secondary[0x09] = Instructions.Instructions.OpWbinvd_0F09;
            }

            // Cycle costs from the handlers' labels, read once here (Ronny's decision of
            // 2026-11-09: the counts live next to each instruction's code; the loop reads one
            // flat array per instruction). Every handler without a label is logged.
            OverrideCost = CycleTiming.CycleTables.OverrideCostFor(level);
            MissingCycleLabels = CycleTiming.CycleLabels.Build(this, level);
            Clocks = CycleTiming.InstructionClocks.Build(this);
            if (MissingCycleLabels.Length > 0)
            {
                Logger.Log(
                    "[x86] " + level + ": " + MissingCycleLabels.Length + " instructions have no cycle label and cost "
                    + CycleTiming.CycleLabels.FallbackCycles + " cycles each: " + string.Join(", ", MissingCycleLabels),
                    Logger.LogLevel.CPU);
            }
        }

        /// <summary>
        /// Wire every MOV-family opcode handler into the primary dispatch table.
        /// Split out from the constructor so the table file stays small
        /// and the per-family wiring lives near the documentation that lists
        /// the opcode range (see <c>InstructionsMov.cs</c> remarks).
        /// </summary>
        private void RegisterMovOpcodes()
        {
            // 0x88..0x8B — MOV r/m, r and MOV r, r/m (byte / word).
            Primary[0x88] = Instructions.Instructions.OpMov_88_RmR_Byte;
            Primary[0x89] = Instructions.Instructions.OpMov_89_RmR_Word;
            Primary[0x8A] = Instructions.Instructions.OpMov_8A_RRm_Byte;
            Primary[0x8B] = Instructions.Instructions.OpMov_8B_RRm_Word;

            // 0x8C — MOV r/m16, sreg.  0x8D is LEA (Phase 4).
            // 0x8E — MOV sreg, r/m16.  0x8F is POP r/m16 (Phase 3).
            Primary[0x8C] = Instructions.Instructions.OpMov_8C_RmSeg;
            Primary[0x8E] = Instructions.Instructions.OpMov_8E_SegRm;

            // 0xA0..0xA3 — MOV accumulator <-> moffs (byte / word, both directions).
            Primary[0xA0] = Instructions.Instructions.OpMov_A0_AlMoffs;
            Primary[0xA1] = Instructions.Instructions.OpMov_A1_AxMoffs;
            Primary[0xA2] = Instructions.Instructions.OpMov_A2_MoffsAl;
            Primary[0xA3] = Instructions.Instructions.OpMov_A3_MoffsAx;

            // 0xB0..0xB7 — MOV r8, imm8 — one handler, register index in the opcode low 3 bits.
            for (int op = 0xB0; op <= 0xB7; op++)
            {
                Primary[op] = Instructions.Instructions.OpMov_B0_R8_Imm;
            }

            // 0xB8..0xBF — MOV r16, imm16 — one handler, register index in the opcode low 3 bits.
            for (int op = 0xB8; op <= 0xBF; op++)
            {
                Primary[op] = Instructions.Instructions.OpMov_B8_R16_Imm;
            }

            // 0xC6 / 0xC7 — MOV r/m, imm (Group 11 form; reg field must be 0).
            Primary[0xC6] = Instructions.Instructions.OpMov_C6_RmImm_Byte;
            Primary[0xC7] = Instructions.Instructions.OpMov_C7_RmImm_Word;
        }

        /// <summary>
        /// Wire every Phase-3 arithmetic-family opcode (ADD/ADC/SUB/SBB/CMP/
        /// INC/DEC/NEG and the Group-1/4/5 ModR/M.reg sub-dispatch entry
        /// handlers) into the primary table. The reg-field sub-dispatch
        /// happens inside the per-group handler itself (the canonical 8086
        /// shape; cheaper than a second indirect dispatch through Groups[][]).
        /// </summary>
        private void RegisterArithmeticOpcodes()
        {
            // 0x00..0x05 — ADD.
            Primary[0x00] = Instructions.Instructions.OpAdd_00_RmR_Byte;
            Primary[0x01] = Instructions.Instructions.OpAdd_01_RmR_Word;
            Primary[0x02] = Instructions.Instructions.OpAdd_02_RRm_Byte;
            Primary[0x03] = Instructions.Instructions.OpAdd_03_RRm_Word;
            Primary[0x04] = Instructions.Instructions.OpAdd_04_AlImm;
            Primary[0x05] = Instructions.Instructions.OpAdd_05_AxImm;

            // 0x10..0x15 — ADC.
            Primary[0x10] = Instructions.Instructions.OpAdc_10_RmR_Byte;
            Primary[0x11] = Instructions.Instructions.OpAdc_11_RmR_Word;
            Primary[0x12] = Instructions.Instructions.OpAdc_12_RRm_Byte;
            Primary[0x13] = Instructions.Instructions.OpAdc_13_RRm_Word;
            Primary[0x14] = Instructions.Instructions.OpAdc_14_AlImm;
            Primary[0x15] = Instructions.Instructions.OpAdc_15_AxImm;

            // 0x28..0x2D — SUB.
            Primary[0x28] = Instructions.Instructions.OpSub_28_RmR_Byte;
            Primary[0x29] = Instructions.Instructions.OpSub_29_RmR_Word;
            Primary[0x2A] = Instructions.Instructions.OpSub_2A_RRm_Byte;
            Primary[0x2B] = Instructions.Instructions.OpSub_2B_RRm_Word;
            Primary[0x2C] = Instructions.Instructions.OpSub_2C_AlImm;
            Primary[0x2D] = Instructions.Instructions.OpSub_2D_AxImm;

            // 0x18..0x1D — SBB.
            Primary[0x18] = Instructions.Instructions.OpSbb_18_RmR_Byte;
            Primary[0x19] = Instructions.Instructions.OpSbb_19_RmR_Word;
            Primary[0x1A] = Instructions.Instructions.OpSbb_1A_RRm_Byte;
            Primary[0x1B] = Instructions.Instructions.OpSbb_1B_RRm_Word;
            Primary[0x1C] = Instructions.Instructions.OpSbb_1C_AlImm;
            Primary[0x1D] = Instructions.Instructions.OpSbb_1D_AxImm;

            // 0x38..0x3D — CMP.
            Primary[0x38] = Instructions.Instructions.OpCmp_38_RmR_Byte;
            Primary[0x39] = Instructions.Instructions.OpCmp_39_RmR_Word;
            Primary[0x3A] = Instructions.Instructions.OpCmp_3A_RRm_Byte;
            Primary[0x3B] = Instructions.Instructions.OpCmp_3B_RRm_Word;
            Primary[0x3C] = Instructions.Instructions.OpCmp_3C_AlImm;
            Primary[0x3D] = Instructions.Instructions.OpCmp_3D_AxImm;

            // 0x40..0x47 — INC r16; 0x48..0x4F — DEC r16. One handler each.
            for (int op = 0x40; op <= 0x47; op++)
            {
                Primary[op] = Instructions.Instructions.OpInc_40_R16;
            }
            for (int op = 0x48; op <= 0x4F; op++)
            {
                Primary[op] = Instructions.Instructions.OpDec_48_R16;
            }

            // Group 1 — 0x80..0x83 — r/m, imm arithmetic.
            Primary[0x80] = Instructions.Instructions.OpGroup1_80_RmImm_Byte;
            Primary[0x81] = Instructions.Instructions.OpGroup1_81_RmImm_Word;
            Primary[0x82] = Instructions.Instructions.OpGroup1_82_RmImm_Byte_Alias;
            Primary[0x83] = Instructions.Instructions.OpGroup1_83_RmImm_WordSx;

            // Group 4 (0xFE) — INC/DEC r/m8.  Group 5 (0xFF) — INC/DEC/PUSH r/m16.
            Primary[0xFE] = Instructions.Instructions.OpGroup4_FE_RmIncDec_Byte;
            Primary[0xFF] = Instructions.Instructions.OpGroup5_FF_Rm_Word;
        }

        /// <summary>
        /// Wire the Phase-3 logical-family opcodes — AND / OR / XOR / TEST
        /// and the unary Group-3 (TEST imm / NOT / NEG) entry points.
        /// MUL/IMUL/DIV/IDIV (Group-3 reg=4..7) are Phase 4.
        /// </summary>
        private void RegisterLogicalOpcodes()
        {
            // 0x20..0x25 — AND.
            Primary[0x20] = Instructions.Instructions.OpAnd_20_RmR_Byte;
            Primary[0x21] = Instructions.Instructions.OpAnd_21_RmR_Word;
            Primary[0x22] = Instructions.Instructions.OpAnd_22_RRm_Byte;
            Primary[0x23] = Instructions.Instructions.OpAnd_23_RRm_Word;
            Primary[0x24] = Instructions.Instructions.OpAnd_24_AlImm;
            Primary[0x25] = Instructions.Instructions.OpAnd_25_AxImm;

            // 0x08..0x0D — OR.
            Primary[0x08] = Instructions.Instructions.OpOr_08_RmR_Byte;
            Primary[0x09] = Instructions.Instructions.OpOr_09_RmR_Word;
            Primary[0x0A] = Instructions.Instructions.OpOr_0A_RRm_Byte;
            Primary[0x0B] = Instructions.Instructions.OpOr_0B_RRm_Word;
            Primary[0x0C] = Instructions.Instructions.OpOr_0C_AlImm;
            Primary[0x0D] = Instructions.Instructions.OpOr_0D_AxImm;

            // 0x30..0x35 — XOR.
            Primary[0x30] = Instructions.Instructions.OpXor_30_RmR_Byte;
            Primary[0x31] = Instructions.Instructions.OpXor_31_RmR_Word;
            Primary[0x32] = Instructions.Instructions.OpXor_32_RRm_Byte;
            Primary[0x33] = Instructions.Instructions.OpXor_33_RRm_Word;
            Primary[0x34] = Instructions.Instructions.OpXor_34_AlImm;
            Primary[0x35] = Instructions.Instructions.OpXor_35_AxImm;

            // 0x84/0x85 — TEST r/m, r; 0xA8/0xA9 — TEST AL/AX, imm.
            Primary[0x84] = Instructions.Instructions.OpTest_84_RmR_Byte;
            Primary[0x85] = Instructions.Instructions.OpTest_85_RmR_Word;
            Primary[0xA8] = Instructions.Instructions.OpTest_A8_AlImm;
            Primary[0xA9] = Instructions.Instructions.OpTest_A9_AxImm;

            // Group 3 — 0xF6/0xF7 — TEST/NOT/NEG entry; reg=4..7 (mul/div) Phase 4.
            Primary[0xF6] = Instructions.Instructions.OpGroup3_F6_Rm_Byte;
            Primary[0xF7] = Instructions.Instructions.OpGroup3_F7_Rm_Word;
        }

        /// <summary>
        /// Wire the Phase-3 flag-control single-byte opcodes — CLC/STC/CMC,
        /// CLI/STI, CLD/STD, LAHF/SAHF, PUSHF/POPF.
        /// </summary>
        private void RegisterFlagsOpcodes()
        {
            Primary[0xF5] = Instructions.Instructions.OpCmc_F5;
            Primary[0xF8] = Instructions.Instructions.OpClc_F8;
            Primary[0xF9] = Instructions.Instructions.OpStc_F9;
            Primary[0xFA] = Instructions.Instructions.OpCli_FA;
            Primary[0xFB] = Instructions.Instructions.OpSti_FB;
            Primary[0xFC] = Instructions.Instructions.OpCld_FC;
            Primary[0xFD] = Instructions.Instructions.OpStd_FD;
            Primary[0x9F] = Instructions.Instructions.OpLahf_9F;
            Primary[0x9E] = Instructions.Instructions.OpSahf_9E;
            Primary[0x9C] = Instructions.Instructions.OpPushf_9C;
            Primary[0x9D] = Instructions.Instructions.OpPopf_9D;
        }

        /// <summary>
        /// Wire the Phase-3 stack-family opcodes — PUSH/POP register, segment,
        /// memory variants. 80186+ <c>0x68</c> / <c>0x6A</c> (PUSH imm) and
        /// PUSHA / POPA are wired in <see cref="RegisterControlFlowOpcodes"/>
        /// where the per-CpuLevel filter for the <c>0x60..0x6F</c> range
        /// lives (those slots are Jcc aliases on 8088, 80186+ instructions
        /// from 80186 onwards). POP CS (<c>0x0F</c>) stays wired as
        /// <c>OpInvalid</c> from the constructor defaults.
        /// </summary>
        private void RegisterStackOpcodes()
        {
            // 0x50..0x57 — PUSH r16 (one handler, regIndex from opcode low 3 bits).
            for (int op = 0x50; op <= 0x57; op++)
            {
                Primary[op] = Instructions.Instructions.OpPush_50_R16;
            }
            // 0x58..0x5F — POP r16.
            for (int op = 0x58; op <= 0x5F; op++)
            {
                Primary[op] = Instructions.Instructions.OpPop_58_R16;
            }

            // 0x06 / 0x0E / 0x16 / 0x1E — PUSH ES / CS / SS / DS.
            Primary[0x06] = Instructions.Instructions.OpPush_06_Es;
            Primary[0x0E] = Instructions.Instructions.OpPush_0E_Cs;
            Primary[0x16] = Instructions.Instructions.OpPush_16_Ss;
            Primary[0x1E] = Instructions.Instructions.OpPush_1E_Ds;

            // 0x07 / 0x17 / 0x1F — POP ES / SS / DS. POP CS (0x0F) stays OpInvalid.
            Primary[0x07] = Instructions.Instructions.OpPop_07_Es;
            Primary[0x17] = Instructions.Instructions.OpPop_17_Ss;
            Primary[0x1F] = Instructions.Instructions.OpPop_1F_Ds;

            // 0x8F — POP r/m16 (Group 1A, only reg=0 legal).
            Primary[0x8F] = Instructions.Instructions.OpPop_8F_RmWord;
        }

        /// <summary>
        /// Wire the Phase-4 shift / rotate family — Group 2 entry points
        /// <c>0xD0..0xD3</c>. The ModR/M reg field selects ROL / ROR / RCL /
        /// RCR / SHL / SHR / SETMO / SAR inside the handler — same canonical
        /// 8086 shape Phase 3 used for Groups 1, 3, 4, 5.
        /// </summary>
        private void RegisterShiftOpcodes()
        {
            Primary[0xD0] = Instructions.Instructions.OpShift_D0_Rm8_1;
            Primary[0xD1] = Instructions.Instructions.OpShift_D1_Rm16_1;
            Primary[0xD2] = Instructions.Instructions.OpShift_D2_Rm8_Cl;
            Primary[0xD3] = Instructions.Instructions.OpShift_D3_Rm16_Cl;

            // Wave 4.5b.1 — 80186+ shift-by-imm8 placeholder slots. On 8088
            // 0xC0 / 0xC1 are RET aliases (wired by RegisterControlFlowOpcodes
            // for level < Intel80186). For 80186+ the same bytes encode
            // "shift / rotate r/m by imm8" — the real handlers land in a
            // later Wave 4.5b sub-wave; until then the filter just verifies
            // the slot is NOT a RET alias on 80186+ silicon.
            //
            // Note: this method is unconditional (it always runs in the
            // ctor). The 80186+ branch lives in RegisterControlFlowOpcodes
            // beside the RET-alias logic so all four <c>0xC0..0xC1</c> /
            // <c>0xC8..0xC9</c> decisions live together.
        }

        /// <summary>
        /// Wire the Phase-4 control-flow opcodes — unconditional JMP / CALL /
        /// RET / IRET, the sixteen Jcc variants <c>0x70..0x7F</c>, the LOOP
        /// family + JCXZ. Group-5 reg=2..5 (indirect CALL/JMP) is wired
        /// inside the existing Group-5 primary handler via Group5_CallJmp.
        /// </summary>
        /// <param name="level">
        /// Silicon variant. Controls the 8088-vs-80186 divergent slots:
        /// <c>0x60..0x6F</c> (8088 Jcc aliases / 80186+ PUSHA/POPA/BOUND/etc.),
        /// <c>0xC0..0xC1</c> (8088 RET aliases / 80186+ shift-by-imm8),
        /// <c>0xC8..0xC9</c> (8088 RET aliases / 80186+ ENTER/LEAVE).
        /// </param>
        private void RegisterControlFlowOpcodes(CpuLevel level)
        {
            Primary[0xE9] = Instructions.Instructions.OpJmp_E9_NearRel16;
            Primary[0xEB] = Instructions.Instructions.OpJmp_EB_ShortRel8;
            Primary[0xEA] = Instructions.Instructions.OpJmp_EA_FarDirect;

            Primary[0xE8] = Instructions.Instructions.OpCall_E8_NearRel16;
            Primary[0x9A] = Instructions.Instructions.OpCall_9A_FarDirect;

            Primary[0xC3] = Instructions.Instructions.OpRet_C3_Near;
            Primary[0xC2] = Instructions.Instructions.OpRet_C2_NearImm16;
            Primary[0xCB] = Instructions.Instructions.OpRet_CB_Far;
            Primary[0xCA] = Instructions.Instructions.OpRet_CA_FarImm16;

            Primary[0xCF] = Instructions.Instructions.OpIret_CF;

            // 0x70..0x7F — sixteen Jcc rel8.
            for (int op = 0x70; op <= 0x7F; op++)
            {
                Primary[op] = Instructions.Instructions.OpJcc_70_Rel8;
            }

            // ── 8088 / 8086 aliases at 0x60..0x6F ────────────────────
            // RCA 2026-05-17: 8088 silicon aliases 0x60-0x6F to 0x70-0x7F
            // (the 8086 Family User's Manual lists 0x60-0x6F as "reserved"
            // but the actual 8088 silicon decodes them identically to the
            // Jcc family — SingleStepTests/8088 enforces this). The handler
            // reads `cpu.CurrentOpcode & 0x0F` which works identically for
            // 0x60-0x6F.
            //
            // Wave 4.5b.1: on 80186+ those slots become PUSHA / POPA /
            // BOUND / new PUSH-imm / three-operand IMUL / INSB/INSW/OUTSB/
            // OUTSW instead — wire the placeholder so a per-CpuLevel test
            // can see the difference. Actual handlers land later in Wave
            // 4.5b.
            if (level < CpuLevel.Intel80186)
            {
                for (int op = 0x60; op <= 0x6F; op++)
                {
                    Primary[op] = Instructions.Instructions.OpJcc_70_Rel8;
                }
            }
            else
            {
                // 80186+ replaces the Jcc aliases with brand-new instructions.
                // Wave 4.5b.1 wires a discriminating placeholder so callers
                // (and the per-CpuLevel test) can see the slot is no longer
                // a Jcc handler. Real handlers (PUSHA / POPA / BOUND / ENTER
                // / LEAVE / PUSH imm / IMUL imm / INSB / INSW / OUTSB /
                // OUTSW) replace these as their Wave 4.5b sub-waves land.
                // Wave 4.5b.2 (MOV + Stack) — real PUSHA / POPA handlers.
                Primary[0x60] = Instructions.Instructions.OpPusha_60;  // PUSHA
                Primary[0x61] = Instructions.Instructions.OpPopa_61;   // POPA
                Primary[0x62] = Instructions.Instructions.OpBound_62;  // BOUND r16, m32 — Wave 4.5b.2
                // 0x63 — ARPL r/m16, r16 (80286+) — leave OpInvalid until 286 sub-wave.
                // 0x64 / 0x65 — FS / GS overrides; consumed in Cpu8086.ExecuteOne
                // prefix loop, never reach dispatch. Slots stay OpInvalid.
                // 0x66 / 0x67 — operand-size / address-size overrides; same.
                // Wave 4.5b.2 (MOV + Stack) — PUSH imm16 handler.
                Primary[0x68] = Instructions.Instructions.OpPush_68_Imm16;  // PUSH imm16
                // Wave 4.5b.3 (Shift / MulDiv) — three-operand IMUL forms (80186+).
                Primary[0x69] = Instructions.Instructions.OpImul_69_R16_Rm16_Imm16; // IMUL r16, r/m16, imm16
                // Wave 4.5b.2 (MOV + Stack) — PUSH imm8 sign-extended handler.
                Primary[0x6A] = Instructions.Instructions.OpPush_6A_Imm8;  // PUSH imm8 (sign-extended)
                Primary[0x6B] = Instructions.Instructions.OpImul_6B_R16_Rm16_Imm8;  // IMUL r16, r/m16, imm8
                // Wave 4.5b — block-I/O handlers from InstructionsIo.cs.
                // REP-prefixable, DF-aware; ES destination on INS not
                // overridable, DS source on OUTS is.
                Primary[0x6C] = Instructions.Instructions.OpIns_6C_Byte;   // INSB
                Primary[0x6D] = Instructions.Instructions.OpIns_6D_Word;   // INSW
                Primary[0x6E] = Instructions.Instructions.OpOuts_6E_Byte;  // OUTSB
                Primary[0x6F] = Instructions.Instructions.OpOuts_6F_Word;  // OUTSW
            }

            // ── 8088 / 8086 aliases at 0xC0..0xC1 / 0xC8..0xC9 ──────
            // RCA 2026-05-17: 8088 aliases 0xC0->0xC2 (RETN imm16) and
            // 0xC1->0xC3 (RETN), 0xC8->0xCA (RETF imm16) and 0xC9->0xCB
            // (RETF). The 80186 reused these for ENTER/LEAVE + shift-by-
            // imm8 but on 8088 they are pure RET aliases. SingleStepTests/
            // 8088 enforces.
            //
            // Wave 4.5b.1: filter on CpuLevel so on 80186+ the slots become
            // the real new instructions (Op186Placeholder for now).
            if (level < CpuLevel.Intel80186)
            {
                Primary[0xC0] = Instructions.Instructions.OpRet_C2_NearImm16;
                Primary[0xC1] = Instructions.Instructions.OpRet_C3_Near;
                Primary[0xC8] = Instructions.Instructions.OpRet_CA_FarImm16;
                Primary[0xC9] = Instructions.Instructions.OpRet_CB_Far;
            }
            else
            {
                // Wave 4.5b.3 (Shift / MulDiv) — shift-by-imm8 forms (80186+).
                Primary[0xC0] = Instructions.Instructions.OpShift_C0_Rm8_Imm8;   // shift / rotate r/m8, imm8
                Primary[0xC1] = Instructions.Instructions.OpShift_C1_Rm16_Imm8;  // shift / rotate r/m16, imm8
                Primary[0xC8] = Instructions.Instructions.OpEnter_C8;  // ENTER imm16, imm8 — Wave 4.5b.2
                Primary[0xC9] = Instructions.Instructions.OpLeave_C9;  // LEAVE — Wave 4.5b.2
            }

            Primary[0xE0] = Instructions.Instructions.OpLoopnz_E0;
            Primary[0xE1] = Instructions.Instructions.OpLoopz_E1;
            Primary[0xE2] = Instructions.Instructions.OpLoop_E2;
            Primary[0xE3] = Instructions.Instructions.OpJcxz_E3;
        }

        /// <summary>
        /// Wire the Phase-4 string-primitive opcodes — MOVS / CMPS / SCAS /
        /// LODS / STOS, byte and word forms. REP / REPE / REPNE prefix
        /// handling is baked into each handler.
        /// </summary>
        private void RegisterStringOpcodes()
        {
            Primary[0xA4] = Instructions.Instructions.OpMovs_A4_Byte;
            Primary[0xA5] = Instructions.Instructions.OpMovs_A5_Word;
            Primary[0xA6] = Instructions.Instructions.OpCmps_A6_Byte;
            Primary[0xA7] = Instructions.Instructions.OpCmps_A7_Word;
            Primary[0xAA] = Instructions.Instructions.OpStos_AA_Byte;
            Primary[0xAB] = Instructions.Instructions.OpStos_AB_Word;
            Primary[0xAC] = Instructions.Instructions.OpLods_AC_Byte;
            Primary[0xAD] = Instructions.Instructions.OpLods_AD_Word;
            Primary[0xAE] = Instructions.Instructions.OpScas_AE_Byte;
            Primary[0xAF] = Instructions.Instructions.OpScas_AF_Word;
        }

        /// <summary>
        /// Wire the Phase-4 software-interrupt + halt opcodes — INT 3,
        /// INT imm8, INTO, HLT. IRET is wired with the control-flow family.
        /// </summary>
        private void RegisterInterruptsOpcodes()
        {
            Primary[0xCC] = Instructions.Instructions.OpInt3_CC;
            Primary[0xCD] = Instructions.Instructions.OpInt_CD_Imm;
            Primary[0xCE] = Instructions.Instructions.OpInto_CE;
            Primary[0xF4] = Instructions.Instructions.OpHlt_F4;
        }

        /// <summary>Wire the Phase-4 I/O-port opcodes — <c>0xE4..0xE7</c>, <c>0xEC..0xEF</c>.</summary>
        private void RegisterIoOpcodes()
        {
            Primary[0xE4] = Instructions.Instructions.OpIn_E4_AlImm;
            Primary[0xE5] = Instructions.Instructions.OpIn_E5_AxImm;
            Primary[0xE6] = Instructions.Instructions.OpOut_E6_ImmAl;
            Primary[0xE7] = Instructions.Instructions.OpOut_E7_ImmAx;
            Primary[0xEC] = Instructions.Instructions.OpIn_EC_AlDx;
            Primary[0xED] = Instructions.Instructions.OpIn_ED_AxDx;
            Primary[0xEE] = Instructions.Instructions.OpOut_EE_DxAl;
            Primary[0xEF] = Instructions.Instructions.OpOut_EF_DxAx;
        }

        /// <summary>Wire the Phase-4 BCD / ASCII adjust opcodes — AAA / AAS / AAM / AAD / DAA / DAS.</summary>
        private void RegisterBcdOpcodes()
        {
            Primary[0x37] = Instructions.Instructions.OpAaa_37;
            Primary[0x3F] = Instructions.Instructions.OpAas_3F;
            Primary[0xD4] = Instructions.Instructions.OpAam_D4;
            Primary[0xD5] = Instructions.Instructions.OpAad_D5;
            Primary[0x27] = Instructions.Instructions.OpDaa_27;
            Primary[0x2F] = Instructions.Instructions.OpDas_2F;
        }

        /// <summary>
        /// Wire the Phase-4 miscellaneous opcodes — XCHG / XLAT / LEA /
        /// LDS / LES / CBW / CWD / WAIT / ESC. 0x90 stays NOP from the
        /// scaffold (== XCHG AX,AX).
        /// </summary>
        private void RegisterMiscOpcodes()
        {
            Primary[0x86] = Instructions.Instructions.OpXchg_86_RmR_Byte;
            Primary[0x87] = Instructions.Instructions.OpXchg_87_RmR_Word;
            // 0x91..0x97 — XCHG AX, r16. 0x90 stays NOP (= XCHG AX, AX).
            for (int op = 0x91; op <= 0x97; op++)
            {
                Primary[op] = Instructions.Instructions.OpXchg_90_AxR16;
            }
            Primary[0xD7] = Instructions.Instructions.OpXlat_D7;
            Primary[0x8D] = Instructions.Instructions.OpLea_8D;
            Primary[0xC5] = Instructions.Instructions.OpLds_C5;
            Primary[0xC4] = Instructions.Instructions.OpLes_C4;
            Primary[0x98] = Instructions.Instructions.OpCbw_98;
            Primary[0x99] = Instructions.Instructions.OpCwd_99;
            Primary[0x9B] = Instructions.Instructions.OpWait_9B;
            // 0xD8..0xDF — ESC (FPU coprocessor passthrough).
            for (int op = 0xD8; op <= 0xDF; op++)
            {
                Primary[op] = Instructions.Instructions.OpEsc_D8;
            }

            // RCA 2026-05-17: 0xD6 SALC (undocumented) — see InstructionsMisc.cs.
            Primary[0xD6] = Instructions.Instructions.OpSalc_D6;
        }

        /// <summary>
        /// Fallback handler for opcodes that have not been wired up yet.
        /// Real 8086 silicon treats most invalid encodings as silent NOP or
        /// hang depending on the encoding; the briefing chose the safer
        /// "log + treat as NOP" route. Advances IP by zero — the prefix /
        /// fetch loop already consumed the opcode byte.
        /// </summary>
        internal static void OpInvalid(ref CpuState8086 state)
        {
            Logger.Log(
                $"[8086] Invalid / unimplemented opcode 0x{state.CurrentOpcode:X2} at CS:{state.CS:X4} EIP:{state.InstructionStartEip:X8}",
                Logger.LogLevel.CPU);

            // The 80186 introduced the #UD (invalid-opcode, INT 6) exception: any opcode that
            // decodes to no valid instruction faults. The 8086/8088 have NO #UD — they execute
            // undefined encodings unpredictably, so there we just log and fall through.
            // #UD is a FAULT: the saved CS:IP must point at the faulting instruction, so restore
            // the captured start IP before dispatch (mirrors OpBound_62's #BR). This is what an
            // Award/AMI 286 BIOS "PROCESSOR EXCEPTION INTERRUPTS" POST step verifies by executing
            // an illegal opcode (e.g. a 386-only MOV r,CRn) and expecting vector 6.
            if (state.IllegalFormRaisesUd)   // true on 80186+, false on 8086/8088
            {
                state.EIP = state.InstructionStartEip;   // full 32-bit fault rewind
                MemoryAccess.DropFetchBlock(ref state);
                Instructions.Instructions.RaiseInterrupt(ref state, 6);
            }
        }

        /// <summary>NOP — opcode 0x90. No flag effects, single-byte instruction.</summary>
        // Clock cycles per CPU (see CyclesAttribute): Reg = register operands or none, Mem = memory operand without the address cost; not yet checked against a manual.
        [Cycles(CpuLevel.Intel8086, Reg = 3, Source = "8086 Family User's Manual (9800722-03, Oct 1979), Table 2-21 page 2-62; also measured as 3 on a real 8086 (SingleStepTests hardware recordings, 90)")]
        [Cycles(CpuLevel.Intel80186, Reg = 3, Source = "iAPX 86,88,186,188 Programmer's Reference (210911-001, 1983) page 3-121, printed as 3(3)")]
        [Cycles(CpuLevel.Intel80286, Reg = 3, Source = "80286 PRM (210498-005, 1987) page B-78")]
        // 80386 and 80486 (see CyclesAttribute): copied from Intel's manuals; Mem is the WHOLE memory-form count, address included.
        [Cycles(CpuLevel.Intel80386, Reg = 3, Source = "80386 PRM (1986), 386INTEL.PT2 line 7332")]
        [Cycles(CpuLevel.Intel80486, Reg = 1, Source = "i486 PRM (1992), ch26 486prm.txt line 31446 (clock blank in OCR; PDF p.719 shows 1); App E 486prm.txt line 35113 (page E-3, PDF p.815)")]
        internal static void OpNop(ref CpuState8086 state)
        {
            // Single-byte NOP — fetch already advanced IP past the opcode.
            // Timing is applied CENTRALLY in Cpu8086.ExecuteOne from the
            // opcode→slot map (see docs/cycle-timing-good-enough.md); handlers
            // carry NO timing code except the few runtime-variable ones.
            _ = state;
        }

        /// <summary>
        /// Wave 4.5b.1 placeholder for opcode slots that exist on 80186 and
        /// later silicon but whose real handler has not yet been ported
        /// from the legacy in this sub-wave. Distinct from
        /// <see cref="OpInvalid"/> so the per-CpuLevel dispatch-table test
        /// can see "a 80186+ table has SOMETHING at 0x60 (PUSHA), an 8088
        /// table has the Jcc-alias handler". Behaviour at runtime is the
        /// same as <see cref="OpInvalid"/> (logs and falls through) so
        /// running 80186+ code against this placeholder is loud and safe.
        /// </summary>
        internal static void Op186Placeholder(ref CpuState8086 state)
        {
            Logger.Log(
                $"[8086] 80186+ opcode 0x{state.CurrentOpcode:X2} not yet ported (Wave 4.5b sub-wave pending) at CS:{state.CS:X4} IP:{(state.IP - 1) & 0xFFFF:X4}",
                Logger.LogLevel.CPU);
        }

        /// <summary>
        /// Wave 4.5b.1 placeholder for 80486+ Secondary-table opcode slots
        /// (CPUID at <c>0x0F 0xA2</c>, BSWAP r32 at <c>0x0F 0xC8..0xCF</c>).
        /// Distinct from <see cref="OpInvalid"/> so the per-CpuLevel
        /// dispatch-table test can verify the filter populated the slot
        /// for 80486 instances and left it OpInvalid for 80386 / 80286.
        /// </summary>
        internal static void Op486Placeholder(ref CpuState8086 state)
        {
            Logger.Log(
                $"[8086] 80486+ secondary opcode 0x0F 0x{state.CurrentOpcode:X2} not yet ported (Wave 4.5b sub-wave pending) at CS:{state.CS:X4} IP:{(state.IP - 1) & 0xFFFF:X4}",
                Logger.LogLevel.CPU);
        }

        /// <summary>
        /// 80286+ two-byte instruction escape — opcode 0x0F. Reads the next
        /// byte and dispatches through the per-instance
        /// <see cref="Secondary"/> table. Wired into <see cref="Primary"/>[0x0F]
        /// only when the CPU level is 80286 or later (init-time gating, no
        /// hot-path CpuLevel branch). On 8086 / 80186 the slot stays
        /// at <see cref="OpInvalid"/> (silicon-correct: 0x0F decoded as
        /// POP CS on the original 8086 but no production code uses it).
        /// </summary>
        /// <remarks>
        /// <b>Per-instance Secondary lookup.</b> Wave 4.5b.1 moved the
        /// Secondary array off the static class onto the
        /// <see cref="DispatchTable"/> instance, so this dispatcher needs
        /// the per-instance table. It's resolved by reading
        /// <see cref="CpuState8086.DispatchTable"/> — Cpu8086's constructor
        /// stashes a reference there so handlers (which receive only
        /// <c>ref CpuState8086</c>) can chain through to the table without
        /// holding a Cpu8086 reference themselves.
        /// </remarks>
        internal static void OpTwoByteEscape(ref CpuState8086 state)
        {
            byte op2 = MemoryAccess.FetchByte(ref state);
            // Stash the secondary opcode so trace / logging shows what the
            // escape resolved to. The primary 0x0F is gone — we promote
            // op2 into CurrentOpcode so Op486Placeholder etc. log the
            // resolved byte without needing a separate Secondary field.
            state.CurrentOpcode = op2;
            DispatchTable? table = state.DispatchTable;
            if (table != null)
            {
                table.Secondary[op2](ref state);
            }
            else
            {
                Logger.Log(
                    $"[8086] 0x0F escape but DispatchTable not wired into CpuState; opcode 0x{op2:X2} at CS:{state.CS:X4}",
                    Logger.LogLevel.CPU);
            }
        }
    }
}
