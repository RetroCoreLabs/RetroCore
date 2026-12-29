//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RetroCore.Abstractions;
using RetroCore.CPU.Base;

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Motorola 6809 instruction set — hosts three 256-entry flat dispatch
    /// tables (root, <c>0x10</c>-prefix, <c>0x11</c>-prefix) plus the handler
    /// implementations in a sibling set of partial-class files grouped by
    /// category (Accumulator8 / Accumulator16 / Branch / Index / InterRegister
    /// / Memory / Bit / Misc / Helpers).
    /// </summary>
    /// <remarks>
    /// <para>The 6809's unprefixed opcodes occupy the root table (most opcodes
    /// land here). The <c>0x10</c> prefix extends the encoding with long
    /// branches, <c>LDY</c> / <c>STY</c> / <c>CMPY</c> / <c>CMPD</c>, <c>LDS</c>
    /// / <c>STS</c>, and <c>SWI2</c>. The <c>0x11</c> prefix adds <c>CMPU</c>,
    /// <c>CMPS</c>, and <c>SWI3</c>. Every fetch first looks the opcode byte up
    /// in the appropriate table; missing entries are treated as illegal
    /// instructions.</para>
    /// </remarks>
    public partial class MC6809Instructionset : IInstructionset
    {
        private readonly CpuMC6809 _cpu;
        private readonly MC6809Registers _regs;

        // The bus the instructions read and write data on: the machine's, or while a debugger watches one in front of
        // it that reports each access. The bytes of an instruction are read by the CPU's fetch, on its own Bus.
        private ISystemBus _bus;

        /// <summary>
        /// The bus for data. See <see cref="CpuMC6809.WatchLogicalAccesses"/>.
        /// </summary>
        internal ISystemBus DataBus
        {
            get => _bus;
            set => _bus = value;
        }

        /// <summary>Root dispatch table (no prefix) — one entry per opcode byte.</summary>
        public readonly MC6809Instruction?[] RootTable = new MC6809Instruction?[256];

        /// <summary>0x10-prefix dispatch table — long branches, <c>LDY</c>/<c>STY</c>, <c>CMPY</c>/<c>CMPD</c>, <c>LDS</c>/<c>STS</c>, <c>SWI2</c>.</summary>
        public readonly MC6809Instruction?[] Table10 = new MC6809Instruction?[256];

        /// <summary>0x11-prefix dispatch table — <c>CMPU</c>, <c>CMPS</c>, <c>SWI3</c>.</summary>
        public readonly MC6809Instruction?[] Table11 = new MC6809Instruction?[256];

        /// <summary>
        /// Construct the instruction set. Looks up the CPU-local references
        /// once so instruction handlers can read/write register state directly
        /// (no per-instruction cast, no bus proxy).
        /// </summary>
        public MC6809Instructionset(CpuMC6809 cpu, MC6809Registers regs, ISystemBus bus)
        {
            _cpu = cpu;
            _regs = regs;
            _bus = bus;

            initializeInstructions();
        }

        /// <summary>Populate all three dispatch tables — filled in by the handler partial classes.</summary>
        private partial void initializeInstructions();

        /// <summary>Number of populated entries across all three tables — used by <see cref="IInstructionset"/> consumers for coverage reports.</summary>
        public int InstructionCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < 256; i++)
                {
                    if (RootTable[i] != null) count++;
                    if (Table10[i] != null) count++;
                    if (Table11[i] != null) count++;
                }
                return count;
            }
        }

        /// <summary>Look up a root-table opcode. Returns null when the opcode is unregistered.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MC6809Instruction? Lookup(byte opcode) => RootTable[opcode];

        /// <summary>Look up a 0x10-prefixed opcode. Returns null when the opcode is unregistered.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MC6809Instruction? Lookup10(byte opcode) => Table10[opcode];

        /// <summary>Look up a 0x11-prefixed opcode. Returns null when the opcode is unregistered.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public MC6809Instruction? Lookup11(byte opcode) => Table11[opcode];

        /// <summary>Interface surface: root-table lookup. Prefixed lookups go through <see cref="Lookup10"/> / <see cref="Lookup11"/>.</summary>
        InstructionBase? IInstructionset.LookupInstruction(byte opcode) => RootTable[opcode];

        /// <summary>Emit a human-readable dump of every registered opcode across all three tables.</summary>
        public IReadOnlyList<string> DumpOpCodes()
        {
            List<string> lines = new List<string>(512);
            DumpTable(lines, RootTable, MC6809Prefix.None);
            DumpTable(lines, Table10, MC6809Prefix.P10);
            DumpTable(lines, Table11, MC6809Prefix.P11);
            return lines;
        }

        private static void DumpTable(List<string> lines, MC6809Instruction?[] table, MC6809Prefix prefix)
        {
            string prefixText = prefix == MC6809Prefix.None ? "" : $"{(byte)prefix:X2} ";
            for (int i = 0; i < 256; i++)
            {
                MC6809Instruction? inst = table[i];
                if (inst == null) continue;
                lines.Add($"{prefixText}{i:X2}  {inst.OpCodeName,-6}  {inst.AddressingMode,-12}  {inst.Cycles} cyc");
            }
        }

        /// <summary>
        /// Add an instruction descriptor to the root table. Throws if the slot
        /// is already populated — indicates a double-registration bug in the
        /// table builder.
        /// </summary>
        internal void AddRoot(MC6809Instruction inst)
        {
            if (RootTable[inst.OpCode] != null)
                throw new System.InvalidOperationException($"Duplicate root opcode ${inst.OpCode:X2} ({inst.OpCodeName})");
            RootTable[inst.OpCode] = inst;
        }

        /// <summary>Add an instruction descriptor to the 0x10-prefix table.</summary>
        internal void Add10(MC6809Instruction inst)
        {
            if (Table10[inst.OpCode] != null)
                throw new System.InvalidOperationException($"Duplicate 0x10 opcode ${inst.OpCode:X2} ({inst.OpCodeName})");
            Table10[inst.OpCode] = inst;
        }

        /// <summary>Add an instruction descriptor to the 0x11-prefix table.</summary>
        internal void Add11(MC6809Instruction inst)
        {
            if (Table11[inst.OpCode] != null)
                throw new System.InvalidOperationException($"Duplicate 0x11 opcode ${inst.OpCode:X2} ({inst.OpCodeName})");
            Table11[inst.OpCode] = inst;
        }
    }
}
