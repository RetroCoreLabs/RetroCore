//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.Z80
{
    /// <summary>
    /// Z80 instruction-set container. Holds <b>seven flat 256-entry dispatch
    /// tables</b> — one per Z80 prefix family — so hot-path opcode lookup is
    /// a single indexed array access (<c>O(1)</c>, bounds check elided for
    /// <c>byte</c> indices). This matches the pattern proven on the 8080 port
    /// and replaces the legacy <c>Dictionary</c>-backed dispatch.
    ///
    /// <para><b>The seven tables:</b></para>
    /// <list type="table">
    ///   <item><term><see cref="RootTable"/></term><description>Main table — unprefixed opcodes. 8080-compatible for the common subset, plus Z80-unique opcodes (DJNZ, JR, EX AF/AF', EXX, index registers access — the latter enter via DD/FD prefix).</description></item>
    ///   <item><term><see cref="CbTable"/></term><description>CB-prefixed — bit manipulation (BIT, RES, SET), shifts (SLA, SRA, SRL, SLL), rotates (RLC, RRC, RL, RR).</description></item>
    ///   <item><term><see cref="DdTable"/></term><description>DD-prefixed — IX-based addressing variants of the main table. Unused entries fall back to <see cref="RootTable"/> (prefix consumed 4 T-states).</description></item>
    ///   <item><term><see cref="EdTable"/></term><description>ED-prefixed — extended instructions (LDIR, CPIR, RLD, IN r,(C), OUT (C),r, block I/O). Unused entries are 2-byte NOPs (8 T-states).</description></item>
    ///   <item><term><see cref="FdTable"/></term><description>FD-prefixed — IY-based addressing variants of the main table. Unused entries fall back to <see cref="RootTable"/>.</description></item>
    ///   <item><term><see cref="DdcbTable"/></term><description>DDCB-prefixed — IX-based bit manipulation (<c>BIT 7,(IX+d)</c>, <c>RES 0,(IX+d)</c>, <c>SET 3,(IX+d)</c>).</description></item>
    ///   <item><term><see cref="FdcbTable"/></term><description>FDCB-prefixed — IY-based bit manipulation.</description></item>
    /// </list>
    ///
    /// <para>Construction populates the tables lazily — stage-2 of the Z80 port
    /// fills them in by category (root first, then CB, then DD/FD, then ED,
    /// then DDCB/FDCB). Slots that are still null at fetch time are treated
    /// as illegal-instruction (root) or 2-byte NOP (ED) per silicon behaviour.</para>
    /// </summary>
    public partial class Z80Instructionset : IInstructionset
    {
        /// <summary>Main (unprefixed) dispatch table. 256 entries. Slot 0x00 is NOP, 0x76 is HALT, etc.</summary>
        public readonly Z80Instruction?[] RootTable = new Z80Instruction?[256];

        /// <summary>CB-prefixed dispatch table. All 256 slots used — CB instructions cover every combination of BIT/RES/SET × bit-position × register/memory.</summary>
        public readonly Z80Instruction?[] CbTable = new Z80Instruction?[256];

        /// <summary>DD-prefixed dispatch table. Sparse — only opcodes that touch HL get an IX variant; the rest are null and fall back to root.</summary>
        public readonly Z80Instruction?[] DdTable = new Z80Instruction?[256];

        /// <summary>ED-prefixed dispatch table. Sparse — only a handful of extended opcodes are valid; the rest are treated as 2-byte NOP (8 T-states) per Zilog's documented behaviour.</summary>
        public readonly Z80Instruction?[] EdTable = new Z80Instruction?[256];

        /// <summary>FD-prefixed dispatch table. Mirror of <see cref="DdTable"/> but using IY instead of IX.</summary>
        public readonly Z80Instruction?[] FdTable = new Z80Instruction?[256];

        /// <summary>DDCB-prefixed dispatch table. 256 entries — same density as <see cref="CbTable"/>. Displacement byte precedes the opcode in the instruction stream.</summary>
        public readonly Z80Instruction?[] DdcbTable = new Z80Instruction?[256];

        /// <summary>FDCB-prefixed dispatch table. Mirror of <see cref="DdcbTable"/> but using IY instead of IX.</summary>
        public readonly Z80Instruction?[] FdcbTable = new Z80Instruction?[256];

        private readonly CpuZ80 _cpu;
        private readonly Z80Registers _regs;

        // The bus the instructions read and write data on: the machine's, or while a debugger watches one in front of
        // it that reports each access. Bytes of the instruction itself come from the CPU's Bus.
        private ISystemBus _bus;

        private int _instructionCount;

        /// <summary>
        /// The bus for data. See <see cref="CpuZ80.WatchLogicalAccesses"/>.
        /// </summary>
        internal ISystemBus DataBus
        {
            get => _bus;
            set => _bus = value;
        }

        /// <summary>Total number of registered (non-null) entries across all seven tables. Used by diagnostics.</summary>
        public int InstructionCount => _instructionCount;

        /// <summary>
        /// Construct the instruction set for <paramref name="cpu"/>. Strongly-typed
        /// constructor parameters per PACKAGE-STANDARD.md §6.12 — no
        /// <c>CpuContext</c>, no generics, no runtime casts.
        /// </summary>
        public Z80Instructionset(CpuZ80 cpu, Z80Registers regs, ISystemBus bus)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
            _regs = regs ?? throw new ArgumentNullException(nameof(regs));
            _bus = bus ?? throw new ArgumentNullException(nameof(bus));

            initializeInstructions();
        }

        /// <summary>
        /// Populate the dispatch tables. Each instruction category is
        /// registered by its own partial-class file (one method per category)
        /// so the implementation stays reviewable. Stage-2 leaves the tables
        /// empty — handlers land in follow-up commits.
        /// </summary>
        internal void initializeInstructions()
        {
            // Handlers are split across partial-class files by instruction
            // family so each commit lands a reviewable chunk. Stage 3a covers
            // the no-flag group — load / exchange / stack / unconditional
            // control — in Z80Instructionset.Load.cs.
            //
            // Coming in subsequent stages:
            //   - Arithmetic / logic (ADD / SUB / AND / OR / XOR / CP / INC / DEC) — Z80-specific N/H/P-V/X/U flag semantics.
            //   - Rotates on the main table (RLCA / RRCA / RLA / RRA).
            //   - Conditional control (JP cc / JR cc / CALL / CALL cc / RET / RET cc / RST / DJNZ).
            //   - Prefixed instruction sets (CB / DD / ED / FD / DDCB / FDCB).
            RegisterLoadAndSimpleControl();
            RegisterArithmeticLogicRotate();
            RegisterConditionalControl();
            RegisterPortIO();
            RegisterCBPrefix();
            RegisterDDFDPrefix();
            RegisterEDPrefix();
            RegisterDDCBFDCBPrefix();
        }

        /// <summary>
        /// Resolve an opcode on the main (unprefixed) dispatch path. Called
        /// by <see cref="IInstructionset"/>; the Z80 fetch pipeline picks the
        /// right prefix table directly and doesn't route through here.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public InstructionBase? LookupInstruction(byte opcode)
        {
            return RootTable[opcode];
        }

        /// <summary>Fast-path lookup returning the typed <see cref="Z80Instruction"/> directly — no upcast through <see cref="InstructionBase"/>.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Z80Instruction? Lookup(byte opcode) => RootTable[opcode];

        /// <summary>Dump every registered opcode across all seven prefix tables as a human-readable string — used by diagnostic tooling.</summary>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> list = new List<string>();

            DumpTable(list, RootTable, "root");
            DumpTable(list, CbTable, "CB  ");
            DumpTable(list, DdTable, "DD  ");
            DumpTable(list, EdTable, "ED  ");
            DumpTable(list, FdTable, "FD  ");
            DumpTable(list, DdcbTable, "DDCB");
            DumpTable(list, FdcbTable, "FDCB");

            list.Add($"Total number of registered opcodes across all tables: {_instructionCount}");
            return list;
        }

        private static void DumpTable(List<string> sink, Z80Instruction?[] table, string label)
        {
            for (int i = 0; i < table.Length; i++)
            {
                Z80Instruction? instr = table[i];
                if (instr == null) continue;
                sink.Add($"[{label}] {i:X2} {instr.OpCodeName.PadRight(10, ' ')} cycles={instr.Cycles}");
            }
        }

        /// <summary>
        /// Register an instruction into one of the dispatch tables. The
        /// partial-class handler files call this (usually via one of the
        /// category-specific helpers — e.g., <c>AddRoot(...)</c>) while
        /// building the tables at CPU construction time.
        /// </summary>
        private void AddToTable(Z80Instruction?[] table, Z80Instruction instr)
        {
            byte idx = (byte)instr.OpCode;
            if (table[idx] != null)
            {
                throw new InvalidOperationException(
                    $"Opcode 0x{idx:X2} already registered in table for prefix {instr.Prefix}.");
            }
            table[idx] = instr;
            _instructionCount++;
        }

        // ── Per-prefix registration helpers (used by the partial-class handler files) ─────

        /// <summary>Register a main-table (no-prefix) instruction.</summary>
        internal void AddRoot(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(RootTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.None, operand, undocumented));
        }

        /// <summary>Register a CB-prefixed instruction (bit manipulation, shifts, rotates).</summary>
        internal void AddCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(CbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.CB, Z80OperandKind.None, undocumented));
        }

        /// <summary>Register a DD-prefixed instruction (IX-based addressing).</summary>
        internal void AddDD(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(DdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.DD, operand, undocumented));
        }

        /// <summary>Register an ED-prefixed instruction (extended).</summary>
        internal void AddED(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(EdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.ED, operand, undocumented));
        }

        /// <summary>Register an FD-prefixed instruction (IY-based addressing).</summary>
        internal void AddFD(byte opcode, string name, InstructionExecute handler, byte cycles, Z80OperandKind operand = Z80OperandKind.None, bool undocumented = false)
        {
            AddToTable(FdTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.FD, operand, undocumented));
        }

        /// <summary>Register a DDCB-prefixed instruction (IX-based bit manipulation; displacement precedes opcode).</summary>
        internal void AddDDCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(DdcbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.DDCB, Z80OperandKind.None, undocumented));
        }

        /// <summary>Register an FDCB-prefixed instruction (IY-based bit manipulation).</summary>
        internal void AddFDCB(byte opcode, string name, InstructionExecute handler, byte cycles, bool undocumented = false)
        {
            AddToTable(FdcbTable, new Z80Instruction(opcode, name, handler, cycles, Z80Prefix.FDCB, Z80OperandKind.None, undocumented));
        }
    }
}
