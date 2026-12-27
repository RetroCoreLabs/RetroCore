//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using System.Text;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;


// Status: NEEDS UNIT TESTS
// ADDD, SUBD, COMD, PACK, UPACK, SHDE


// BCD opcodes not used by SINTRAN but added to give PLANC and COBOL better performance as part of the "Extended Instruction Set"
// See "ND-035-A1-EN Extended Instruction Set 32 bit.pdf" or "ND-035-A1-EN Extended Instruction Set 48 bit.pdf"

// ND test program "INSTRUCTION - Version: C00 - 1986-10-30" validates ADDD, SUBD, COMD, SHDE
// PACK and UPACK is not tested (TODO: Add unit tests and fix potential bugs in opcode)

// Default sign format (embedded trailing) is implemented and tested with INSTRUCTION, bit the other formats not.
// TODO: Add unit teste for the other formats, and implement support for those formats



namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {

        #region Decimal Instructions

        /*

		Chapter 3.4.1.2, page 3-80 in ND-06.014.02_ND-100_Reference_Manual_January_1982_ocr


		INSTRUCTIONS IN THE «COMMERCIAL EXTENDED» (CE) OPTION


		THE DECIMAL INSTRUCTIONS
		========================

		The decimal operands reside in main memory only. They occupy fields that may start at any byte address.

		The decimal operands must be right adjusted, i.e. the least significant digits (and sign) are placed right adjusted from the last byte of the field.
		The operands must be packed decimal numbers (BCD—coded numbers).

		A decimal operand is specified by a two words descriptor; D1 and D2.

		The two words have the following formats:

			D1: Bit 0—16		Give the decimal operand’s word address in the memory.

			D2: Bit 15.			This bit specifies whether the operand start in the left byte or the right byte.
								Bit 15:0, left byte
								Bit 15:1, right byte

				Bit 14.			Not used.
				Bit 11—13.		These bits specify the sign representation when the operand is in ASCII format.

								13	12	11
								0	0	0	: embedded trailing (default) - The right-most byte occupies both the least significant digit and the sign.
								0	0	1	: separate trailing           - The right-most byte occupies the ASCII-coded sign only.
								0	1	0	: embedded leading            - The left-most byte occupies both the most significant digit and the sign.
								0	1	1	: separate leading            - The left-most byte occupies the ASCII-coded sign only.
								1	0	0	: unsigned

								Bit 13 is also used to represent an unsigned number in BCD~representation (the sign-code is 1111).

				Bit 10.			This bit is used to specify rounding. If the least significant digits are lost during shift, and the last digit shifted out of the fields is 2 5, a one is added to the shifted operand.

								Bit 10:0, rounding off
								Bit 10:1, rounding on

				Bit 5-9.		These bits give the position of the decimal point in the field. The number in these bits can be a positive decimal number from 0 to 31.
								Zero means that the decimal position is to the right of the least significant digit. The number has to be less than the field length.
								(It is not legal to specify a point outside the field.)
								The decimal point position is used to compute the shift count in the shift instruction (SHDE).

				Bit 0-4			These bits give the field length of the operand in nibbles (4 bits) or bytes. The field length includes sign.
								The field length is in nibbles when you have packed decimal number (BCD) and in bytes when you have ASCII coded decimal numbers.
								The field length is a maximum of 32 nibbles/bytes.
		*/

        // ==========================================================================================
        //  DIAGNOSTIC TRACE HOOK for the packed-decimal ADDD/SUBD instructions.
        // ==========================================================================================
        // The ND TPE "INSTRUCTION" diagnostic drives ADDD/SUBD from a runtime-built parameter block
        // (LDT 4,B / LDX 5,B), so the descriptors it uses are NOT statically resolvable from the
        // floppy image - they must be observed at run time. This hook lets a test harness capture
        // the exact descriptors + operand field words of every ADDD/SUBD the real diagnostic issues.
        //
        // It is a pure observer: null by default (zero cost beyond one static null test per decimal
        // instruction, which only executes inside the BCD section of a diagnostic), it never mutates
        // CPU state, and it is fired TWICE per instruction:
        //   phase 0 = BEFORE execution (operand fields still hold the inputs)
        //   phase 1 = AFTER  execution (op1's field holds the result; `skipped` = normal skip return)
        /// <summary>
        /// Observer callback for the packed-decimal ADDD/SUBD instructions.
        /// </summary>
        /// <param name="mnemonic">The instruction mnemonic, <c>"ADDD"</c> or <c>"SUBD"</c>.</param>
        /// <param name="cpu">The executing CPU, so the observer can read the operand fields itself.</param>
        /// <param name="a">The A register (operand 1 word address, descriptor D1).</param>
        /// <param name="d">The D register (operand 1 descriptor D2).</param>
        /// <param name="x">The X register (operand 2 word address, descriptor D1).</param>
        /// <param name="t">The T register (operand 2 descriptor D2).</param>
        /// <param name="phase">0 = before execution, 1 = after execution.</param>
        /// <param name="skipped">On phase 1: true when the instruction took the normal skip return (P+2).</param>
        public delegate void DecimalOpTraceHandler(string mnemonic, CpuND100 cpu, ushort a, ushort d, ushort x, ushort t, int phase, bool skipped);

        /// <summary>
        /// When non-null, every executed ADDD/SUBD reports itself through this hook (see
        /// <see cref="DecimalOpTraceHandler"/>). Diagnostic only - leave null in normal operation.
        /// </summary>
        public static DecimalOpTraceHandler DecimalOpTrace;

        internal ushort D1 = 0;
        internal ushort D2 = 0;
        internal void GetBCD(uint address)
        {
            D1 = (ushort)cpu.ReadVirtualMemory(address, CpuND100.PageTable.AlternativePageTable);
            D2 = (ushort)cpu.ReadVirtualMemory((address + 1) & 0xFFFF, CpuND100.PageTable.AlternativePageTable);

        }

        internal void StoreBCD(uint address)
        {
            cpu.WriteVirtualMemory(address, D1, CpuND100.PageTable.AlternativePageTable);
            cpu.WriteVirtualMemory((address + 1) & 0xFFFF, D2, CpuND100.PageTable.AlternativePageTable);

        }

        /// <summary>
        /// ADDD - Add decimal
        /// Code:140 120
        /// Format: ADDD
        ///
        /// The second operand is added to the first operand and the sum is placed in the first operand's location.
        /// If necessary, high-order zeroes are applied for either operand. When the first operand field is too short to contain all significant digits of the sum, a decimal overflow occurs.
        /// </summary>
        public void ADDD()
        {
#if DEBUG_DETAIL
			Logger.Log($"===== ADDD =====", Logger.LogLevel.Machine);
#endif
            // Diagnostic observer (see DecimalOpTrace) - captures the runtime descriptors + operand
            // fields TPE uses. Null in normal operation.
            var trace = DecimalOpTrace;
            ushort tA = regs.currentRegisters.A, tD = regs.currentRegisters.D;
            ushort tX = regs.currentRegisters.X, tT = regs.currentRegisters.T;
            if (trace != null) trace("ADDD", cpu, tA, tD, tX, tT, 0, false);
            bool didSkip = false;
            try
            {
                DecimalOperand bcd1 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);
                DecimalOperand bcd2 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);

                bcd1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                if (bcd1.error) return;

                bcd2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (bcd2.error) return;

                bcd1.Add(bcd2);
                if (bcd1.error) return;

                // NO ERROR => SKIP RETURN
                regs.PC++;
                didSkip = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Something BAD happended. Retur, NO SKIP
            }
            finally
            {
                if (trace != null) trace("ADDD", cpu, tA, tD, tX, tT, 1, didSkip);
            }

        }

        /// <summary>
        /// SUBD - Subtract decimal
        /// Code: l40 121
        /// Format: SUBD
        /// The second operand is subtracted from the first operand and the difference is placed in the first operand’s location.
        /// </summary>
        public void SUBD()
        {
#if DEBUG_DETAIL
			Logger.Log($"===== SUBD =====", Logger.LogLevel.Machine);
#endif
            // Diagnostic observer (see DecimalOpTrace) - null in normal operation.
            var trace = DecimalOpTrace;
            ushort tA = regs.currentRegisters.A, tD = regs.currentRegisters.D;
            ushort tX = regs.currentRegisters.X, tT = regs.currentRegisters.T;
            if (trace != null) trace("SUBD", cpu, tA, tD, tX, tT, 0, false);
            bool didSkip = false;
            try
            {
                DecimalOperand bcd1 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);
                DecimalOperand bcd2 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);

                bcd1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                if (bcd1.error) return;

                bcd2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (bcd2.error) return;

                bcd1.Sub(bcd2);
                if (bcd1.error) return;

                // NO ERROR => SKIP RETURN
                regs.PC++;
                didSkip = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Something BAD happended. Retur, NO SKIP
            }
            finally
            {
                if (trace != null) trace("SUBD", cpu, tA, tD, tX, tT, 1, didSkip);
            }
        }

        /// <summary>
        /// COMD - Compare decimal
        /// Code: 140 122
        ///
        /// Format:COMD
        ///
        /// The first operand is compared with the second operand.
        /// The result is placed in the A register.
        /// If the operands are unequal in length, the shorter is extended with zeroes.None of the ope— rands are changed as a result of the operation
        /// </summary>
        public void COMD()
        {
#if DEBUG_DETAIL
			Logger.Log($"===== COMD =====", Logger.LogLevel.Machine);
#endif
            try
            {
                DecimalOperand bcd1 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);
                DecimalOperand bcd2 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);

                // The microcode reads the SECOND operand (X,T) before the first (A,D) - oracle-confirmed
                // memory-access order; keep the load order matching so the trace (and first-error wins) agree.
                bcd2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (bcd2.error) return;

                bcd1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                if (bcd1.error) return;

                bcd1.CompareDecimal(bcd2);
                if (bcd1.error) return;

                // NO ERROR => SKIP RETURN
                regs.PC++;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Something BAD happended. Retur, NO SKIP
            }
        }

        /// <summary>
        /// PACK - Convert to packed decimal Code:140 124
        /// Format:PACK
        ///
        /// The format of the first operand is changed from ASCll Coded Decimal Number(unpacked) to Packed Decimal Number(packed),
        /// and the result put in the second operand location.
        /// </summary>
        public void PACK()
        {
#if DEBUG_DETAIL
			Logger.Log($"===== PACK =====", Logger.LogLevel.Machine);
#endif
            try
            {
                DecimalOperand bcd1 = new DecimalOperand(cpu, DecimalOperand.OperandType.ASCII);
                DecimalOperand bcd2 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);

                // MEMORY-ACCESS ORDER (oracle-locked, RASK microcode CS 011533 PACK):
                // the microcode reads the X.T-operand (op2 = BCD DESTINATION) FIRST - see the
                // block header at CS 011542 "READ X.T-OPERAND FIRST AND LAST WORD IF NOT EMPTY"
                // (XNOTE, RDRQ at CS 011547, plus a boundary read-modify-write WRRQ at CS 011552) -
                // and only THEN reads the A.D-operand (op1 = ASCII SOURCE) at CS 011570 "TEST
                // A,D-OPERAND EMPTY, AND READ IT" (TADEM/NEMP, RDRQ at CS 011602). The packed
                // result is written back to op2 last (ConvertToPackedDecimal -> StoreOperand).
                // So load op2 (X/T) BEFORE op1 (A/D) so RetroCore's memory-access trace
                // (R op2, R op1, W op2) is an ordered SUBSEQUENCE of the oracle's
                // (R op2, R op2, W-prep op2, R op1, W op2) - verified by SyncStepRemoteCpu. This is
                // the SAME op2-before-op1 ordering COMD and SHDE needed. The op2 prep-write the
                // microcode does (CS 011552) is simply skipped by the subsequence match; RetroCore's
                // single final op2 write still lines up with the oracle's final op2 write.
                bcd2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (bcd2.error) return;

                bcd1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                if (bcd1.error) return;

                bcd2.ConvertToPackedDecimal(bcd1);
                if (bcd2.error) return;

                // NO ERROR => SKIP RETURN
                regs.PC++;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Something BAD happended.
            }
        }

        /// <summary>
        /// UPACK - Convert to unpacked decimal
        /// Code:140 125
        /// Format: UPACK
        ///
        /// The format of the first operand is changed from Packed Decimal Number(packed) to ASCII Coded Decimal (unpacked), and the result is placed in the second operand's location.
        /// </summary>
        public void UPACK()
        {
#if DEBUG_DETAIL
			Logger.Log($"===== UNPACK =====", Logger.LogLevel.Machine);
#endif
            try
            {
                DecimalOperand opr1 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);
                DecimalOperand opr2 = new DecimalOperand(cpu, DecimalOperand.OperandType.ASCII);

                opr1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                // B7 FIX: after loading opr1 we must test opr1.error, NOT opr2.error
                // (opr2 has not been loaded yet at this point, so its .error is still the
                // default false and the illegal-code check on the first operand never fired).
                if (opr1.error)
                {
                    opr1.errorCode = 2; // illegal code
                    // ERROR-CODE FIELD = D BITS 0-4 (mask ~0x1F), NOT 0xF0.
                    // Manual (nd100-markdown cpu_documentation.md, UPACK 140125): "An error code is
                    // placed in bits 0 to 4 of the D register ... bit 15 of both the A and D registers
                    // point to the byte containing the illegal code."
                    // Microcode ND-110-RASK.LISTING.TXT, label BAANN at CS 012123:
                    //     B,D   ALUF,MASKDQ  ALUD,B   IDBS,ARG   37;
                    //     A,D   B,D  ALUF,ORDA  ALUD,B
                    // i.e. D is masked with the ARG constant 37 (octal) = 0x1F and the code OR'ed in -
                    // every other D bit (including bit 15) is PRESERVED.
                    // The previous mask 0xF0 was a typo: it cleared D bits 8-15 (destroying the bit-15
                    // illegal-byte pointer) and only replaced bits 0-3. Fixed to match the microcode and
                    // the C emulator nd100x, which uses ~0x1F throughout.
                    regs.currentRegisters.D = (ushort)((regs.currentRegisters.D & ~0x1F) | (opr1.errorCode & 0x1F));
                    return;
                }

                opr2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (opr2.error)
                {
                    opr2.errorCode = 2; // illegal code
                    // Error code goes into D bits 0-4 only - see the citation on the opr1 path above
                    // (manual "bits 0 to 4 of the D register" + microcode BAANN CS 012123 ARG mask 37 octal).
                    regs.currentRegisters.D = (ushort)((regs.currentRegisters.D & ~0x1F) | (opr2.errorCode & 0x1F));
                    return;
                }

                opr2.ConvertToUnpackedDecimal(opr1);
                if (opr2.error)
                {
                    // Error code goes into D bits 0-4 only - see the citation on the opr1 path above.
                    // This path also covers the code-2 illegal-nibble errors raised inside
                    // ConvertToUnpackedDecimal via PackError(), which already set D (and bit 15 of A/D).
                    // The old 0xF0 mask WIPED that bit-15 illegal-byte pointer back out again; ~0x1F
                    // preserves it, so the re-store here is now idempotent for those cases and only
                    // really carries the code-3 (overflow) case, which does not touch D itself.
                    regs.currentRegisters.D = (ushort)((regs.currentRegisters.D & ~0x1F) | (opr2.errorCode & 0x1F));
                    return;
                }

                // NO ERROR => SKIP RETURN
                regs.PC++;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Something 
            }
        }

        /// <summary>
        /// Decimal shift
        /// Code:140126
        /// Format: SHDE
        ///
        /// Operand one is moved to the operand two field with its digits offset(shifted) to the left or right.
        /// The shift count is computed as the difference in decimal position of the two operands.
        ///
        /// This instruction is used to normalize operands for decimal operations.
        /// The shift count determines whether the operand is shifted to the left or right:
        ///    =>  (op2 - op1) positive then shift op1 to right
        ///    =>  (op2 - op1) negative then shift op1 to left
        ///
        /// If significant digits are Lost by carrying out a left shift, an error is generated, directing the program counter to the instruction after the SHDE
        /// (the error return).
        /// If no errors occur this instruction is skipped.
        ///
        /// The digits of the first operand are shifted and the result is placed in the second operand's memory location.
        /// The number of places shifted is given by the difference in decimal position of the two operands.
        /// This normalizes the first operand (op1) to the second (op2) for decimal operations such as ADDD.
        ///
        /// The sign of the normalized operand (op1) is as follows:
        /// BCD Sign
        ///			14 (oct)  +
        ///			15 (oct)  -
        ///
        /// An unsigned operand is converted to a plus unless bit 13 of the descriptor D2 is set, when the BCD equivalent of unsigned (17 oct) is used.
        /// The sign and digits of the first operand are checked before execution and any illegal digit codes reported.
        /// If bit 10 of descriptor D2 (op2) is set the result is rounded, that is a 1 is added to the operand if the last digit shifted out of the field is >= 5
        /// </summary>
        public void SHDE()
        {

#if DEBUG_DETAIL
			Logger.Log($"===== SHDE =====", Logger.LogLevel.Machine);
#endif
            try
            {
                DecimalOperand op1 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);
                DecimalOperand op2 = new DecimalOperand(cpu, DecimalOperand.OperandType.BCD);

                // The microcode reads the SECOND operand (X,T = op2/destination) BEFORE the first (A,D = op1)
                // - STNOE at CS 011126 ("X.T-OPERAND NOT EMPTY, READ FIRST AND LAST WORD"), then the source
                // is read last (RSHFT CS 011362 / LSHFB CS 011177 read op1 just before the write). Keep the
                // load order op2-then-op1 so the local memory-access trace is an ordered SUBSEQUENCE of the
                // oracle's (verified by SyncStepRemoteCpu). Same ordering fix COMD needed.
                op2.GetOperand(regs.currentRegisters.X, regs.currentRegisters.T);
                if (op2.error) return;

                op1.GetOperand(regs.currentRegisters.A, regs.currentRegisters.D);
                if (op1.error) return;

                op2.SHDE(op1);
                if (op2.error) return;

                // NO ERROR => SKIP RETURN
                regs.PC++;
            }
            catch (Exception ex)
            {
                Logger.Log($"===== SHDE EXCEPTION  =====> {ex.Message}", Logger.LogLevel.Machine);
                Debug.WriteLine(ex);
                // Something BAD happended. Retur, NO SKIP
            }

        }


        #endregion Decimal Instructions


        internal class DecimalOperand
        {

            /// <summary>
            /// Descriptor D1, gives the word address of the decimal operand in memory.
            /// </summary>
            internal ushort D1 = 0;

            /// <summary>
            /// Descriptor D2, describes the operands features
            /// </summary>
            internal ushort D2 = 0;


            /// <summary>
            /// Reference to where in memory this operand was read from, and later will be written to
            /// </summary>
            internal ushort operand_memory_address;

            /// <summary>
            /// This enum defines the sign representation for the ASCII format
            /// </summary>
            internal enum ASCII
            {
                /// <summary>
                /// The right-most byte occupies both the least significant digit and the sign.
                /// (Default)
                /// 1234567S
                /// </summary>
                embedded_trailing = 0b000,

                /// <summary>
                /// The right-most byte occupies the ASCII-coded sign only.
                /// S1234567
                /// </summary>
                separate_trailing = 0b001,

                /// <summary>
                /// The left-most byte occupies both the most significant digit and the sign.
                /// </summary>
                embedded_leading = 0b010,

                /// <summary>
                /// The left-most byte occupies the ASCII-coded sign only.
                /// </summary>
                separate_leading = 0b011,

                /// <summary>
                /// Unsigned
                /// </summary>
                unsigned = 0b100, // Bit 13 representes an unsigned BCD representation (aka leftmost bit in ASCII enum)
                invalid1 = 0b101, // Bit 13 representes an unsigned BCD representation (aka leftmost bit in ASCII enum)
                invalid2 = 0b110, // Bit 13 representes an unsigned BCD representation (aka leftmost bit in ASCII enum)
                invalid3 = 0b111 // Bit 13 representes an unsigned BCD representation (aka leftmost bit in ASCII enum)
            }

            public enum OperandType
            {
                BCD,
                ASCII
            }

            /// <summary>
            /// LR - Left/Right bit
            /// (Bit 15 in D2)
            /// 
            /// lr = 0/false => The operand starts in the left byte of a memory word. (In the least significant 8 bits.)
            /// lr = 1/true => The operand starts in the right byte of a memory word. (In the most significant 8 bits.)
            /// </summary>
            bool operand_starts_in_right_byte = false;

            /// <summary>
            /// ASCII - The Sign representation for ASCII format (See Decimal Notation Section)
            ///
            /// Bits 13-11 in D2
            /// </summary>
            ASCII ascii_format;


            /// <summary>
            /// R - Rounding bit
            /// Bit 10 of D2
            /// 
            /// If rounding is selected, one is added to the shifted operand when the least significant digits are lost during shift and the last digit shifted out of the field is 25.
            ///		r = 1, rounding on
            ///		r = 0, rounding off
            /// </summary>
            bool rounding_on = false;

            /// <summary>
            /// Decimal Point
            /// Bits 5-9 of D2
            /// These b i t s give the position of the decimal point. The range is 32 places(from 0 to 31), positive or negative.
            /// Zero is the decimal place to the right of the least significant digit.
            ///
            /// The number MUST be less than the operand field length
            /// </summary>
            byte decimal_point = 0;

            /// <summary>
            /// Field Length
            /// Bits 0-4 in D2
            ///
            /// These bits give the operand field length in nibbles(4-bit values) or bytes(8-bit values).
            ///  * BCD numbers are represented by 4 bits (1 nibble) so the field length will be in nibbles;
            ///	 * ASCII coded digit is represented by a byte and the field length will be in bytes.
            ///
            /// Operands start at any byte address in memory.
            /// The maximum field length is 32 nibbles/bytes.
            /// </summary>
            int fieldLength;

            /// <summary>
            /// BYTE-ALIGNED nibble extent of a PACKED-BCD field.
            ///
            /// ND packed decimal is BYTE-ALIGNED. A packed-BCD field whose descriptor field length is L
            /// nibbles (INCLUDING the sign nibble) actually occupies M = roundUpToEven(L) = L + (L &amp; 1)
            /// nibbles = M/2 WHOLE bytes: if L is odd the field is padded UP by one leading nibble.
            /// The SIGN nibble is the LAST nibble of the byte-aligned field (index M-1); the magnitude
            /// digits are RIGHT-ADJUSTED in nibbles 0..M-2, zero-padded on the MSD (high) end (the extra
            /// pad nibble for odd L is a leading zero).
            ///
            /// Manual ND-06.014.02 (quoted at the top of this file, ~line 49):
            /// "the least significant digits (and sign) are placed right adjusted from the last byte of
            /// the field." Proven bit-for-bit against the LIVE ND110==ND120 microcode oracle (ADDD
            /// 12+5=17 with well-formed byte-aligned operands, identical on both CPUs):
            ///     L=3 (odd) -> dest word0   = 0x017C           (sign 0xC at nibble idx 3 = M-1, M=4)
            ///     L=5 (odd) -> dest         = 0x0001, 0x7C00   (sign 0xC at nibble idx 5 = M-1, M=6)
            ///     L=7 (odd) -> dest         = 0x0000, 0x017C   (sign 0xC at nibble idx 7 = M-1, M=8)
            /// Even L (4,6,...) is UNCHANGED (M == L), so this is a NO-OP for canonical fields.
            ///
            /// NOTE: this is meaningful for PACKED-BCD (nibble) fields ONLY. ASCII field lengths are
            /// already measured in whole BYTES, so the ASCII paths use byte indices directly and never
            /// call this. (Referencing it on an ASCII operand would still round the byte count up, which
            /// is why it is only used from the BCD sign/magnitude sites.)
            /// </summary>
            internal int ByteAlignedNibbles => fieldLength + (fieldLength & 1);


            /// <summary>
            /// Decimal operands occupy a maximum of eight 16-bit memory locations. Each operand consist of BCD coded numbers
            /// </summary>
            ushort[] decimal_operands = new ushort[8];

            /// <summary>
            /// Reference to CPU for memory read/write
            /// </summary>
            CpuND100 _cpu;

            /// <summary>
            /// Is this operand BCD or ASCII
            /// </summary>
            OperandType _type;

            /// <summary>
            /// This is the BCD string as loaded from memory
            /// </summary>
            string _bcdString;

            internal Double theRealValue;
            public bool error;

            public byte errorCode;

            public DecimalOperand(CpuND100 cpu, OperandType type)
            {
                _cpu = cpu;
                _type = type;
                _bcdString = "";

                error = false;
                theRealValue = 0;
            }


            /// <summary>
            /// First operand is A + D
            /// Second operand is X + T
            /// </summary>
            /// <param name="address"></param>
            /// <param name="descriptor"></param>
            internal void GetOperand(int address, int descriptor)
            {
                error = false;
                theRealValue = 0;

                operand_memory_address = (ushort)address;

                D1 = (ushort)address; // _cpu.ReadVirtualMemory(operand_memory_address, CpuND100.PageTable.AlternativePageTable);

                D2 = (ushort)descriptor;

                operand_starts_in_right_byte = (D2 & 1 << 15) != 0;
                ascii_format = (ASCII)((D2 >> 11) & 0x07);
                rounding_on = (D2 & 1 << 10) != 0;
                decimal_point = (byte)((D2 >> 5) & 0x1F);
                fieldLength = (int)(D2 & 0x1F); // Bits 0-4: field length in bytes (ASCII mode) or nibbles (BCD mode). Operands Start at any byte address in memory.

#if DEBUG_DETAIL
				Logger.Log($"Operand: Address/D1[{Numeric.Num2Str(address)}] Descriptor/D2[{Numeric.Num2Str(descriptor)}]", Logger.LogLevel.Machine);
				Logger.Log($"> operand_starts_in_right_byte[{operand_starts_in_right_byte}]", Logger.LogLevel.Machine);
				Logger.Log($"> ascii_format[{ascii_format}]", Logger.LogLevel.Machine);
				Logger.Log($"> rounding_on[{rounding_on}]", Logger.LogLevel.Machine);
				Logger.Log($"> decimal_point[{decimal_point}]", Logger.LogLevel.Machine);
				Logger.Log($"> fieldLength[{fieldLength}]", Logger.LogLevel.Machine);
#endif
                if ((decimal_point >= fieldLength) && (decimal_point != 0))
                {
                    error = true;
                    return;
                }

                if (fieldLength == 0)
                {
                    theRealValue = 0;
                    return; // nothing to load ==> 0
                }
                LoadOperand();
                // ASCII operands are consumed as raw bytes by PACK/UPACK (ConvertToPacked/UnpackedDecimal);
                // only BCD needs the numeric double conversion (and Convert2Double asserts for ASCII).
                if (_type == OperandType.BCD)
                    Convert2Double();
            }

            /// <summary>
            /// Load operand from memory and store in internal array
            /// </summary>
            internal void LoadOperand()
            {
                if (fieldLength == 0) return;

                int memLen = fieldLength; // memlen contains the number of WORDS in memory we must read
                if (_type == OperandType.BCD)
                {
                    // BYTE-ALIGNED: a packed-BCD field spans M = roundUpToEven(L) nibbles (see
                    // ByteAlignedNibbles), i.e. ceil(M/4) words. Basing the word count on M (not L)
                    // makes the memory footprint explicit for an odd L that byte-aligns into another
                    // byte. (Numerically ceil(M/4) == ceil(L/4) here, so this is a no-op for the count.)
                    int m = ByteAlignedNibbles;
                    memLen = m >> 2; // working with nibbles, 4 nibbles pr word

                    // Calculate back, to see if we missed some nibbles (in case of byte operations)
                    if (memLen << 2 != m)
                        memLen++;
                }
                else
                {
                    memLen >>= 1; // working with BYTES, 2 bytes pr word
                    if (memLen << 1 != fieldLength)
                        memLen++; // round up for an odd byte count (e.g. L=3 ASCII needs 2 words)
                }
                if (memLen == 0) memLen = 1;

                // LSD-FIRST (DESCENDING) read to match the RASK microcode. The decimal operands are
                // RIGHT-ADJUSTED in memory, so the commercial-instruction microcode processes them from the
                // LAST word (highest address = the LSD/sign end) toward the FIRST word (the MSD end). PACK
                // exposed this: the live oracle reads a 2-word ASCII source as RD D1+1 THEN RD D1+0 (see the
                // SyncStepRemoteCpu trace), so the read must be last-word-first for RetroCore's memory-access
                // trace to be an ordered SUBSEQUENCE of the oracle's.
                //
                // This is a PURE TRACE-ORDER change with ZERO functional effect: decimal_operands[i] is
                // assigned the word at D1+i by INDEX regardless of the loop direction, so the loaded array -
                // and therefore every ADDD/SUBD/COMD/UPACK/SHDE result - is byte-for-byte identical. Every
                // existing oracle-validated test uses SINGLE-WORD operands (memLen==1), for which the read
                // order is irrelevant, so none of them see any trace change either.
                for (int i = memLen - 1; i >= 0; i--)
                {
                    ushort w = (ushort)_cpu.ReadVirtualMemory(D1 + (uint)i, CpuND100.PageTable.AlternativePageTable);
#if DEBUG_DETAIL
					Logger.Log($"> read mem[{Numeric.Num2Str(D1 + i)}] => {w:X4}", Logger.LogLevel.Machine);
#endif
                    decimal_operands[i] = w;
                }

            }


            // Reads logical field byte i (ASCII) - byte 0 is the leftmost/most-significant. ND is big-endian
            // so the left byte is the HIGH 8 bits of the word; `lr` (operand_starts_in_right_byte) shifts the
            // start by one byte. decimal_operands[] must already hold the field words (loaded by GetOperand).
            internal byte GetFieldByte(int i)
            {
                int p = i + (operand_starts_in_right_byte ? 1 : 0);
                ushort w = decimal_operands[p >> 1];
                return (byte)(((p & 1) == 0) ? (w >> 8) : (w & 0xFF));
            }
            internal void SetFieldByte(int i, byte val)
            {
                int p = i + (operand_starts_in_right_byte ? 1 : 0);
                int idx = p >> 1;
                ushort w = decimal_operands[idx];
                if ((p & 1) == 0) w = (ushort)((w & 0x00FF) | (val << 8));
                else w = (ushort)((w & 0xFF00) | val);
                decimal_operands[idx] = w;
            }
            // Reads/writes logical field nibble i (BCD) - nibble 0 is bits 15-12 of word 0 (leftmost/MSD).
            internal int GetFieldNibble(int i)
            {
                int p = i + (operand_starts_in_right_byte ? 2 : 0);
                ushort w = decimal_operands[p >> 2];
                return (w >> ((3 - (p & 3)) * 4)) & 0xF;
            }
            internal void SetFieldNibble(int i, int val)
            {
                int p = i + (operand_starts_in_right_byte ? 2 : 0);
                int idx = p >> 2;
                int sh = (3 - (p & 3)) * 4;
                decimal_operands[idx] = (ushort)((decimal_operands[idx] & ~(0xF << sh)) | ((val & 0xF) << sh));
            }

            internal void StoreOperand(bool isAscii = false, bool preConverted = false)
            {
                // preConverted: the caller has already placed the field into decimal_operands (via
                // SetFieldByte/SetFieldNibble read-modify-write) - skip the whole-word UpdateDecimalOperandsFromBCD.
                if (!preConverted)
                    UpdateDecimalOperandsFromBCD(isAscii);

                if (fieldLength == 0) return;

                int memLen = fieldLength; // memlen contains the number of WORDS in memory we must read
                if (_type == OperandType.BCD)
                {
                    // BYTE-ALIGNED: store spans M = roundUpToEven(L) nibbles => ceil(M/4) words
                    // (see ByteAlignedNibbles / LoadOperand). Keeps the write footprint == the read
                    // footprint so the read-modify-write of an odd-length field is symmetric.
                    int m = ByteAlignedNibbles;
                    memLen = m >> 2; // working with nibbles, 4 nibbles pr word

                    // Calculate back, to see if we missed some nibbles (in case of byte operations)
                    if (memLen << 2 != m)
                        memLen++;
                }
                else
                {
                    memLen >>= 1; // working with BYTES, 2 bytes pr word
                    if (memLen << 1 != fieldLength)
                        memLen++; // round up for an odd byte count
                }


                for (uint i = 0; i < memLen; i++)
                {
                    ushort w = decimal_operands[i];
                    _cpu.WriteVirtualMemory(D1 + i, w, CpuND100.PageTable.AlternativePageTable);
#if DEBUG_DETAIL
					Logger.Log($"> write mem[{Numeric.Num2Str(D1 + i)}] <= {w:X4}", Logger.LogLevel.Machine);
#endif
                }

            }



            void Convert2Double()
            {
                double val = 0.0;


                if (_type == OperandType.BCD)
                {
                    theRealValue = ConvertBCDToDouble();
#if DEBUG_DETAIL
					Logger.Log($"=> Value[{theRealValue}]", Logger.LogLevel.Machine);
#endif
                }
                else // ASCII ?
                {
                    Debug.Assert(false);
                }
            }


            public double ConvertBCDToDouble()
            {
                // BYTE-ALIGNED read. ND packed decimal is byte-aligned: the operand occupies
                // M = roundUpToEven(L) nibbles, the SIGN nibble at index M-1 and the magnitude digits in
                // nibbles 0..M-2 (MSD-first; an odd-L leading nibble is a zero PAD). This is the SAME layout
                // ADDD/SUBD/SHDE/PACK write (see ByteAlignedNibbles).
                //
                // NOTE: theRealValue (this double) is NO LONGER a COMD input - CompareDecimal was ported to an
                // exact integer nibble compare. This is retained only as a debug/inspection value (and the
                // >15-digit precision loss it would suffer is exactly why COMD stopped using it). For EVEN L,
                // M == L and the sign is at L-1 exactly as the old scan found it.
                //
                // (This replaces the old ConcatenateBCD sign-SCAN, which located the sign by walking the
                // packed nibbles and stopping at a sign nibble - correct for even nibble-granular fields but
                // fragile for byte-aligned odd fields, where the sign sits one nibble past L-1.)
                int m = ByteAlignedNibbles;
                if (m == 0) return 0.0;

                int signNib = GetFieldNibble(m - 1);
                // A/C/E = +, B/D = -, F = unsigned(+); anything else defaults to + (LENIENT - like
                // TryDecodeBcdSign and the RASK add-6 hardware, which never rejects a stray nibble; COMD is
                // not oracle-flagged for illegal-code reporting).
                bool isNegative = (signNib == 0xB || signNib == 0xD);

                // Accumulate the magnitude MSD-first straight into a double (no host string, no parse that
                // could fail and spuriously set `error` on an ADDD/SUBD operand that also computes theRealValue
                // but ignores it). Each digit nibble contributes nib*10^place; valid BCD (0-9) is exact, and a
                // stray nibble 10-15 is simply carried numerically (matching the hardware's decimal-adjust).
                double magnitude = 0.0;
                for (int i = 0; i < m - 1; i++)
                    magnitude = magnitude * 10.0 + GetFieldNibble(i);

                // Decimal point (D2 bits 5-9): the point position is counted from the LSD end (right-adjusted),
                // so scale the integer magnitude down by 10^decimal_point. decimal_point 0 => plain integer
                // (the only case the COMD vectors exercise); GetOperand already rejects decimal_point>=fieldLength.
                if (decimal_point > 0)
                    magnitude = magnitude / System.Math.Pow(10.0, decimal_point);

                // Keep _bcdString populated for any debug/inspection consumer (was previously the parse source).
                _bcdString = magnitude.ToString(System.Globalization.CultureInfo.InvariantCulture);

                return isNegative ? -magnitude : magnitude;
            }


            public string ConcatenateBCD(int fieldLength)
            {
                StringBuilder result = new StringBuilder();
                int nibbleCount = 0;
                bool foundSign = false;

                // Iterate over each ushort value in the array
                for (uint i = 0; i < decimal_operands.Length && nibbleCount < fieldLength; i++)
                {
                    // Convert the ushort value to a string of decimal digits
                    string decimalString = PackedBCDToString(decimal_operands[i], i);

                    // Take just the rightmost characters up to max "fieldLength"
                    if (decimalString.Length > fieldLength)
                    {
                        decimalString = decimalString.Substring(decimalString.Length - (int)fieldLength);
                    }

                    // Append the decimal digits to the result string
                    for (int j = 0; j < decimalString.Length && nibbleCount < fieldLength && foundSign == false; j++)
                    {
                        result.Append(decimalString[j]);
                        // B6 FIX: the sign scan tested '+' twice and so never detected a
                        // negative sign nibble. A BCD field is terminated by EITHER sign.
                        if ((decimalString[j] == '+') || (decimalString[j] == '-')) foundSign = true;
                        nibbleCount++;
                    }
                }

                // If necessary, pad the result string with leading zeros
                while (result.Length < fieldLength)
                {
                    result.Insert(0, "0");
                }

                return result.ToString();
            }


            public string PackedBCDToString(ushort value, uint wordNo)
            {
                StringBuilder result = new StringBuilder();

                // Convert the BCD-encoded value to a string of decimal digits
                int nibbelCnt = 4;
                if ((wordNo == 0) && (this.operand_starts_in_right_byte))
                    nibbelCnt = 2;

                for (int i = 0; i < nibbelCnt; i++)
                {
                    int nibble = (value >> (i * 4)) & 0xF;

                    switch (nibble)
                    {
                        case 0x0F:
                            result.Clear();
                            result.Insert(0, "+"); // Unsigned +
                                                   //return result.ToString();
                            break;

                        case 0x0C:
                            result.Clear();
                            result.Insert(0, "+");
                            //return result.ToString();
                            break;
                        case 0x0D:
                            result.Clear();
                            result.Insert(0, "-");
                            //return result.ToString();
                            break;
                        default:
                            result.Insert(0, nibble.ToString());
                            break;
                    }
                }

                return result.ToString();
            }


            /// <summary>
            /// Convert BCD string to word values to be written back to memory
            /// </summary>
            void UpdateDecimalOperandsFromBCD(bool isAscii)
            {
                // Convert the string to BCD-encoded decimal digits
                int operandIndex = 0;
                int operandOffset = 3; // or 1 if "lr" is set ?
                int digitCount = 0;

                // Clear the decimal_operands array
                for (int i = 0; i < decimal_operands.Length; i++)
                {
                    decimal_operands[i] = 0;
                }

                byte digit;

                for (int i = 0; i >= 0 && digitCount < fieldLength && digitCount < _bcdString.Length; i++)
                {
                    if (isAscii)
                    {
                        digit = (byte)_bcdString[i];
                        decimal_operands[operandIndex] |= (ushort)(digit << (operandOffset * 4));
                        operandOffset -= 2;
                        digitCount += 2;
                    }
                    else
                    {
                        digit = String2BCD(_bcdString[i]);

                        decimal_operands[operandIndex] |= (ushort)(digit << (operandOffset * 4));
                        operandOffset--;
                        digitCount++;

                    }
                    if (operandOffset < 0)
                    {
                        operandIndex++;
                        operandOffset = 3;
                    }

                }
            }

            /// <summary>
            /// Convert BCD digits to "nibble" values to be stored to memory.
            /// Special handling of "+" and "-"
            /// </summary>
            /// <param name="digit"></param>
            /// <returns></returns>
            byte String2BCD(char digit)
            {
                try
                {

                    byte retval;

                    switch (digit)
                    {
                        case '-':
                            return 0x0D;

                        case '+':
                            return 0x0C;

                        case '*':
                            return 0x0F;   // unsigned sign nibble (17 oct), D2 bit 13

                        default:
                            retval = (byte)int.Parse(digit.ToString());
                            break;

                    }

                    return retval;
                }
                catch (Exception)
                {

                    error = true;
                    return 0;
                }

            }

            // ==========================================================================================
            //  ADDD / SUBD  -  multi-word packed-BCD NIBBLE arithmetic (Phase 3, part 8)
            // ==========================================================================================
            // The old engine converted each operand to a host `double`, did the arithmetic, then converted
            // back (ConvertDoubleToBCD). A double has only ~15-16 significant decimal digits, but an ND BCD
            // field holds up to 31 digits, so any operand/result beyond ~15 digits silently lost precision
            // (e.g. 100000000000000001 + 1). This is the one real correctness gap the ND-110 TPE
            // INSTRUCTION diagnostic flags for the BCD group.
            //
            // The rewrite below does EXACT decimal arithmetic directly on the packed nibbles, mirroring the
            // RASK microcode:
            //   SADD (CS 010207): word-at-a-time decimal add with per-nibble carry (the "add-6" bias trick);
            //   SSUB (CS 010200): word-at-a-time decimal subtract with borrow;
            //   ADDE driver (CS 010520-010722): SUBD flips op2's sign then shares the ADDE body; the SIGN
            //     block (CS 010677) does a magnitude add for equal signs and a magnitude subtract for unequal
            //     signs, the result taking the sign of the LARGER magnitude.
            // We reach the same results with schoolbook per-digit decimal arithmetic on extracted magnitude
            // buffers (digits 0-9), which is exactly equivalent to the microcode's nibble add-6/sub-6 and far
            // clearer. Everything is zero-alloc: magnitudes live in stackalloc Span<byte> (max 31 digits).
            //
            // NOTE: ADDD/SUBD (DecimalAddSub), COMD (CompareDecimal), PACK (ConvertToPackedDecimal),
            // UPACK (ConvertToUnpackedDecimal) and SHDE all now use the exact nibble helpers below - NONE of
            // the CE instructions still go through the host `double` path. (CompareDecimal was the last
            // holdout; it was ported to the same integer path as nd100x bcd_compare, removing the latent
            // >15-digit precision bug.)

            // Shared BCD sign-decode - lifted from the pattern in ConvertToUnpackedDecimal (sign-decode) and
            // the manual (Chapter 3.4): sign nibbles 0xA/0xC/0xE = +, 0xB/0xD = -, 0xF = unsigned (+).
            // LENIENT: the RASK microcode does not reject a malformed sign nibble for ADDD/SUBD (see the
            // oracle-probe note in DecimalAddSub), so anything else defaults to + rather than erroring.
            // Always returns true. An empty field (fieldLength 0) is a positive zero (FIROC, CS 010535).
            internal bool TryDecodeBcdSign(out int sign, out bool isUnsigned)
            {
                sign = +1;
                isUnsigned = false;
                if (fieldLength == 0) return true; // empty operand => +0

                // BYTE-ALIGNED: the sign nibble is the LAST nibble of the byte-aligned field, at index
                // M-1 (M = roundUpToEven(L)), NOT L-1. For even L this is L-1 unchanged. See ByteAlignedNibbles.
                int signNib = GetFieldNibble(ByteAlignedNibbles - 1); // sign is the LAST (right-adjusted) nibble
                switch (signNib)
                {
                    case 0xB: case 0xD: sign = -1; return true;           // B/D   = -
                    case 0xF: sign = +1; isUnsigned = true; return true;  // F     = unsigned (+)
                    default: sign = +1; return true;                      // A/C/E and anything else = +
                }
            }

            // Extracts the operand MAGNITUDE (its digit values, no sign) into dst, MSD-first and
            // RIGHT-ADJUSTED: the least significant digit lands in dst[dst.Length-1] and any leading
            // positions are zero. Right-adjusting means equal place values share the same index across
            // operands of different length (the shorter operand is zero-extended on the MSD side), so
            // AddMagnitude/SubMagnitude can walk from dst[^1] down with a single carry/borrow.
            internal void ExtractMagnitude(Span<byte> dst)
            {
                dst.Clear();
                // BYTE-ALIGNED: magnitude occupies nibbles 0..M-2 (M-1 nibbles), where M = roundUpToEven(L).
                // For odd L the leading (MSD) nibble is a zero PAD, so reading M-1 nibbles yields the same
                // numeric magnitude as reading L-1; for even L M-1 == L-1 (no change). See ByteAlignedNibbles.
                int digits = (fieldLength == 0) ? 0 : ByteAlignedNibbles - 1;
                int baseIdx = dst.Length - digits; // right-adjust
                for (int i = 0; i < digits; i++)
                    dst[baseIdx + i] = (byte)GetFieldNibble(i); // nibble 0 = MSD (odd-L leading pad reads as 0)
            }

            // a += b (both MSD-first, equal length, each element a digit 0-9). Returns the carry OUT of the
            // most-significant position (1 if the sum needed one more digit than the buffer holds). This is
            // the schoolbook equivalent of SADD's per-nibble add-6 decimal-adjust with carry chained
            // LSW->MSW (CS 010207).
            static int AddMagnitude(Span<byte> a, ReadOnlySpan<byte> b)
            {
                int carry = 0;
                for (int i = a.Length - 1; i >= 0; i--)
                {
                    int s = a[i] + b[i] + carry;
                    if (s >= 10) { s -= 10; carry = 1; } else carry = 0;
                    a[i] = (byte)s;
                }
                return carry;
            }

            // a -= b (both MSD-first, equal length). REQUIRES |a| >= |b| (no final borrow), which the caller
            // guarantees via CompareMagnitude. Schoolbook equivalent of SSUB's borrow + subtract-6 correction
            // (CS 010200).
            static void SubMagnitude(Span<byte> a, ReadOnlySpan<byte> b)
            {
                int borrow = 0;
                for (int i = a.Length - 1; i >= 0; i--)
                {
                    int s = a[i] - b[i] - borrow;
                    if (s < 0) { s += 10; borrow = 1; } else borrow = 0;
                    a[i] = (byte)s;
                }
            }

            // Magnitude compare (MSD-first, equal length): -1 if a<b, 0 if equal, +1 if a>b.
            static int CompareMagnitude(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
            {
                for (int i = 0; i < a.Length; i++)
                    if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
                return 0;
            }

            // Packs the result magnitude `digits` (MSD-first, right-adjusted) into THIS operand's (op1's)
            // field, BYTE-ALIGNED: the sign nibble goes to the last byte-aligned field nibble (index M-1,
            // M = roundUpToEven(L)), then the L-1 SIGNIFICANT digits fill the field LSD..MSD (an odd-L
            // leading nibble becomes a forced zero pad). Sets overflowFlag=true if any digit MORE significant
            // than the L-1 capacity is nonzero (the true result is longer than op1's field) - per the
            // microcode the low digits are STILL stored (truncated), and the caller takes the error return.
            // See ByteAlignedNibbles.
            internal void PackMagnitudeToField(ReadOnlySpan<byte> digits, int outSignNibble, out bool overflowFlag)
            {
                overflowFlag = false;
                if (fieldLength == 0)
                {
                    // EMPTY destination field (L=0): there is nothing to store into, so the operand's
                    // significant-digit capacity is ZERO. A zero result still "fits" (no overflow, normal
                    // skip return); ANY nonzero digit cannot be represented and is a decimal overflow
                    // (error return), exactly as for a too-short non-empty field. Nothing is written to
                    // memory either way - StoreOperand also returns early for fieldLength 0 - so op1 is
                    // left untouched. See the TFIRE/OVFLO citation in DecimalAddSub.
                    for (int i = 0; i < digits.Length; i++)
                        if (digits[i] != 0) { overflowFlag = true; break; }
                    return;
                }

                // BYTE-ALIGNED LAYOUT, DESCRIPTOR CAPACITY. The field spans M = roundUpToEven(L) nibbles;
                // the sign nibble lands at the byte-aligned LAST nibble (index M-1). BUT the operand's
                // SIGNIFICANT digit count is the DESCRIPTOR's L-1 (NOT M-1): for odd L the extra byte-align
                // nibble is a FORCED LEADING-ZERO PAD, not extra precision - so a result with more than L-1
                // digits still OVERFLOWS (oracle-locked by N5: 999999999999999999 + 1 at L=19 overflows the
                // 18-digit field even though the byte-aligned field physically has 19 magnitude nibbles).
                // For even L, M==L and cap==M-1, so this stores exactly where the old code did.
                // See ByteAlignedNibbles.
                int m = ByteAlignedNibbles;
                int cap = fieldLength - 1;            // SIGNIFICANT digit capacity = descriptor L-1
                SetFieldNibble(m - 1, outSignNibble); // sign at the byte-aligned last nibble

                // Fill the field's M-1 magnitude nibbles from LSD (nibble M-2) upward: the low `cap` (=L-1)
                // nibbles take the result digits LSD..MSD; any higher nibble (the odd-L leading byte-align
                // PAD) is forced to zero. digits is MSD-first, so its LSD is at digits[^1].
                int di = digits.Length - 1;
                for (int pos = m - 2; pos >= 0; pos--)
                {
                    int slotFromLsd = (m - 2) - pos; // 0 = the LSD nibble (just left of the sign)
                    if (slotFromLsd < cap)
                        SetFieldNibble(pos, (di >= 0) ? digits[di--] : 0);
                    else
                        SetFieldNibble(pos, 0);      // forced leading-zero pad (odd-L byte alignment)
                }

                // Any result digit MORE significant than the L-1 capacity means overflow: the low digits are
                // STILL stored (truncated, done above) and the caller takes the error return.
                while (di >= 0) { if (digits[di] != 0) overflowFlag = true; di--; }
            }

            // ADDD/SUBD core. `this` is op1 (A/D, the destination); op2 is (X/T). op2SignFlip = +1 for ADDD,
            // -1 for SUBD (SUBD negates op2's sign then shares the ADDE body - CS 010520). Computes the exact
            // decimal result, packs it right-adjusted into op1's field (low digits kept on overflow), writes
            // it back, and signals the error return (no skip) on overflow / illegal input.
            internal void DecimalAddSub(DecimalOperand op2, int op2SignFlip)
            {
                if (_type != OperandType.BCD)
                {
                    // ADDD/SUBD operands are always BCD (ASCII is only PACK/UPACK) - guard defensively.
                    Logger.Log($"> ADDD/SUBD on non-BCD operand", Logger.LogLevel.Machine);
                    Debug.Assert(false);
                    return;
                }

                // AN EMPTY op1 (fieldLength 0) is NOT an unconditional error.
                //
                // This used to short-circuit with `error = true` for every empty op1. That is WRONG and is
                // exactly what the REAL ND TPE "INSTRUCTION" diagnostic flags in its "Binary coded decimal
                // instructions" section: TPE issues ADDD/SUBD with an EMPTY op1 AND an EMPTY op2 (captured
                // live from the TPE floppy - see Nd110InstructionVerifyHarnessTests.Dump_Bcd_AddSub_Invocations,
                // case "A2/S2 empty +/- empty"), whose result is plainly ZERO and therefore fits the (zero
                // digit) destination. RetroCore took the error return (P+1) there; the hardware skips (P+2).
                //
                // RASK microcode, "TEST FIRST OPERAND EMPTY" (TFIRE, CS 010563):
                //     TFIRE: A,D B,R3 ALUF,ANDDA ... COND,F=0 F,JMP        % R3 := D AND 37 (op1 length)
                //     010564:                        FIROP CONDENABL      % length != 0 -> FIROP (READ op1)
                //     010565: A,1 B,17 XRF COMM,EWRF                      % length == 0 -> nothing to read
                //     010566: ...                    TNOEQ                % ...and CONTINUE into the driver
                // The empty-op1 path does NOT branch to an error exit - it falls into the ordinary
                // sign/add driver (TNOEQ) and leaves through the SAME common exit as every other case.
                // The only error return in that exit is the OVERFLOW test (SKRVC/OVFLO, CS 011050-011054),
                // where OVFLO does `B,P ALUF,B-1` (P := P-1) and then still passes through UTGNG
                // (CS 010525, `B,P ALUF,B+1`, P := P+1) - so overflow nets P+0 = the error return, and
                // everything else nets P+1 = the skip return.
                //
                // So an empty op1 simply has a ZERO-digit capacity: a zero result fits (skip return), and a
                // nonzero result overflows (error return) - which is precisely the manual's ADDD rule,
                // "When the first operand field is too short to contain all significant digits of the sum, a
                // decimal overflow occurs." That is now handled uniformly by PackMagnitudeToField below, so
                // there is no special case here at all. The oracle-locked N9 vector (empty op1 + +5 -> op1
                // unchanged, P+1) is UNCHANGED by this: its result (5) is nonzero, so it still overflows.

                // Decode both operands' signs. IMPORTANT (oracle probe result, contradicts the design's
                // "validate digits" assumption): the RASK microcode does NOT reject illegal digit/sign
                // nibbles - the add-6 hardware simply processes their numeric value and NORMALIZES via
                // carry, then takes the normal SKIP return (P+2). Probed: op1=0x0A2C (nibble 0xA) + 0x005C
                // => 0x107C (i.e. 102+5=107), P+2. So there is NO input validation here; the only error
                // return for ADDD/SUBD is decimal OVERFLOW. TryDecodeBcdSign is therefore lenient (it never
                // fails). ExtractMagnitude/AddMagnitude carry a stray nibble value 10-15 exactly as the
                // hardware does. (This is why ValidateBcdDigits from the original design is NOT used.)
                TryDecodeBcdSign(out int s1, out bool _);
                op2.TryDecodeBcdSign(out int s2, out bool _);

                // op1's OUTPUT sign format: an unsigned op1 (D2 bit 13) forces the 0xF (17 oct) sign nibble
                // regardless of the arithmetic sign; otherwise 0xC (+) / 0xD (-). This mirrors the old
                // double-path rule and PACK and is oracle-locked by V5 / N10.
                bool op1Unsigned = ((D2 >> 13) & 1) != 0;

                int effS2 = s2 * op2SignFlip; // SUBD negates op2's sign, then this is a plain ADD

                // BYTE-ALIGNED digit counts: a field holds M-1 magnitude nibbles (M = roundUpToEven(L)),
                // the leading nibble of an odd L being a zero pad. Sizing the buffers on M-1 keeps the
                // guard digit intact when ExtractMagnitude writes M-1 nibbles. See ByteAlignedNibbles.
                int op1dig = (fieldLength == 0) ? 0 : ByteAlignedNibbles - 1;
                int op2dig = (op2.fieldLength == 0) ? 0 : op2.ByteAlignedNibbles - 1;
                int cap = (op1dig > op2dig ? op1dig : op2dig) + 1; // +1 guard digit absorbs the add carry-out

                // Zero-alloc magnitude buffers (max field L=31 => M=32 nibbles => 31 digits + guard = 32 bytes).
                Span<byte> a = stackalloc byte[cap]; // receives the result magnitude
                Span<byte> b = stackalloc byte[cap];
                ExtractMagnitude(a);     // |op1|
                op2.ExtractMagnitude(b); // |op2|

                int resultSign;
                if (s1 == effS2)
                {
                    // Like signs => add magnitudes; the result keeps the common sign (guard digit holds carry).
                    AddMagnitude(a, b);
                    resultSign = s1;
                }
                else
                {
                    // Unlike signs => subtract the smaller magnitude from the larger; the result takes the
                    // sign of the LARGER magnitude (SIGN block, CS 010677).
                    int cmp = CompareMagnitude(a, b);
                    if (cmp >= 0)
                    {
                        SubMagnitude(a, b);   // |op1| >= |op2| -> a = |op1|-|op2|, sign of op1
                        resultSign = s1;
                    }
                    else
                    {
                        SubMagnitude(b, a);   // |op2| > |op1| -> b = |op2|-|op1|, sign of op2
                        b.CopyTo(a);
                        resultSign = effS2;
                    }
                }

                // A zero result keeps op1's ORIGINAL sign (oracle-locked: ADDD -5++5 -> -0 = 0x000D,
                // SUBD +5-+5 -> +0 = 0x000C). s1 is op1's own sign, unaffected by the SUBD flip.
                bool isZero = true;
                for (int i = 0; i < cap; i++) if (a[i] != 0) { isZero = false; break; }
                if (isZero) resultSign = s1;

                int outSign = op1Unsigned ? 0xF : (resultSign < 0 ? 0xD : 0xC);

                PackMagnitudeToField(a, outSign, out bool ovf);

                // Read-modify-write store: SetFieldNibble already updated the field words in place, so any
                // out-of-field nibbles sharing a boundary word are preserved (preConverted:true), and the
                // memory-write order matches the op1 load order (trace stays an ordered subsequence).
                StoreOperand(false, preConverted: true);

                // Overflow (result longer than op1's field): the truncated LOW digits are stored, STS.O is
                // left CLEAR, and we take the error return (no skip = P+1). Oracle-locked by the overflow
                // vectors (+999++2 -> 001 P+1; N5/N8/N12).
                if (ovf) error = true;
            }

            internal void Add(DecimalOperand opr2)
            {
                // ADDD: op1 + op2 -> op1 (op2SignFlip = +1). Multi-word nibble arithmetic (see DecimalAddSub).
                DecimalAddSub(opr2, +1);
            }

            internal void Sub(DecimalOperand opr2)
            {
                // SUBD: op1 - op2 -> op1. SUBD flips op2's sign then shares the ADDE body (op2SignFlip = -1).
                DecimalAddSub(opr2, -1);
            }

            // COMD core: EXACT signed decimal compare on the extracted digit magnitudes, aligned on their
            // decimal points - NO host double. `this` is op1 (A/D), opr2 is op2 (X/T); the result (-1/0/+1)
            // maps to the A register (1 = op1>op2, 0 = equal, 0xFFFF = op1<op2).
            //
            // WHY THE REWRITE: the old path computed `this.theRealValue - opr2.theRealValue`, where
            // theRealValue = integerMagnitude / 10^decimal_point in a 64-bit double (GetOperand, ~line 871).
            // A double has only ~15-16 significant decimal digits, so two operands agreeing in their first
            // 15 digits but differing lower down compared EQUAL - wrong for the ND's up-to-30-digit fields.
            // This is the same latent bug the ADDD/SUBD rewrite removed; it is now fixed here too, using the
            // SAME nibble helpers (TryDecodeBcdSign / ExtractMagnitude / CompareMagnitude) and mirroring the
            // nd100x C reference bcd_compare (see nd100x src/cpu/bcd.c ndfunc_comd).
            internal void CompareDecimal(DecimalOperand opr2)
            {
                // Signs (lenient decode - COMD never rejects a stray sign nibble, same as ADDD/SUBD).
                TryDecodeBcdSign(out int s1, out bool _);
                opr2.TryDecodeBcdSign(out int s2, out bool _);

                // decimal_point counts digits to the RIGHT of the point, so scaling BOTH magnitudes up to the
                // LARGER decimal_point puts equal place values in the same buffer column. We achieve that by
                // extracting each magnitude right-adjusted but LEFT-shifted by (max_dp - own_dp) low columns.
                int maxDp = decimal_point > opr2.decimal_point ? decimal_point : opr2.decimal_point;

                // Width must hold the widest magnitude (M-1 nibbles, M<=32 => 31 digits) plus the largest
                // left-shift (max_dp < fieldLength <= 31). 64 bytes covers both with margin. Zero-alloc.
                const int width = 64;
                Span<byte> a = stackalloc byte[width];
                Span<byte> b = stackalloc byte[width];
                a.Clear();
                b.Clear();

                // ExtractMagnitude right-adjusts into the span it is given and zero-fills the MSD side; passing
                // a sub-span that stops (max_dp - own_dp) columns short of the end leaves those low columns as
                // the zeros we cleared above -> a LEFT shift by that many digits (point alignment). This reuses
                // the identical extractor ADDD/SUBD use, so the byte-aligned odd-L pad is handled the same way.
                ExtractMagnitude(a.Slice(0, width - (maxDp - decimal_point)));
                opr2.ExtractMagnitude(b.Slice(0, width - (maxDp - opr2.decimal_point)));

                // A zero magnitude is neither positive nor negative, so -0 must compare EQUAL to +0.
                bool aZero = true, bZero = true;
                for (int i = 0; i < width; i++)
                {
                    if (a[i] != 0) aZero = false;
                    if (b[i] != 0) bZero = false;
                }
                if (aZero) s1 = 0;
                if (bZero) s2 = 0;

                int cmp;
                if (s1 != s2)
                {
                    // Different signs: the more-positive sign wins (e.g. + > 0 > -).
                    cmp = (s1 < s2) ? -1 : 1;
                }
                else
                {
                    // Same sign: compare magnitudes; if BOTH negative the larger magnitude is the SMALLER value.
                    cmp = CompareMagnitude(a, b);
                    if (s1 < 0) cmp = -cmp;
                }

                if (cmp > 0)
                    _cpu.regs.currentRegisters.A = 1;      // OPR1 > OPR2
                else if (cmp < 0)
                    _cpu.regs.currentRegisters.A = 0xFFFF; // OPR1 < OPR2
                else
                    _cpu.regs.currentRegisters.A = 0;      // OPR1 = OPR2
            }

            // PACK: convert the ASCII source `src` (op1) into packed BCD in `this` (op2, dest).
            // Works on raw bytes/nibbles (NOT theRealValue, which is never computed for ASCII).
            internal void ConvertToPackedDecimal(DecimalOperand src)
            {
                int Lsrc = src.fieldLength;      // ASCII bytes incl. sign
                int sign = +1;

                // Which byte holds the sign, and the [first..last] digit-byte range, per the sign format.
                int signByteIdx;
                int firstDigit, lastDigit;
                switch (src.ascii_format)
                {
                    case ASCII.embedded_trailing: signByteIdx = Lsrc - 1; firstDigit = 0; lastDigit = Lsrc - 1; break;
                    case ASCII.separate_trailing: signByteIdx = Lsrc - 1; firstDigit = 0; lastDigit = Lsrc - 2; break;
                    case ASCII.embedded_leading: signByteIdx = 0; firstDigit = 0; lastDigit = Lsrc - 1; break;
                    case ASCII.separate_leading: signByteIdx = 0; firstDigit = 1; lastDigit = Lsrc - 1; break;
                    default: signByteIdx = -1; firstDigit = 0; lastDigit = Lsrc - 1; break; // unsigned
                }

                // SEPARATE sign formats: the ASCII sign byte lives at signByteIdx, which is OUTSIDE the
                // [firstDigit..lastDigit] digit range (separate_trailing => range [0..Lsrc-2], sign at Lsrc-1;
                // separate_leading => range [1..Lsrc-1], sign at 0). The digit loop below therefore never
                // visits it, so decode it explicitly HERE. (Previously an in-loop separateSign branch tried to
                // do this, but i never equalled signByteIdx for the separate formats, so the sign was left at
                // its +1 default and a '-' separate operand was wrongly packed as positive - oracle-caught by
                // the PACK separate-leading/trailing vectors.) '+' = 0x2B, '-' = 0x2D; anything else is illegal.
                if (src.ascii_format == ASCII.separate_trailing || src.ascii_format == ASCII.separate_leading)
                {
                    byte sb = src.GetFieldByte(signByteIdx);
                    if (sb == 0x2B) sign = +1;
                    else if (sb == 0x2D) sign = -1;
                    else { PackError(2, signByteIdx); return; }
                }

                int[] digits = new int[32];      // MSD..LSD
                int nDigits = 0;
                for (int i = firstDigit; i <= lastDigit; i++)
                {
                    byte b = src.GetFieldByte(i);
                    bool embeddedSign = (i == signByteIdx) &&
                        (src.ascii_format == ASCII.embedded_trailing || src.ascii_format == ASCII.embedded_leading);

                    int digit;
                    if (embeddedSign)
                    {
                        // Manual Table 5 overpunch, or a plain ASCII digit (positive).
                        if (b == 0x7B) { digit = 0; sign = +1; }
                        else if (b == 0x7D) { digit = 0; sign = -1; }
                        else if (b >= 0x41 && b <= 0x49) { digit = b - 0x40; sign = +1; }
                        else if (b >= 0x4A && b <= 0x52) { digit = b - 0x49; sign = -1; }
                        else if (b >= 0x30 && b <= 0x39) { digit = b & 0x0F; sign = +1; }
                        else { PackError(2, i); return; }
                    }
                    else
                    {
                        if (b < 0x30 || b > 0x39) { PackError(2, i); return; }
                        digit = b & 0x0F;
                    }
                    digits[nDigits++] = digit;
                }

                // Output sign nibble: unsigned (this D2 bit 13) -> 0xF; else 0xC (+) / 0xD (-).
                int outSign = (((D2 >> 13) & 1) != 0) ? 0xF : (sign < 0 ? 0xD : 0xC);

                // Store right-adjusted into `this` (BCD), BYTE-ALIGNED LAYOUT with DESCRIPTOR capacity: the
                // field spans M = roundUpToEven(L) nibbles; the sign nibble lands at index M-1 and the L-1
                // SIGNIFICANT digits fill LSD..MSD, with any odd-L leading nibble forced to a zero pad. A
                // result longer than L-1 digits overflows (low digits still stored). Even L is M==L, cap==M-1,
                // unchanged. See ByteAlignedNibbles / PackMagnitudeToField (same layout rule).
                int m = ByteAlignedNibbles;
                int cap = fieldLength - 1;   // significant digit capacity = descriptor L-1 (not M-1)
                SetFieldNibble(m - 1, outSign);
                int di = nDigits - 1;
                for (int pos = m - 2; pos >= 0; pos--)
                {
                    int slotFromLsd = (m - 2) - pos;
                    if (slotFromLsd < cap)
                        SetFieldNibble(pos, (di >= 0) ? digits[di--] : 0);
                    else
                        SetFieldNibble(pos, 0);   // forced leading-zero pad (odd-L byte alignment)
                }

                bool ovf = false;
                while (di >= 0) { if (digits[di] != 0) ovf = true; di--; }

                StoreOperand(false, preConverted: true);   // read-modify-write (out-of-field words preserved)

                if (ovf) { error = true; errorCode = 3; }  // overflow: field written, no skip
            }

            // Illegal-code / error reporting for PACK: error code into D bits 0-4; for code 2 (illegal code)
            // also set bit 15 of BOTH A and D (they point to the bad byte). Exact low-bit byte pointer is
            // UNCERTAIN (design flagged) - only bit15 is manual-pinned.
            void PackError(byte code, int byteIndex)
            {
                error = true;
                errorCode = code;
                _cpu.regs.currentRegisters.D = (ushort)((_cpu.regs.currentRegisters.D & ~0x1F) | (code & 0x1F));
                if (code == 2)
                {
                    _cpu.regs.currentRegisters.A |= 0x8000;
                    _cpu.regs.currentRegisters.D |= 0x8000;
                }
            }

            // UPACK: convert the BCD source `src` (op1) into ASCII in `this` (op2, dest). Raw nibble/byte work.
            internal void ConvertToUnpackedDecimal(DecimalOperand src)
            {
                int Lsrc = src.fieldLength;      // BCD nibbles incl. sign
                // BYTE-ALIGNED source read: the BCD field spans Msrc = roundUpToEven(Lsrc) nibbles; the sign
                // nibble is at the byte-aligned index Msrc-1, and the Lsrc-1 SIGNIFICANT magnitude digits are
                // the LOW Lsrc-1 nibbles (indices `pad`..Msrc-2), where `pad` = Msrc-Lsrc is the odd-Lsrc
                // leading zero-pad nibble that is skipped. Even Lsrc is Msrc==Lsrc, pad==0, unchanged.
                // See ByteAlignedNibbles.
                int Msrc = src.ByteAlignedNibbles;
                int pad = Msrc - Lsrc;                                // 0 (even) or 1 (odd) leading pad nibbles
                int signNib = src.GetFieldNibble(Msrc - 1);
                int sign; bool unsignedSrc = false;
                switch (signNib)
                {
                    case 0xA: case 0xC: case 0xE: sign = +1; break;   // Manual: A/C/E = +
                    case 0xB: case 0xD: sign = -1; break;             // B/D = -
                    case 0xF: sign = +1; unsignedSrc = true; break;   // F = unsigned
                    default: PackError(2, Msrc - 1); return;          // illegal sign nibble
                }

                int[] digits = new int[32];    // MSD..LSD
                int nDigits = 0;
                for (int i = pad; i < Msrc - 1; i++)   // Lsrc-1 significant digits (skip the odd-Lsrc pad nibble)
                {
                    int nib = src.GetFieldNibble(i);
                    if (nib > 9) { PackError(2, i); return; }         // illegal digit nibble
                    digits[nDigits++] = nib;
                }

                bool unsignedReq = unsignedSrc || (((D2 >> 13) & 1) != 0);

                int Ldst = fieldLength;         // ASCII bytes
                int signByteIdx, firstDigit, lastDigit;
                switch (ascii_format)
                {
                    case ASCII.embedded_trailing: signByteIdx = Ldst - 1; firstDigit = 0; lastDigit = Ldst - 1; break;
                    case ASCII.separate_trailing: signByteIdx = Ldst - 1; firstDigit = 0; lastDigit = Ldst - 2; break;
                    case ASCII.embedded_leading: signByteIdx = 0; firstDigit = 0; lastDigit = Ldst - 1; break;
                    case ASCII.separate_leading: signByteIdx = 0; firstDigit = 1; lastDigit = Ldst - 1; break;
                    default: signByteIdx = -1; firstDigit = 0; lastDigit = Ldst - 1; break; // unsigned
                }
                bool ovf = nDigits > (lastDigit - firstDigit + 1);

                // Fill digit bytes right-adjusted (lastDigit = LSD), zero-fill the high bytes with ASCII '0'.
                int di = nDigits - 1;
                for (int pos = lastDigit; pos >= firstDigit; pos--)
                {
                    int digit = (di >= 0) ? digits[di--] : 0;
                    byte b;
                    if (pos == signByteIdx && !unsignedReq &&
                        (ascii_format == ASCII.embedded_trailing || ascii_format == ASCII.embedded_leading))
                    {
                        // Manual Table-5 overpunch (encode sign + digit into one byte).
                        b = (sign < 0) ? (digit == 0 ? (byte)0x7D : (byte)(0x49 + digit))
                                       : (digit == 0 ? (byte)0x7B : (byte)(0x40 + digit));
                    }
                    else
                    {
                        b = (byte)(0x30 | digit);
                    }
                    SetFieldByte(pos, b);
                }

                // Separate sign byte (leading/trailing): '+'=0x2B, '-'=0x2D; unsigned -> plain '0'.
                if (signByteIdx >= 0 &&
                    (ascii_format == ASCII.separate_trailing || ascii_format == ASCII.separate_leading))
                {
                    SetFieldByte(signByteIdx, unsignedReq ? (byte)0x30 : (byte)(sign < 0 ? 0x2D : 0x2B));
                }

                StoreOperand(true, preConverted: true);   // read-modify-write, out-of-field bytes preserved
                if (ovf) { error = true; errorCode = 3; } // overflow -> no skip
            }

            // ==========================================================================================
            //  SHDE - decimal shift on raw packed BCD NIBBLES (Phase 3, part 9)
            // ==========================================================================================
            // Replaces the old host-string ShiftBCD engine (which rounded PER shift-step, mis-modelled the
            // direction/overflow, and lost precision through double-parse) with an exact nibble shifter that
            // mirrors the RASK microcode SHDE routine (control-store 011121..011360, LEFT SHIFT at 011174,
            // RIGHT SHIFT at 011360, rounding at SADD/RWRIT, overflow test at FINSH 011267 / NOVFL 011346).
            //
            // ALL FOUR ambiguities were resolved by probing the LIVE ND-110 RASK oracle on single-word fields
            // (see SHDE_Probe_OracleGroundTruth in Emulated.Tests\ND110\ND110_CompareOpcodes.cs); the exact
            // observed oracle values are quoted per rule below:
            //
            //  (1) DIRECTION + count: shiftCount = op1.decimal_point - op2.decimal_point. POSITIVE => shift op1
            //      RIGHT by that many digits; NEGATIVE => shift op1 LEFT by |count|. (Oracle: op1.dp=1,op2.dp=0
            //      +123 -> op2 +012 [right by 1]; op1.dp=0,op2.dp=1 +123 -> op2 +230 [left by 1].)
            //  (2) ROUNDING (op2 D2 bit 10): on a RIGHT shift, ROUND-ONCE half-up keyed on the MOST-SIGNIFICANT
            //      discarded digit (>= 5 adds one). NOT per-digit. (Oracle: 125>>1 rnd -> 013; 124>>1 rnd -> 012;
            //      149>>2 rnd -> 001 [most-sig dropped '4' < 5, per-digit would give 002]; 155>>2 rnd -> 002.)
            //  (3) LEFT-shift overflow / field truncation: if a NON-ZERO digit falls off the MSD end of op2's
            //      field, take the ERROR return (P+1) but STILL store the surviving low digits; STS.O is left
            //      CLEAR. (Oracle: +123 left 1 -> op2 +230, P+1, STS.O=0; +023 left 1 -> op2 +230, P+2 [only a
            //      zero lost].)
            //  (4) decimal_point: it is ONLY the shift-count source - there is no separate field realignment;
            //      the shifted op1 digits are stored right-adjusted in op2's field. SIGN: op1's sign propagates
            //      to op2 (14 oct/0xC = +, 15 oct/0xD = -); an unsigned op1 (0xF) becomes + UNLESS op2 D2 bit 13
            //      is set, when op2 gets the unsigned 0xF nibble. (Oracle: -123 -> op2 -123 (0x123D); op2 bit13
            //      +123 -> u123 (0x123F); op1 0xF +123 -> op2 +123 (0x123C).)
            //
            // Everything is zero-alloc (stackalloc digit buffers, max field = 31 nibbles => 30 digits, plus a
            // left-shift can append up to 31 zeros, so 64 bytes is ample). NOTE: like the ADDD/SUBD rewrite,
            // input digit/sign nibbles are NOT validated here (the oracle was not probed for SHDE illegal-code
            // reporting - deferred to the post-redeploy multiword sweep); valid-digit inputs are exact.
            /// <summary>
            /// Decimal shift. Shifts the SOURCE operand <paramref name="op1"/> (A/D) and stores the shifted
            /// result into THIS operand's (op2, X/T) memory field. The shift count is the difference in the two
            /// operands' decimal-point positions: <c>op1.dp - op2.dp</c> (positive shifts right, negative left).
            /// Sets <see cref="error"/> (error return, no skip) when a non-zero digit is shifted/truncated out of
            /// op2's field. The memory-access order (read op1, read op2, write op2) is preserved so the
            /// SyncStepRemoteCpu ordered-subsequence check against the RASK oracle still holds.
            /// </summary>
            /// <param name="op1">The source decimal operand (A/D) whose digits are shifted.</param>
            internal void SHDE(DecimalOperand op1)
            {
                if (_type != OperandType.BCD)
                {
                    // SHDE operands are always BCD - guard defensively.
                    Logger.Log($"> SHDE on non-BCD operand", Logger.LogLevel.Machine);
                    Debug.Assert(false);
                    return;
                }

                // An EMPTY op2 (fieldLength 0) has nowhere to store the shifted result: take the error return
                // (no skip, P+1) and leave op2 unchanged - mirrors the ADDD FIROP empty-destination path.
                if (fieldLength == 0)
                {
                    error = true;
                    return;
                }

                // Source sign (op1). Unsigned (0xF) and any illegal nibble default to '+', per ADDD leniency.
                op1.TryDecodeBcdSign(out int srcSign, out bool _);

                // BYTE-ALIGNED LAYOUT, DESCRIPTOR capacity. op1 (source) has Lsrc-1 SIGNIFICANT magnitude
                // nibbles and op2 (dest) has Ldst-1 significant digit slots; the sign nibble of each is at the
                // byte-aligned last nibble (index M-1, M = roundUpToEven(L)) and an odd-L leading nibble is a
                // forced zero pad, NOT extra precision. Even L is M==L, pad==0, so every single/multi-word SHDE
                // vector (which uses even L4/L8) is unchanged. See ByteAlignedNibbles / PackMagnitudeToField.
                int srcPad = op1.ByteAlignedNibbles - op1.fieldLength;                    // 0 (even) / 1 (odd) op1 pad
                int srcDigits = (op1.fieldLength == 0) ? 0 : op1.fieldLength - 1;         // op1 significant digit count
                int dstCap = fieldLength - 1;                                            // op2 significant capacity (excl sign)

                // Extract op1's SIGNIFICANT magnitude digits MSD-first, skipping the odd-Lsrc leading pad nibble.
                Span<byte> src = stackalloc byte[srcDigits > 0 ? srcDigits : 1];
                for (int i = 0; i < srcDigits; i++) src[i] = (byte)op1.GetFieldNibble(srcPad + i);

                // (1) Shift count = op1.dp - op2.dp. >0 => shift RIGHT, <0 => shift LEFT (oracle-locked).
                int count = op1.decimal_point - this.decimal_point;

                // Working magnitude buffer (MSD-first) produced by the shift.
                Span<byte> work = stackalloc byte[64];
                int wlen = 0;
                bool overflow = false;

                if (count == 0)
                {
                    // No shift - copy op1's digits straight across (still re-signed and right-adjusted below).
                    for (int i = 0; i < srcDigits; i++) work[wlen++] = src[i];
                }
                else if (count > 0)
                {
                    // RIGHT shift by `count`: drop the `count` least-significant digits (integer /10^count).
                    int keep = srcDigits - count;
                    if (keep < 0) keep = 0;
                    for (int i = 0; i < keep; i++) work[wlen++] = src[i];

                    // (2) Round-once half-up on the MOST-SIGNIFICANT discarded digit (the one just below the
                    //     retained LSD), when op2's rounding bit (D2 bit 10) is set.
                    if (rounding_on && count <= srcDigits)
                    {
                        int dropMsd = src[keep]; // src[srcDigits - count] = first discarded digit
                        if (dropMsd >= 5)
                        {
                            int carry = 1;
                            for (int i = wlen - 1; i >= 0 && carry != 0; i--)
                            {
                                int s = work[i] + carry;
                                work[i] = (byte)(s % 10);
                                carry = s / 10;
                            }
                            if (carry != 0)
                            {
                                // Rounding grew the magnitude by one digit (e.g. 999 -> 1000) - prepend it.
                                for (int i = wlen; i > 0; i--) work[i] = work[i - 1];
                                work[0] = (byte)carry;
                                wlen++;
                            }
                        }
                    }
                }
                else
                {
                    // LEFT shift by -count: multiply by 10^k, i.e. append k zero digits on the LSD side.
                    int k = -count;
                    for (int i = 0; i < srcDigits; i++) work[wlen++] = src[i];
                    for (int i = 0; i < k; i++) work[wlen++] = 0;
                }

                // Right-adjust `work` (MSD-first, wlen digits) into op2's byte-aligned field. The dest's
                // SIGNIFICANT capacity is dstCap = Ldst-1 nibbles; the LSD aligns to nibble Mdst-2 (just left of
                // the sign at Mdst-1) and any odd-Ldst leading nibble is a forced zero pad. (3) A NON-ZERO digit
                // shifted off the MSD end of the significant window is a significant loss -> error return (the
                // surviving low digits are still stored). `drop` may be negative (source shorter than the field).
                int mdst = ByteAlignedNibbles;
                int drop = wlen - dstCap;
                for (int i = 0; i < drop; i++) if (work[i] != 0) overflow = true;

                // Fill the Mdst-1 magnitude nibbles from LSD (nibble Mdst-2) upward: the low dstCap (=Ldst-1)
                // slots take work LSD..MSD (aligning work[wlen-1] to nibble Mdst-2); higher slots are forced pad.
                for (int pos = mdst - 2; pos >= 0; pos--)
                {
                    int slotFromLsd = (mdst - 2) - pos;   // 0 = LSD slot (just left of the sign)
                    int d = 0;
                    if (slotFromLsd < dstCap)
                    {
                        int wi = wlen - 1 - slotFromLsd;  // align work[wlen-1] (its LSD) to nibble Mdst-2
                        d = (wi >= 0 && wi < wlen) ? work[wi] : 0;
                    }
                    SetFieldNibble(pos, d);               // slots >= dstCap -> forced 0 pad (odd-Ldst byte align)
                }

                // (4) Output sign nibble: op2 unsigned (D2 bit 13) => 0xF; else op1 negative => 0xD (15 oct);
                //     else 0xC (14 oct, +). An unsigned op1 (0xF) thus becomes + unless op2 forces unsigned.
                bool op2Unsigned = ((D2 >> 13) & 1) != 0;
                int outSign = op2Unsigned ? 0xF : (srcSign < 0 ? 0xD : 0xC);
                // BYTE-ALIGNED: sign nibble goes to the LAST byte-aligned nibble (index M-1), not L-1. See ByteAlignedNibbles.
                SetFieldNibble(ByteAlignedNibbles - 1, outSign);

                // Read-modify-write store: SetFieldNibble already updated op2's field words in place, so
                // out-of-field nibbles sharing a boundary word are preserved (preConverted:true), and the
                // op2 write follows the op1/op2 reads (trace stays an ordered subsequence of the oracle's).
                StoreOperand(false, preConverted: true);

                // Significant digit loss (left-shift overflow or field truncation) => error return (P+1). The
                // surviving low digits are already stored, and STS.O is left CLEAR (oracle-locked).
                if (overflow) error = true;
            }
        }
    }
}
