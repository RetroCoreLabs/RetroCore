//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.Intelx86.CycleTiming
{
    /// <summary>
    /// The clocks of one opcode with one value of the ModR/M reg field, and what the 486's extra clocks
    /// depend on (<see cref="DispatchTable.Clocks"/>).
    /// </summary>
    internal struct InstructionClocks
    {
        /// <summary>Clocks with register operands or no operand.</summary>
        internal int Register;
        /// <summary>Clocks with a memory operand, without those of the effective address.</summary>
        internal int Memory;
        /// <summary>Clocks when the branch is taken (<see cref="CpuState8086.BranchTaken"/>).</summary>
        internal int Taken;
        /// <summary>What it does with its operands; used on the 486 only (<see cref="ExtraClocks486"/>).</summary>
        internal OperandUse Use;

        /// <summary>
        /// Puts the cost arrays of a dispatch table together, one entry for every opcode and reg field.
        /// </summary>
        /// <param name="table">A dispatch table whose cost arrays are filled.</param>
        /// <returns>The entries, in the order of <see cref="DispatchTable.Clocks"/>.</returns>
        internal static InstructionClocks[] Build(DispatchTable table)
        {
            OperandUse[] uses = ExtraClocks486.BuildUses();
            InstructionClocks[] clocks = new InstructionClocks[uses.Length];
            for (int opcode = 0; opcode < 256; opcode++)
            {
                for (int reg = 0; reg < 8; reg++)
                {
                    int entry = (opcode << 3) | reg;
                    clocks[entry] = table.IsGroup[opcode]
                        ? OfGroup(table.GroupCostReg[entry], table.GroupCostMem[entry], uses[entry])
                        : new InstructionClocks { Register = table.CostReg[opcode], Memory = table.CostMem[opcode], Taken = table.CostTaken[opcode], Use = uses[entry] };

                    int twoByte = (DispatchTable.TwoByteOpcodes << 3) + entry;
                    clocks[twoByte] = table.SecondaryIsGroup[opcode]
                        ? OfGroup(table.SecondaryGroupCostReg[entry], table.SecondaryGroupCostMem[entry], uses[twoByte])
                        : new InstructionClocks { Register = table.SecondaryCostReg[opcode], Memory = table.SecondaryCostMem[opcode], Taken = table.SecondaryCostTaken[opcode], Use = uses[twoByte] };
                }
            }
            return clocks;
        }

        // No group instruction sets BranchTaken: only Jcc, JCXZ, LOOP, INTO and SALC do.
        private static InstructionClocks OfGroup(int register, int memory, OperandUse use)
        {
            return new InstructionClocks { Register = register, Memory = memory, Taken = register, Use = use };
        }
    }
}
