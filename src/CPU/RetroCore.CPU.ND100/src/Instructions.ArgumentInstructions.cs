//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Argument Instructions

        /*

		Chapter 3.2.2.5, page 3-50 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+----------+---------+
		|15  -   11 |10 -9 - 8 |  7 - 0  |
		+-----------+----------+---------+
		|   ARG     | function |  number |
		+-----------+----------+---------+

		Argument instructions operate on registers. The function field is used to specify one out of eight argument instructions.
		The number field is used to specify the argument, a signed number ranging from —128 to 127.

		Negative numbers are represented in 2's complement. The 8 argument number bits are extended to 16 bits using sign extension.
		The 8 argument number bits remain the 8 least significant bits of the 16 bits.
		The 8 most significant bits are extended with ones or zeros.
		When the number is positive, we extended with zeros.
		When the number is negative,we extend with ones.

		When we have a set argument instruction all of the 16 bits are copied into the specified register. When we have an add argument instruction all of the 16 bits are added to the 16 bits already in the specified register.


		During fetch() this is set

		Displacement
			// Bit 7-0
			// Displacement
			// Bit 7-0
			di.mriDisplacement = (sbyte)(di.opcode & 0xFF);
		*/


        ushort signExtend(sbyte x)
        {
            ushort res = (ushort)x;

            //If negative (bit 7==1), extend high 8 bits with 1's
            if ((x & 1 << 7) != 0)
                res |= 0xFF00;

            return res;
        }

        /// <summary>
        /// SAA - Set argument to A register
        /// Code: 170400
        ///
        /// Format: SAA&lt;number&gt;
        /// </summary>
        public void SAA()
        {
            regs.currentRegisters.A = signExtend(regs.fetched.mriDisplacement);
        }

        /// <summary>
        /// AAA - Add argument to A register
        /// Code: 172400
        /// 
        /// Format: AAA&lt;number&gt;
        /// </summary>
        public void AAA()
        {
            regs.currentRegisters.A = doAdd((ushort)regs.currentRegisters.A, signExtend(regs.fetched.mriDisplacement));
        }

        /// <summary>
        /// SAX - Set argument to X register
        /// Code: 171400
        ///
        /// Format: SAX&lt;number&gt;
        /// </summary>
        public void SAX()
        {
            regs.currentRegisters.X = signExtend(regs.fetched.mriDisplacement);
        }

        /// <summary>
        /// AAX - Add argument to X register
        /// Code: 173 400
        /// 
        /// Format: AAX&lt;number&gt;
        /// </summary>
        public void AAX()
        {
            regs.currentRegisters.X = doAdd((ushort)regs.currentRegisters.X, signExtend(regs.fetched.mriDisplacement));
        }

        /// <summary>
        /// SAT - Set argument to T register
        /// Code: 171 000
        ///
        /// Format: SAT&lt;number&gt;
        /// </summary>
        public void SAT()
        {
            regs.currentRegisters.T = signExtend(regs.fetched.mriDisplacement);
        }

        /// <summary>
        /// AAT - Add argument to T register
        /// Code: 173 000
        /// 
        /// Format: AAT&lt;number&gt;
        /// </summary>
        public void AAT()
        {
            regs.currentRegisters.T = doAdd((ushort)regs.currentRegisters.T, signExtend(regs.fetched.mriDisplacement));
        }

        /// <summary>
        /// SAB - Set argument to B register
        /// Code: 170 000
        /// 
        /// Format: SAB&lt;number&gt;
        /// </summary>
        public void SAB()
        {
            regs.currentRegisters.B = signExtend(regs.fetched.mriDisplacement);

        }

        /// <summary>
        /// AAB - Add argument to B register
        /// Code: 172000
        /// 
        /// Format: AAB&lt;number&gt;
        /// </summary>
        public void AAB()
        {
            regs.currentRegisters.B = doAdd((ushort)regs.currentRegisters.B, signExtend(regs.fetched.mriDisplacement));
        }

        private ushort doAdd(ushort regValue, ushort addValue, ushort carry = 0)
        //private ushort doAdd(int regValue, int addValue, int carry = 0)
        {

            int sum = ((int)regValue) + ((int)addValue) + ((int)carry);


            // If any bit is set in the bits > 15 => Set Carry
            if ((sum & 0xFFFF_0000) != 0)
            {
                regs.currentRegisters.STS.C = true;
            }
            else
            {
                regs.currentRegisters.STS.C = false;
            }

            // Calculate overflow
            //
            // If both operands have the same sign, and the result differs in sign, then overflow.

            // Check if bit 15 in the regValue and addValue differs
            int bit15differs_1 = (regValue & (1 << 15)) ^ (addValue & (1 << 15));

            // Check if bit 15 in the addValue differs from new sum
            int bit15differs_2 = (addValue & (1 << 15)) ^ (sum & (1 << 15));

            if ((bit15differs_1 == 0) && (bit15differs_2 != 0))
            {
                regs.currentRegisters.STS.O = true; // Static overflow
                regs.currentRegisters.STS.Q = true; // Dynamic overflow (Instruction test shows Q must be set)
            }
            else
            {
                regs.currentRegisters.STS.Q = false;
                // STICKY-O (B1): the STS,EA microcode token decodes as
                //   CRY -> STS C : OVF -> STS Q : OVF | STS O -> STS O
                // so O (static overflow) is OR-accumulated and is NOT cleared on a
                // no-overflow arithmetic op. Only an explicit STS-low write (BSET/BSKP on
                // STS bits, TRR/MST STS, loading STS) may clear it. Matches the same
                // "DONT CLEAR" rule already in Instructions.RegisterOperations.cs:441.
                //regs.currentRegisters.STS.O = false;
            }

            return (ushort)sum;
        }
        #endregion Argument Instructions
    }
}
