//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.CPU.ND500.Servicer;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// The trap enables of a process in its register block, as the ND-500 keeps them.
    /// </summary>
    /// <remarks>
    /// The ND-500 microprogram (CONT-STORE-10611) reads and writes these words in the 256 bytes of the process, which it finds with the process
    /// number shifted left 8 (011527B and 011542B):
    ///  - 164B and 170B: OTE1 and OTE2. 174B and 200B: CTE1 and CTE2. 204B and 210B: MTE1 and MTE2.
    ///  - 214B and 220B: TEMM1 and TEMM2, the mask of the bits that OTE1:= and OTE2:= may change (012504B, 012522B).
    ///  - 270B and 274B: the status that ENTT keeps outside the trap frame (011712B, 011714B). RETT reads it (011760B, 011762B).
    ///  - 234B: 1 while a trap handler runs. ENTT sets it (011731B), RETT clears it (011756B).
    ///
    /// The traps that are on are own OR mother's, and mother's alone in a handler (011576B to 011603B). The own word keeps its value meanwhile.
    /// SINTRAN's swapper reads PRT (bit 29) of word 164B after a page fault, and the domain information table has zeroes in these places.
    /// The ND-5000 has them in the domain information table instead: CED_TO_DIT before each of its trap words (012134B, 012223B).
    /// </remarks>
    public partial class CpuND500
    {
        private const uint BlockOwnTrapEnables = 0x74;      // 164B, eight words in a row
        private const uint BlockTrapEnableMask = 0x8C;      // 214B
        private const uint BlockInsideHandler = 0x9C;       // 234B
        private const uint BlockKeptStatus = 0xB8;          // 270B, two words in a row

        // The register block of the process that is loaded. Null: none was loaded from a block, or this is an ND-5000.
        private uint? _processBlock;

        /// <summary>
        /// True when the trap enables of the loaded process are in its register block.
        /// </summary>
        internal bool TrapEnablesAreInProcessBlock => _processBlock.HasValue;

        /// <summary>
        /// Takes the trap enables of a process from its register block.
        /// </summary>
        /// <param name="block">
        /// Address of the block.
        /// </param>
        private void LoadTrapWordsFromProcessBlock(uint block)
        {
            if (Generation != Nd500Generation.ND500)
            {
                _processBlock = null;
                return;
            }

            _processBlock = block;
            regs.OTE1 = ReadPhysical32(block + BlockOwnTrapEnables);
            regs.OTE2 = ReadPhysical32(block + BlockOwnTrapEnables + 4);
            regs.CTE1 = ReadPhysical32(block + BlockOwnTrapEnables + 8);
            regs.CTE2 = ReadPhysical32(block + BlockOwnTrapEnables + 12);
            regs.MTE1 = ReadPhysical32(block + BlockOwnTrapEnables + 16);
            regs.MTE2 = ReadPhysical32(block + BlockOwnTrapEnables + 20);
            regs.TEMM1 = ReadPhysical32(block + BlockTrapEnableMask);
            regs.TEMM2 = ReadPhysical32(block + BlockTrapEnableMask + 4);

            ProcessControlBlock pcb = GetPCB((byte)regs.CED);
            pcb.InsideTrapHandler = ReadPhysical32(block + BlockInsideHandler) != 0;
            pcb.SavedOTE1 = regs.OTE1;
            pcb.SavedOTE2 = regs.OTE2;
            pcb.KeptST1 = ReadPhysical32(block + BlockKeptStatus);
            pcb.KeptST2 = ReadPhysical32(block + BlockKeptStatus + 4);
            if (pcb.InsideTrapHandler)
            {
                regs.OTE1 = 0;
                regs.OTE2 = 0;
            }
        }

        /// <summary>
        /// Puts the trap enables of the loaded process back in its register block.
        /// </summary>
        /// <param name="block">
        /// Address of the block.
        /// </param>
        private void StoreTrapWordsInProcessBlock(uint block)
        {
            ProcessControlBlock pcb = GetPCB((byte)regs.CED);
            WritePhysical32(block + BlockOwnTrapEnables, pcb.InsideTrapHandler ? pcb.SavedOTE1 : regs.OTE1);
            WritePhysical32(block + BlockOwnTrapEnables + 4, pcb.InsideTrapHandler ? pcb.SavedOTE2 : regs.OTE2);
            WritePhysical32(block + BlockOwnTrapEnables + 8, regs.CTE1);
            WritePhysical32(block + BlockOwnTrapEnables + 12, regs.CTE2);
            WritePhysical32(block + BlockOwnTrapEnables + 16, regs.MTE1);
            WritePhysical32(block + BlockOwnTrapEnables + 20, regs.MTE2);
            WritePhysical32(block + BlockTrapEnableMask, regs.TEMM1);
            WritePhysical32(block + BlockTrapEnableMask + 4, regs.TEMM2);
            WritePhysical32(block + BlockInsideHandler, pcb.InsideTrapHandler ? 1u : 0u);
            WritePhysical32(block + BlockKeptStatus, pcb.KeptST1);
            WritePhysical32(block + BlockKeptStatus + 4, pcb.KeptST2);
        }

        /// <summary>
        /// Keeps the status outside the trap frame, where the trap handler cannot change it.
        /// </summary>
        /// <remarks>
        /// The ND-500 has the two words in the register block of the process, the ND-5000 in the domain information table (216B and 222B).
        /// </remarks>
        /// <param name="pcb">
        /// The domain that handles the trap.
        /// </param>
        internal void KeepTrapStatus(ProcessControlBlock pcb)
        {
            pcb.KeptST1 = regs.ST.ST1;
            pcb.KeptST2 = regs.ST.ST2;
            if (Generation == Nd500Generation.ND5000 && regs.DitConfigured)
            {
                uint entry = regs.DITBASE + (uint)((byte)regs.CED * DIT_ENTRY_SIZE);
                WriteMemory32(entry + DIT_TRAP_ST1_OFFSET, pcb.KeptST1);
                WriteMemory32(entry + DIT_TRAP_ST2_OFFSET, pcb.KeptST2);
            }
        }

        /// <summary>
        /// Gives the status that <see cref="KeepTrapStatus"/> kept.
        /// </summary>
        /// <param name="pcb">
        /// The domain that handles the trap.
        /// </param>
        /// <param name="st1">
        /// The first status word.
        /// </param>
        /// <param name="st2">
        /// The second status word.
        /// </param>
        internal void ReadKeptTrapStatus(ProcessControlBlock pcb, out uint st1, out uint st2)
        {
            if (Generation == Nd500Generation.ND5000 && regs.DitConfigured)
            {
                uint entry = regs.DITBASE + (uint)((byte)regs.CED * DIT_ENTRY_SIZE);
                st1 = ReadMemory32(entry + DIT_TRAP_ST1_OFFSET);
                st2 = ReadMemory32(entry + DIT_TRAP_ST2_OFFSET);
                return;
            }

            st1 = pcb.KeptST1;
            st2 = pcb.KeptST2;
        }
    }
}
