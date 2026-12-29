//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Net;

using static RetroCore.CPU.ND100.CpuND100;


// Status: Implemented Store and Load instructions
//
//   Implemented
//		Logical Instructions: ADD, SUB, AND, ORA, MPY (needs test code)
//		Physical Memory Read/Write Instructions (needs test code)
//		Most Arithmetical (test code?)
// Missing:
//  * Arithmetical (floating point)
//  => Implemented in "Instructions.FloatingPoint.cs"
//		FAD
//		FSB
//		FMU
//		FDV
// 



namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Store Instructions

        /// <summary>
        /// STZ - Store zero (Code: 000 000)
        /// Format: STZ &lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The effective location is cleared.
        /// 
        /// Affected: (EL)
        /// </summary>
        public void STZ()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, 0, regs.fetched.pageTable);
        }

        /// <summary>
        /// STA  - Store A register
        /// Code: 004 000
        /// Format: STA &lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The contents of the A register are stored in the effective location.
        /// 
        /// Affected: (EL)
        /// </summary>
        public void STA()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, (ushort)regs.currentRegisters.A, regs.fetched.pageTable);
        }

        /// <summary>
        /// STT - Store T register
        /// Code: 010 000
        /// Format: STT &lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The contents of the T register is stored in the effective location.
        /// 
        /// Affected: (EL)
        /// </summary>
        public void STT()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, (ushort)regs.currentRegisters.T, regs.fetched.pageTable);
        }

        /// <summary>
        /// STX - Store X register
        /// Code: 014 000
        /// Format: STX &lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The contents of the X register are stored in the effective location.The address of this instruction may be modified by the contents of the X register.
        /// 
        /// Affected: (EL)
        /// </summary>
        public void STX()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, (ushort)regs.currentRegisters.X, regs.fetched.pageTable);
        }

        /// <summary>
        /// STD - Store double word
        /// Code: 020 000
        /// Format: STD &lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the A register are stored in the effected location, and the contents of the D register are stored in the effective location plus one.
        /// 
        /// Affected: (EL), (EL + 1)
        /// </summary>
        public void STD()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, (ushort)regs.currentRegisters.A, regs.fetched.pageTable);
            cpu.WriteVirtualMemory((uint)(regs.fetched.EffectiveAddress + 1), (ushort)regs.currentRegisters.D, regs.fetched.pageTable);
        }

        /// <summary>
        /// STF - Store floating accumulator
        /// Code: 030 000
        /// Format: STF &lt;address mode&gt; &lt;disp&gt;
        /// 
        /// The contents of the floating accumulator is stored in three memory Jocations, starting with exponent part in effective location.
        /// 
        /// Affected: (EL), (EL + 1), (EL + 2)
        /// </summary>
        public void STF()
        {
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, (ushort)regs.currentRegisters.T, regs.fetched.pageTable);
            cpu.WriteVirtualMemory((uint)(regs.fetched.EffectiveAddress + 1), (ushort)regs.currentRegisters.A, regs.fetched.pageTable);
            cpu.WriteVirtualMemory((uint)(regs.fetched.EffectiveAddress + 2), (ushort)regs.currentRegisters.D, regs.fetched.pageTable);
        }



        /// <summary>
        /// MIN - Increment memory and skip if zero
        /// Code: 040 000
        ///
        /// Format: MIN &lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// Effective word is read and incremented by one and then stored in the effective location.If the result becomes zero, the next instruction is skipped.
        /// 
        /// Affected: (EL), (P)
        /// </summary>
        public void MIN()
        {
            ushort value = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
            value++;
            cpu.WriteVirtualMemory((uint)regs.fetched.EffectiveAddress, value, regs.fetched.pageTable);

            if (value == 0)
            {
                regs.PC++; // Skip next instruction
            }
        }


        #endregion Store Instructions



        #region Load Instructions
        /// <summary>
        /// LDA - Load A register
        /// Code: 044 000
        /// Format: LDA&lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The effective word is loaded into the A register.
        /// 
        /// Affected: (A)
        /// </summary>
        public void LDA()
        {
            regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
        }

        /// <summary>
        /// LDT - Load T register
        /// Code: 050 000
        /// Format: LDT&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The effective word is loaded into the T register.
        /// 
        /// Affected: (T)
        /// </summary>
        public void LDT()
        {
            regs.currentRegisters.T = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
        }


        /// <summary>
        /// LDX - Load X register
        /// Code: 054 000
        /// Format: LDX&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The effective word is loaded into the T register.
        /// 
        /// Affected: (X)
        /// </summary>
        public void LDX()
        {
            regs.currentRegisters.X = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
        }


        /// <summary>
        /// LDD - Load double word
        /// Code: 024 000
        /// Format: LDD&lt;address mode&gt; &lt;disp.&gt;
        /// 
        /// The contents of the effective location are loaded into the A register, and the contents of the effective location plus one are loaded into the D register.
        /// 
        /// Affected: (A), (D)
        /// </summary>
        public void LDD()
        {
            regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
            regs.currentRegisters.D = (ushort)cpu.ReadVirtualMemory((uint)(regs.fetched.EffectiveAddress + 1), regs.fetched.pageTable);
        }

        /// <summary>
        /// LDF - Load floating accumulator
        /// Code: 034 000
        /// Format: LDF&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The contents of the effective location and the two following locations are loaded into the floating accumuiator, i.e., T, A and D registers.
        /// 
        /// Affected: (T), (A), (D)
        /// </summary>
        public void LDF()
        {
            regs.currentRegisters.T = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
            regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory((uint)(regs.fetched.EffectiveAddress + 1), regs.fetched.pageTable);
            regs.currentRegisters.D = (ushort)cpu.ReadVirtualMemory((uint)(regs.fetched.EffectiveAddress + 2), regs.fetched.pageTable);
        }

        #endregion Load Instructions


        #region Physical Memory Read/Write Instructions

        /*
		When the extended address mode (controlled by the instructions SEX and REX) is used,
		7 special privileged instructions are useful to read/write physical memory locations independent of whether paging is ON or OFF.
		They will affect the page tables if the address is within the page table range.

			Type:	Name:		Effect:
			0:		LDATX.		A: = (EL)
			1:		LDXTX.		X: = (EL)
			2:		LDDTX.		A: = (EL), D: = (EL + 1) .
			3:		LDBTX.		B: = 177000 V ((EL) + (EL)) (V = inclusive OR)
			4:		STATX.		(EL) = A
			5:		STZTX.		(EL). = 0
			6:		STDTX.		(EL): = A, (EL + 1): = D

		In computers with microprogram versions 015xx A—J (48—bit) or 026xx A-F (32—bit), the LDBTX-instruction must be followed by a word containing 177777. (=>BORA 170 DX)

		In later versions (015xx K-> or 026xx G->) the 177777 instruction is not necessary,
		but it may remain in programs written for the earlier versions (the instruction may change the K-bit).


		Addressing:

		All the 7 instructions generate a 24—bit effective location (EL).

		The effective location is calculated by adding a 3-bit displacement value to the T and X register contents.
		The displacement is added to the X register first. If this result is a carry, the carry is dropped and NOT added to the T register.
		Hence, the T register always determines which 64K memory area to address.

		


		ADDRESS = (X + DISPLACEMENT) & 0xFFFF   // Calculate offset within a 64K address
		ADDRESS += (T<<16)						// Set segment/bank

		

		+ Displacement (3 bit displacement given in the instruction format)


		+------------------------+
		|23						0|
		+------------------------+
		|Effective Location (EL) |
		+------------------------+

		The 3—bit displacement is added to the X—register. If the X-register plus the displacement give a carry, the carry is dropped and not added to the T-register
		This means that the T-register always determines which 64 K memory area to address.

		*/

        private uint calcEL(sbyte displacement)
        {
            int EL = (regs.currentRegisters.X + displacement) & 0xFFFF;
            EL = (regs.currentRegisters.T & 0xFF) << 16 | EL;
            EL = EL & 0xFF_FFFF; // Cap at 24 bits

            return (uint)EL;
        }


        private uint ReadEL(uint el)
        {
            return (uint)cpu.ReadPhysicalMemory(el, true);
        }

        private void WriteEL(uint el, ushort value)
        {
            cpu.WritePhysicalMemory(el, value, true);
        }


        /// <summary>
        /// Load A register
        ///
        /// Code: 143 3n0
        /// Format: LDATX
        ///
        /// Load the contents of the physical memory location pointed to
        /// by the effective address into the A register.
        /// A := (EL)
        ///
        /// Affected: (A)
        /// </summary>
        public void LDATX()
        {
            regs.currentRegisters.A = (ushort)ReadEL(calcEL(regs.fetched.mriDisplacement));
        }



        /// <summary>
        /// Load X register
        /// Code: 143 3n1
        /// Format: LDXTX
        ///
        /// Load the contents of the physical memory location pointed to
        /// by the effective address into the X  register.
        /// X := (EL)
        ///
        /// Affected: (X)
        /// </summary>
        public void LDXTX()
        {
            regs.currentRegisters.X = (ushort)ReadEL(calcEL(regs.fetched.mriDisplacement));
        }



        /// <summary>
        /// Load Double Word
        /// Code: 143 3n2
        /// Format: LDDTX
        ///
        /// Load the contents of the physical memory location pointed to by the effective address
        /// into the A register and the contents of the effective address plus one  into the D register
        /// A := (EL), D := (EL + 1) .
        ///
        /// Affected: (A,D)
        /// </summary>
        public void LDDTX()
        {
            uint EL = calcEL(regs.fetched.mriDisplacement);
            regs.currentRegisters.A = (ushort)ReadEL(EL);
            regs.currentRegisters.D = (ushort)ReadEL(EL + 1);
        }





        /// <summary>
        /// Load B register
        ///
        /// Code: 143 3n3
        /// Format: LDBTX
        /// 
        /// Load the contents of the physical memory location pointed to by the twice the
        /// effective address contents into the B register, then OR the value with 177 000 
        /// B := 177000 V ((EL) + (EL)) (V = inclusive OR)
        ///
        /// Affected: (B)
        /// </summary>
        public void LDBTX()
        {
            uint EL = calcEL(regs.fetched.mriDisplacement);
            uint elval = ReadEL(EL);
            regs.currentRegisters.B = (ushort)(((elval + elval) & 0xFFFF) | 0xFE00); // 177000			
        }



        /// <summary>
        /// Store A register
        ///
        /// Code: 143 3n4 (Note: in some manuals it wrongly says 143 3n3)
        /// Format: STATX
        ///
        /// Store the contents of the A register in the memory location given by  the effective address
        /// (EL) := A
        /// 
        /// Affected (EL)
        /// </summary>
        public void STATX()
        {
            uint EL = calcEL(regs.fetched.mriDisplacement);
            WriteEL(EL, (ushort)regs.currentRegisters.A);
        }


        /// <summary>
        /// Store zero
        /// 
        /// Code: 143 3n5
        /// Format: STZTX
        ///
        /// Store zero in the memory location given by the effective address.
        /// (EL) := 0
        ///
        /// Affected (EL)
        /// </summary>
        public void STZTX()
        {
            uint EL = calcEL(regs.fetched.mriDisplacement);
            WriteEL(EL, 0);

        }

        /// <summary>
        /// Store double word
        ///
        /// Code: 143 3n6
        /// Format: STDTX
        ///
        /// Store the double word held in the A and D registers in the memory locations
        /// given by the effective address and the effective address plus one
        /// (EL): = A, (EL + 1) := D
        /// 
        /// Affected (EL, EL+1)
        /// </summary>
        public void STDTX()
        {
            uint EL = calcEL(regs.fetched.mriDisplacement);
            WriteEL(EL, (ushort)regs.currentRegisters.A);
            WriteEL(EL + 1, (ushort)regs.currentRegisters.D);
        }


        #endregion Physical Memory Read/Write Instructions


        #region Arithmetical and Logical Instructions
        /// <summary>
        /// ADD - Add to A register
        /// Code: 060 000
        /// Format: ADD&lt;address mode&gt; &lt;disp&gt;
        /// 
        /// The effective word is added to the A register with the result in the A register.
        ///
        /// The carry indicator is set to 1 if a carry occurs from the sign bit positions of the adder, otherwise the carry indicator is reset to 0.
        ///
        /// If the sign of the result is different, overflow has occurred, and both the dynamic and static overflow indicators are set to one.
        ///
        /// If the condition for overflow does not exist, the dynamic overflow indicator is reset to 0, while the static overflow indicator is left unchanged.
        /// 
        /// Affected: (A), C,0, Q
        /// </summary>
        public void ADD()
        {
            ushort value = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);

            regs.currentRegisters.A = doAdd((ushort)regs.currentRegisters.A, (ushort)value, 0);
        }

        /// <summary>
        /// SUB - Subtract from A register
        /// Code: 064 000
        /// Format: SUB&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The 2's complement of the effective word is formed and added to the contents of the A register with the result in the A register.
        /// The same ruies as for ADD apply for the setting of the overflow and carry indicatttors.
        /// 
        /// Affected: (A), C, O, Q
        /// </summary>
        public void SUB()
        {
            ushort value = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);

            regs.currentRegisters.A = doAdd((ushort)regs.currentRegisters.A, (ushort)~value, 1);

        }

        /// <summary>
        /// AND - Logical AND
        /// Format: AND&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The logical product of the effective word and the contents of the A register are formed, with the result in the A register.
        /// The logical product contains a one in each bit position for which there is a corresponding one in both the A register and the effective word, otherwise the bit position contains a zero.
        /// 
        /// Affected: (A)
        /// </summary>
        public void AND()
        {
            ushort value = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);

            regs.currentRegisters.A &= value;

        }

        /// <summary>
        /// ORA - Logical inclusive OR
        /// Code: 074 000
        /// Format: OR&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// Logical inclusive OR is formed between the effective word and the contents of the A register, with the result in the A register.
        /// Logical inclusive OR contains a zero in each bit position for which there is a corresponding zero in both the A register and the effective word, otherwise the bit position contains a one.
        ///
        /// Affected: (A)
        /// </summary>
        public void ORA()
        {
            ushort value = (ushort)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);

            regs.currentRegisters.A |= value;

        }

        /// <summary>
        /// Muitiply integer
        /// Code: 120000
        /// Format: MPY&lt;address mode&gt; &lt;disp.&gt;
        ///
        /// The effective word and the A register are multiplied and the result is placed in the A register.
        /// Both numbers are regarded as signed integers and the result as a 16 bit signed integer.
        /// If the result in absolute value is greater than 32767, overflow has occurred and the static and dynamic overflow indicators are set to one.
        ///
        /// Affected: (A), 0, Q
        /// </summary>
        public void MPY()
        {
            short value = (short)cpu.ReadVirtualMemory((uint)regs.fetched.EffectiveAddress, regs.fetched.pageTable);
            short value2 = (short)regs.currentRegisters.A;
            int result = value * value2;

            regs.currentRegisters.STS.Q = false;

            if (Math.Abs(result) > 32767)
            {
                //Console.WriteLine($"Result={result} value={value} value2={value2}  OVERFLOW");
                regs.currentRegisters.STS.Q = true;
                regs.currentRegisters.STS.O = true;
            }

            regs.currentRegisters.A = (ushort)result;
        }


        #endregion Arithmetical and Logical Instructions


    }

}
