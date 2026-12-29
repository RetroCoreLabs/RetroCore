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

        #region Shift Instructions

        /*

		Chapter 3.2.2.2, page 3-33 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr
		
		+-----------+------+----------+--+----------+
		|15  -   11 |10 - 9| 8  -  7  | 6| 5   -  0 |
		+-----------+------+----------+--+----------+
		|   shift   | type | register |  | number   |
		+-----------+------+----------+--+----------+
		

		Shift instructions operate on registers. A shift instruction consists of three parts:
			— The register to be shifted (specified by the shift register fields).
			— Type of shift to be performed (specified by the type field) and.
			— The number of shifts to be performed (specified by the number field).

		A shift instruction will have the form:

			<shift register> <type> <number>

		Every shift instruction causes the last bit which is discarded to be contained in the M: the muiti-shift indicator.
		This may be used as an input for the next shift instruction.

		Note that bit 6 in the instruction is ignored.


		Type Field
		----------

		For each shift instruction, one of the following four types of shift can be specified:

		Mnemonic												Type field
		nil			Arithmetic shift.							0 0				Code: 000 000
					During right shifts, the sign bit (bit
					18) is extended during the shifting,
					in left shifts zeros are fed into
					vacated bit positions.

		ROT			Rotational shift.							0 1				Code: 001 000
					In single register shifts bit 0 is
					connected to bit 15, in double
					shifts bit 0 of the D register is connected
					to bit 15 of the A register.

		ZIN			Zero end input								1 0				Code: 002 000
		LIN			Link end input								1 1				Code: 003 000
					The contents of the M indicator
					will be shifted into the vacated
					bit(s).

		Number Field
		------------

		The <number> in the number field of the instruction is a signed number, 5 bits
		plus sign, which specifies the shift direction (positive or negative shift) and the number of shifts.


			N >0, i.e., if bit5 = 0 then shift left
			N<Q,i.e., if bit5 = 1 then shift right

		The maximum number of shifts is 31 left shifts and 32 right shifts.

		Only the A, T and D registers may be shifted. If any other register is to be shifted, its contents must first be placed in the A, T or D register.
		If no shift direction is specified, left shift is assumed.
		The number of shifts is interpreted by the assembler as an octal number.



		A right shift may be specified either by the correct 6 bit negative shift count or by writing the mnemonic code SHR followed by the positive number of right shifts.
		A shift instruction to shift the accumulator 3 positions to the right may be specified by one of the following identical instructions:

			SHA 75		 (octal)
			SHA 100—3    (octal)
			SHA SHR 3

		Note that SHA —3 cannot be used.

		In a right shift, nothing should be written between the SHR mnemonic and the number of shifts (this is peculiar for the assembler).
		A space to distinguish between SHR and the number is necessary. SHR must be the last mnemonic used in the instruction.

		Some examples of correctly specified shift instructions:

		Example 1:

			Shift the A and D registers connected 8 positions (octal 10) left.

			SAD 10

		Example 2:

			Rotate the T register 6 places to the left.
			SHT ROT 6

		Example 3:

			Shift the connected A and D registers 16 positions to the left. Rotate shift is specified which, in this case,
			will cause the contents of the A and D registers to be exchanged.
			The same effect may be obtained by means of a SWAP SA DD instruction (the SWAP is faster).

			SAD ROT 20

		Example 4:

			Shift the D register two places to the right. Feed zeros into the left end during the shifting. Bits 15 and 14 in the D register will become zero.

			SHD ZIN SHR 2


		The following four specifications of the <shift register> are available:

			SHT
			SHD
			SHA
			SAD

		*/

        /// <summary>
        /// SHT - Shift the T register (register field 00)
        /// Code: 154 000
        /// Format: SHT&lt;type&gt;&lt;number&gt;
        ///
        /// The T register is shifted as specified by the &lt;type&gt; and&lt;number&gt;.
        ///
        /// Affected: (T}, M
        /// </summary>
        public void SHT()
        {
            regs.currentRegisters.T = (ushort)Shift(regs.currentRegisters.T);
        }

        /// <summary>
        /// SHD - Shift the D register (register field 01)
        /// Code: 154 200
        /// Format: SHD&lt;type&gt;&lt;number&gt;
        ///
        /// The D register is shifted as specified by the &lt;type&gt; and&lt;number&gt;
        ///
        /// Affected: (D), M
        /// </summary>
        public void SHD()
        {
            regs.currentRegisters.D = (ushort)Shift(regs.currentRegisters.D);
        }

        /// <summary>
        /// SHA - Shift the A register (register field 10)
        /// Code: 154 400
        /// Format: SHA&lt;type&gt; &lt;number&gt;
        ///
        /// The A register is shifted as specified by the &lt;type&gt; and&lt;number&gt;.
        ///
        /// Affected: (A), M
        /// </summary>
        public void SHA()
        {
            regs.currentRegisters.A = (ushort)Shift(regs.currentRegisters.A);
        }


        /// <summary>
        /// SAD -Shift the A and D registers connected (register field 11) .
        /// Code: 154 600
        /// Format: SAD&lt;type&gt; &lt;number&gt;
        ///
        /// Bit O of the A register is connected to bit 15 of the D register.
        ///
        /// Affected: (A), (D), M
        /// </summary>
        public void SAD()
        {
            int doubleReg = regs.currentRegisters.A << 16 | regs.currentRegisters.D;

            doubleReg = DoubleShift(doubleReg);

            regs.currentRegisters.A = (ushort)(doubleReg >> 16);
            regs.currentRegisters.D = (ushort)(doubleReg & 0xFFFF);
        }


        #region Helper functions
        private uint Shift(uint register)
        {
            uint bit_shiftet_out = 0;
            uint msb;
            uint lin_input_bit = 0;


            if (regs.currentRegisters.STS.M) lin_input_bit = 1; // for LIN shifts


            for (uint i = 0; i < regs.fetched.siNumber; i++)
            {
                // Store MSB before shift
                msb = (register >> 15) & 1;

                // Calculate bit shifted out and do the shift
                if (regs.fetched.siIsNegative)
                {
                    // shift right
                    bit_shiftet_out = register & 0x01;// rightmost bit
                    register = (register >> 1) & 0x7fff; // Execute shift and make sure bit 15 is cleared

                    switch (regs.fetched.siType)
                    {
                        case ShiftType.Arithmetic:
                            // Keep the sign bit
                            register |= msb << 15;
                            break;
                        case ShiftType.ROT:
                            register |= bit_shiftet_out << 15;
                            break;
                        case ShiftType.ZIN:
                            break;
                        case ShiftType.LIN:
                            register |= lin_input_bit << 15;
                            lin_input_bit = bit_shiftet_out;
                            break;
                    }
                }
                else
                {
                    // shift left
                    bit_shiftet_out = (register >> 15) & 0x01; //leftmost bit
                    register = (register << 1) & 0xfffe; //Execute shift

                    switch (regs.fetched.siType)
                    {
                        case ShiftType.Arithmetic:
                            break;
                        case ShiftType.ROT:
                            register |= bit_shiftet_out;
                            break;
                        case ShiftType.ZIN:
                            break;
                        case ShiftType.LIN:
                            register |= lin_input_bit;
                            lin_input_bit = bit_shiftet_out;
                            break;
                    }
                }
            }

            // M (multi-shift link) holds the LAST bit discarded by the shift. A zero-count shift discards
            // NO bit, so M must be PRESERVED, not cleared. RetroCore used to unconditionally assign M from
            // bit_shiftet_out (which stays 0 when the loop never runs), wrongly clearing M on count 0.
            // Live RASK microcode oracle confirms M is unchanged for a zero-count shift (opcode-generator
            // category-7 divergence). Field 040 octal is a 32-place shift (see CpuND100.Fetch), so it
            // runs the loop and sets M from the last bit shifted out.
            if (regs.fetched.siNumber > 0)
                regs.currentRegisters.STS.M = bit_shiftet_out == 1;

            return register;
        }

        private int DoubleShift(int doubleRegister)
        {
            int bit_shiftet_out = 0;
            int msb;
            int lin_input_bit = 0;


            if (regs.currentRegisters.STS.M) lin_input_bit = 1; // for LIN shifts


            for (int i = 0; i < regs.fetched.siNumber; i++)
            {
                // Store MSB before shift
                msb = (doubleRegister >> 31) & 1;

                // Calculate bit shifted out and do the shift
                if (regs.fetched.siIsNegative)
                {
                    // shift right
                    bit_shiftet_out = doubleRegister & 0x01;
                    doubleRegister = (doubleRegister >> 1) & 0x7FFF_FFFF;

                    switch (regs.fetched.siType)
                    {
                        case ShiftType.Arithmetic:
                            // Keep the sign bit
                            doubleRegister |= msb << 31;
                            break;
                        case ShiftType.ROT:
                            doubleRegister |= bit_shiftet_out << 31;
                            break;
                        case ShiftType.ZIN:
                            break;
                        case ShiftType.LIN:
                            doubleRegister |= lin_input_bit << 31;
                            lin_input_bit = bit_shiftet_out;
                            break;
                    }
                }
                else
                {
                    // shift left
                    bit_shiftet_out = (doubleRegister >> 31) & 0x01;
                    doubleRegister = (int)((doubleRegister << 1) & 0xFFFF_FFFE);

                    switch (regs.fetched.siType)
                    {
                        case ShiftType.Arithmetic:
                            break;
                        case ShiftType.ROT:
                            doubleRegister |= bit_shiftet_out;
                            break;
                        case ShiftType.ZIN:
                            break;
                        case ShiftType.LIN:
                            doubleRegister |= lin_input_bit;
                            lin_input_bit = bit_shiftet_out;
                            break;
                    }
                }
            }

            // Zero-count shift discards no bit -> PRESERVE M (see the single-register Shift note above).
            if (regs.fetched.siNumber > 0)
                regs.currentRegisters.STS.M = bit_shiftet_out == 1;

            return doubleRegister;
        }
        #endregion Helper functions

        #endregion Shift Instructions
    }
}
