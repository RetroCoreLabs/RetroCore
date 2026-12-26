//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Copyright Ronny Hansen 2021
// Implementation of 6809 Inter-Register instructions finished November 2021
//
// Reference: Motorola 6809 and Hitachi 6309 Programming Reference (Darren Atkinson)
//   https://colorcomputerarchive.com/repo/Documents/Books/Motorola%206809%20and%20Hitachi%206309%20Programming%20Reference%20(Darren%20Atkinson).pdf
//
// Inter-Register Instructions (legacy inline table):
//
//    ________________________________            Transfer/Exchange and
//   |  Mnem  |  Forms  | OP ~/~  + |              Inter-Register Post Byte
//   |*ADCR   | R0,R1   | 10 4   3  |
//   |        |         | 31        |              SOURCE  |  DESTINATION
//   |*ADDR   | R0,R1   | 10 4   3  |               HI NIBBLE  |  LOW NIBBLE
//   |        |         | 30        |
//   |*ANDR   | R0,R1   | 10 4   3  |          Register Field (source or destination):
//   |        |         | 34        |            0000 - D (A:B)    1000 - A
//   |*CMPR   | R0,R1   | 10 4   3  |            0001 - X          1001 - B
//   |        |         | 37        |            0010 - Y          1010 - CCR
//   |*EORR   | R0,R1   | 10 4   3  |            0011 - U          1011 - DPR
//   |        |         | 36        |            0100 - S          1100 - 0
//   | EXG    | R0,R1   | 1E 8/5 2  |            0101 - PC         1101 - 0
//   |*ORR    | R0,R1   | 10 4   3  |            0110 - W          1110 - E
//   |        |         | 35        |            0111 - V          1111 - F
//   |*SBCR   | R0,R1   | 10 4   3  |
//   |        |         | 33        |
//   |*SUBR   | R0,R1   | 10 4   3  |
//   |        |         | 32        |
//   | TFR    | R0,R1   | 1F 6/4 2  |    Results of all Inter-Register operations
//   |*TFM    | ...     | 11 6+3n 3 |    are passed into R1, except EXG (which
//   |*TFM    | ...     |    38-3B  |    exchanges) and TFR block transfers.
//    --------------------------------
//
// Entries prefixed with * are Hitachi 6309-only; we implement stubs so the
// disassembler still produces output if such bytes are encountered, but the
// handlers are empty placeholders that do nothing on the 6809.

namespace RetroCore.CPU.MC6809
{
    /// <summary>
    /// Implementation of 6809 Inter-Register instructions (TFR / EXG) plus
    /// 6309-only placeholders for ADCR / ADDR / ANDR / CMPR / EORR / ORR /
    /// SBCR / SUBR / TFM.
    /// </summary>
    public partial class MC6809Instructionset
    {
        /// <summary>
        /// Add Source Register plus Carry to Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void ADCR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Add Source Register to Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void ADDR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Logically AND Source Register with Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void ANDR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Compare Source Register from Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void CMPR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Exclusively-OR Source Register with Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void EORR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Exchange Registers.
        /// This instruction exchanges the contents of two registers. None of the Condition Code flags are affected unless CC is one of the registers involved in the exchange.
        /// </summary>
        public void EXG()
        {
            byte b = Fetch();

            byte selector1 = (byte)((b & 0xf0) >> 4);
            byte selector2 = (byte)(b & 0x0f);

            if (selector1 <= 5 && selector2 <= 5)
            {
                // Word register exchange.
                ushort tmp1w = ReadWordRegister(selector1);
                ushort tmp2w = ReadWordRegister(selector2);
                SetWordRegister(selector1, tmp2w);
                SetWordRegister(selector2, tmp1w);
            }
            else
            {
                // Byte register exchange.
                byte tmp1 = ReadByteRegister(selector1);
                byte tmp2 = ReadByteRegister(selector2);
                SetByteRegister(selector1, tmp2);
                SetByteRegister(selector2, tmp1);
            }
        }

        /// <summary>
        /// Logically OR Source Register with Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void ORR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Subtract Source Register and Carry from Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void SBCR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Subtract Source Register from Destination Register (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void SUBR()
        {
            // Placeholder for 6309 code.
        }

        /// <summary>
        /// Transfer Register to Register.
        /// TFR copies the contents of a source register into a destination register. None of the Condition Code flags are affected unless CC is specified as the destination register.
        /// </summary>
        public void TFR()
        {
            byte b = Fetch();

            byte sourceSelector = (byte)((b & 0xf0) >> 4);
            byte destinationSelector = (byte)(b & 0x0f);

            if (sourceSelector <= 5 && destinationSelector <= 5)
            {
                // Word register transfer.
                ushort tmpW = ReadWordRegister(sourceSelector);
                SetWordRegister(destinationSelector, tmpW);
            }
            else
            {
                // Byte register transfer.
                byte tmp = ReadByteRegister(sourceSelector);
                SetByteRegister(destinationSelector, tmp);
            }
        }

        /// <summary>
        /// Transfer Memory (6309-only).
        /// Placeholder for 6309 code.
        /// </summary>
        public void TFM()
        {
            // Placeholder for 6309 code.
        }

        #region Helper functions
        /* Selector values in high and low nibble
         *
         * Transfer/Exchange and Inter-Register Post Byte layout:
         *   _______________|_______________
         *  |   |   |   |   |   |   |   |   |
         *  |     SOURCE    |  DESTINATION  |
         *  |___|___|___|___|___|___|___|___|
         *    HI NIBBLE     |  LOW NIBBLE
         *
         *  0x00-0x07 are 16-bit registers:
         *    0x00 (0000) D    0x04 (0100) S
         *    0x01 (0001) X    0x05 (0101) PC
         *    0x02 (0010) Y    0x06 (0110) W   (not on 6809)
         *    0x03 (0011) U    0x07 (0111) V   (not on 6809)
         *
         *  0x08-0x0F are 8-bit registers:
         *    0x08 (1000) A    0x0C (1100) 0   (not on 6809)
         *    0x09 (1001) B    0x0D (1101) 0   (not on 6809)
         *    0x0A (1010) CC   0x0E (1110) E   (not on 6809)
         *    0x0B (1011) DP   0x0F (1111) F   (not on 6809)
         */

        /// <summary>Write a byte-wide transfer / exchange destination register.</summary>
        /// <param name="selector">4-bit register selector (0x08..0x0B are 6809 8-bit registers).</param>
        /// <param name="val">Value to write.</param>
        private void SetByteRegister(byte selector, byte val)
        {
            switch (selector)
            {
                case 0x08: _regs.State.A = val; return;
                case 0x09: _regs.State.B = val; return;
                case 0x0A: _regs.SetFlagsFromByte(val); return;
                case 0x0B: _regs.State.DP = val; return;
            }
            // Unexpected — invalid byte register selector.
        }

        /// <summary>Read a byte-wide transfer / exchange source register.</summary>
        /// <param name="selector">4-bit register selector.</param>
        private byte ReadByteRegister(byte selector)
        {
            switch (selector)
            {
                case 0x08: return _regs.State.A;
                case 0x09: return _regs.State.B;
                case 0x0A: return _regs.CalculateFlagsToByte();
                case 0x0B: return _regs.State.DP;
            }
            return 0; // Unexpected — invalid byte register selector.
        }

        /// <summary>Read a word-wide transfer / exchange source register.</summary>
        /// <param name="selector">4-bit register selector (0x00..0x05 are 6809 16-bit registers).</param>
        private ushort ReadWordRegister(byte selector)
        {
            switch (selector)
            {
                case 0: return (ushort)((_regs.State.A << 8) | _regs.State.B); // D = A:B
                case 1: return _regs.State.X;
                case 2: return _regs.State.Y;
                case 3: return _regs.State.U;
                case 4: return _regs.State.S;
                case 5: return _regs.State.PC;
            }
            return 0; // Unexpected — invalid word register selector.
        }

        /// <summary>Write a word-wide transfer / exchange destination register.</summary>
        /// <param name="selector">4-bit register selector.</param>
        /// <param name="val">Value to write.</param>
        private void SetWordRegister(byte selector, ushort val)
        {
            switch (selector)
            {
                case 0:
                    // D = A:B — split into high and low bytes.
                    _regs.State.A = (byte)(val >> 8);
                    _regs.State.B = (byte)(val & 0xFF);
                    break;
                case 1: _regs.State.X = val; break;
                case 2: _regs.State.Y = val; break;
                case 3: _regs.State.U = val; break;
                case 4: _regs.State.S = val; break;
                case 5: _regs.State.PC = val; break;
            }
            // Unexpected — invalid word register selector.
        }

        /// <summary>
        /// Decode a TFR / EXG post byte into "SRC, DST".
        /// Used by disassembler and debugger to show readable information.
        /// </summary>
        /// <param name="b">Post-byte.</param>
        /// <returns>String with the post-byte decoded into mnemonic register names.</returns>
        public static string DecodeInterRegisterPostByte(byte b)
        {
            string[] registers = new string[] {
                "D", "X", "Y", "U", "S", "PC", "W", "V",    // 16-bit
                "A", "B", "CC", "DP", "0", "0", "E", "F",    // 8-bit registers
            };

            byte selector1 = (byte)((b & 0xf0) >> 4);
            byte selector2 = (byte)(b & 0x0f);

            return $"{registers[selector1]}, {registers[selector2]}";
        }

        #endregion Helper functions
    }
}
