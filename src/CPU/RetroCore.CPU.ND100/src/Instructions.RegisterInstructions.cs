//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.Intrinsics.X86;
using System.Text;
using System.Threading.Tasks;

using Microsoft.VisualBasic;
using static System.Runtime.InteropServices.JavaScript.JSType;


// Status:
//	Implemented: Inter-level Register Instructions
//  Implemented Register Block Instructions (SRB + LRB) and test code


namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Register Block Instructions

        /*

		Chapter 3.3.2, page 3-57 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+-------+---------+
		|15  -    7 | 6 - 3	| 2  -  0 | 
		+-----------+-------+---------+
		| LRB       | level |  0 0 0  |
		| SRB       | level |  0 1 0  |
		+-----------+-------+---------+
		

		*/

        /// <summary>
        /// SRB - Store Register Block
        /// Code: 152 4n2
        /// Format: SRB &lt;level* 10B&gt;
        ///
        /// The instruction SRB &lt;level * 10&gt; (octal) stores the contents of the register block on the program level specified in the level field of the instruction.
        /// The specified register block is stored in succeeding memory locations starting at the location specified by the contents of the X register.
        ///
        /// If the current program level is specified, the stored P register points to the instruction following SRB.
        /// 
        /// The SRB instruction is privileged.
        /// </summary>
        public void SRB()
        {
            uint address = (ushort)regs.currentRegisters.X;


            byte sts = regs.generalRegisters[regs.fetched.rLevel].STS.ReadBits();

            ushort p = regs.ReadInternalRegister(ROPRegister.P, regs.fetched.rLevel);

            //If the current program level is specified, the stored P register points to the instruction following SRB.
            if (regs.PIL == regs.fetched.rLevel)
            {
                p++;
            }

            cpu.WriteVirtualMemory(address, p, CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 1, regs.ReadInternalRegister(ROPRegister.X, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 2, regs.ReadInternalRegister(ROPRegister.T, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 3, regs.ReadInternalRegister(ROPRegister.A, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 4, regs.ReadInternalRegister(ROPRegister.D, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 5, regs.ReadInternalRegister(ROPRegister.L, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 6, sts, CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory(address + 7, regs.ReadInternalRegister(ROPRegister.B, regs.fetched.rLevel), CpuND100.PageTable.AlternativePageTable);
        }


        /// <summary>
        /// LRB - Load register Block
        /// Code: 152 6n2
        /// Format: SRB &lt;level* 10&gt;
        /// 
        /// The instruction &lt;LRB level * 10B&gt; loads the contents  of the register block on program level specified in the
        /// level field of the instruction.
        ///
        /// The specified register block is  loaded by the contents of succeeding memory locations starting at the location
        /// specified by the contents of the X register.
        /// 
        /// If the current program level is specified, the P register is not affected.
        ///
        /// The LBR instruction is privileged
        /// </summary>
        public void LRB()
        {
            uint address = (ushort)regs.currentRegisters.X;


            if (regs.fetched.rLevel != regs.PIL)
            {
                // Only load P if its not the current level
                regs.WriteInternalRegister(ROPRegister.P, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.AlternativePageTable));
            }

            regs.WriteInternalRegister(ROPRegister.X, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 1, CpuND100.PageTable.AlternativePageTable));
            regs.WriteInternalRegister(ROPRegister.T, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 2, CpuND100.PageTable.AlternativePageTable));
            regs.WriteInternalRegister(ROPRegister.A, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 3, CpuND100.PageTable.AlternativePageTable));
            regs.WriteInternalRegister(ROPRegister.D, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 4, CpuND100.PageTable.AlternativePageTable));
            regs.WriteInternalRegister(ROPRegister.L, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 5, CpuND100.PageTable.AlternativePageTable));

            regs.generalRegisters[regs.fetched.rLevel].STS.WriteBits((byte)cpu.ReadVirtualMemory(address + 6, CpuND100.PageTable.AlternativePageTable));
            cpu.CheckForInterruptSTS_Z();

            regs.WriteInternalRegister(ROPRegister.B, regs.fetched.rLevel, (ushort)cpu.ReadVirtualMemory(address + 7, CpuND100.PageTable.AlternativePageTable));
        }


        #endregion Register Block Instructions

        #region Inter-level Register Instructions


        /*

		Chapter 3.3.3, page 3-59 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		+-----------+-------+---------+
		|15  -    7 | 6 - 3	| 2  -  0 | 
		+-----------+-------+---------+
		| IRR       | level |  dr     |
		| IRW       | level |  dr     |
		+-----------+-------+---------+

		*/

        /// <summary>
        /// IRR - Inter-Register Read
        /// Code 0153600
        ///
        /// This instruction is used to read into the A register on current program level one of the general registers inside/outside the current program level.
        /// If bits 0-2 are zero, the status registers on the specified program level will be read into the A register bits 0-7, with bits 8-15 cleared.
        /// The IRR instruction is privileged.
        /// </summary>
        public void IRR()
        {
            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                // Read STS
                regs.currentRegisters.A = regs.generalRegisters[regs.fetched.rLevel].STS.ReadBits();
            }
            else
            {
                regs.currentRegisters.A = regs.ReadInternalRegister(regs.fetched.roDst, regs.fetched.rLevel);
            }
        }

        /// <summary>
        /// IRW - Inter-Register Write
        ///
        /// Note: This instruction results in a no-operation if the A register of the current program level is used
        /// </summary>
        public void IRW()
        {

            if ((regs.fetched.rLevel == regs.PIL) && (regs.fetched.roDst == ROPRegister.A))
                return; // A on same level, do nothing (Write from A to A on same level== NOP)

            if ((regs.fetched.rLevel == regs.PIL) && (regs.fetched.roDst == ROPRegister.P))
                return; // P on same level, do nothing (Because this is what the microcode does)


            if (regs.fetched.roDst == ROPRegister.Invalid)
            {
                // Update STS
                regs.generalRegisters[regs.fetched.rLevel].STS.WriteBits((byte)regs.currentRegisters.A);
                cpu.CheckForInterruptSTS_Z();

            }
            else
            {
                regs.WriteInternalRegister(regs.fetched.roDst, regs.fetched.rLevel, (ushort)regs.currentRegisters.A);
            }
        }

        #endregion Inter-level Register Instructions
    }
}
