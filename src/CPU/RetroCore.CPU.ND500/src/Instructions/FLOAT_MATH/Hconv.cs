//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// HCONV - Convert to halfword
        ///
        /// Format: t1 HCONV &lt;source/r/t1&gt;, &lt;dest/w/H&gt;
        ///
        /// Assembly (5 real opcodes, source-major packed grid: sources [BI,BY,W,F,D] -- the
        /// target type H is REMOVED, so there is NO H->H self-convert, and F IS a real source.
        /// Ronny-adjudicated Model B 2026-07-29: the microcode LABE has HCONVF @002700 and NO
        /// HCONVH, and nd500x + the ND-500 assembler variant table agree. See the opcode-derived
        /// DataType switch below):
        ///   BI HCONV (bit    to halfword convert)           Hex 0xFD45
        ///   BY HCONV (byte   to halfword convert)           Hex 0xFD4A
        ///   W  HCONV (word   to halfword, low-16 truncate)  Hex 0xFD55
        ///   F  HCONV (float  to halfword convert)           Hex 0xFD5A
        ///   D  HCONV (double to halfword convert)           Hex 0xFD5F
        ///
        /// Operation: &lt;source&gt; type converted to halfword -&gt; &lt;dest&gt;
        ///
        /// Description:
        ///   The &lt;source&gt; operand is converted to a halfword value and stored in the
        ///   &lt;dest&gt; operand. For integer types, conversion of shorter to longer
        ///   data type is by sign extension. Conversion of longer to shorter data
        ///   types is by truncation and may cause integer overflow. The result
        ///   is not rounded.
        ///
        /// Trap conditions: Addressing traps, Illegal Operand Value (IOV, ignorable) on
        /// truncation overflow -- unlike BYCONV, the destination is left unwritten.
        ///
        /// Data status bits (only updated when no overflow occurred):
        ///   result = 0 -&gt; Z
        ///   result.signbit -&gt; S
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.2
        /// </summary>
        void Hconv()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: HCONV expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // fi.DataType is UNRELIABLE for HCONV: the instruction metadata's prefix mask
            // (instructions.json) lists BI|BY|W|F|D (correctly H-excluded), but DetermineDataType's
            // %count variant lookup still mis-indexes here, so derive the true per-opcode SOURCE
            // type directly from the opcode. Source-major packed grid, target H removed:
            // 0xFD45=BI, 0xFD4A=BY, 0xFD55=W, 0xFD5A=F, 0xFD5F=D. This matches the microcode
            // (LABE HCONVF @002700 exists, no HCONVH) + nd500x. Same class as the LOOP fix.
            DataType dataType;
            switch (fi.OpCode)
            {
                case 0xFD45: dataType = DataType.BI; break;
                case 0xFD4A: dataType = DataType.BY; break;
                case 0xFD55: dataType = DataType.W; break; // W HCONV: WORD source, low-16 truncation, NO trap (microcode HCONVW @001545)
                case 0xFD5A: dataType = DataType.F; break; // F HCONV (float->halfword): microcode HCONVF @002700. Ronny-adjudicated Model B 2026-07-29 (LABE has HCONVF, no HCONVH; nd500x + assembler agree). Was WRONGLY DataType.W.
                case 0xFD5F: dataType = DataType.D; break;
                default: dataType = fi.DataType; break; // Unknown opcode: fall back
            }

            // Read source operand value
            ulong sourceValue = ReadOperandValue(fi.Operands[0], dataType, FetchedInstruction.GetDataWidth(dataType));

            // Convert source to halfword (16-bit signed integer)
            ushort halfwordResult = 0;
            bool overflow = false;
            bool wordOverflow = false;

            switch (dataType)
            {
                case DataType.BI:
                    // Bit to halfword: 0 -> 0, 1 -> 1
                    halfwordResult = (ushort)(sourceValue & 0x1);
                    break;

                case DataType.BY:
                    // Byte to halfword: sign extension
                    sbyte byteValue = (sbyte)(sourceValue & 0xFF);
                    halfwordResult = (ushort)(short)byteValue;
                    break;

                case DataType.H:
                    // Halfword to halfword: direct assignment
                    halfwordResult = (ushort)(sourceValue & 0xFFFF);
                    break;

                case DataType.W:
                    // Word to halfword: read the FULL 32-bit word and truncate to the low 16.
                    // The old code mapped 0xFD55 to DataType.H, which made ReadOperandValue fetch
                    // only 2 bytes AT THE WORD'S ADDRESS - on the big-endian ND-500 that is the
                    // MOST-significant half, so every small word (the ND LINKER's saved INBT
                    // break-char 0x0000000D among them) converted to 0 and the linker skipped its
                    // pending-output flush, corrupting the DOM header fields. nd500x hit the
                    // identical bug (Hconv.c 0xFD55 note: "any small int came back as 0",
                    // resume()'s pstindex panic) and fixed it the same way. NO overflow trap:
                    // the cross-core oracle (functional + microword, HCONVW @001545) gives
                    // 0x12345678 -> 0x5678 with no trap. [LINKER-B01 fix part 10, 2026-08-09]
                    int wordValue = (int)(sourceValue & 0xFFFFFFFF);
                    halfwordResult = (ushort)(wordValue & 0xFFFF);
                    overflow = false;
                    // That is the ND-5000. The ND-500 reports the overflow, as the manual says in 15.2; the
                    // cut-off halfword is stored all the same.
                    wordOverflow = cpu.Generation == Servicer.Nd500Generation.ND500 && wordValue != (short)halfwordResult;
                    break;

                case DataType.F:
                    // Float to halfword: convert to integer first, then to halfword
                    ND500Float floatValue = (uint)(sourceValue & 0xFFFFFFFF);
                    int floatAsInt = floatValue.ToInt32();
                    halfwordResult = (ushort)(floatAsInt & 0xFFFF);
                    // Check for overflow
                    overflow = floatAsInt < -32768 || floatAsInt > 32767;
                    break;

                case DataType.D:
                    // Double to halfword: convert to integer first, then to halfword
                    ND500Double doubleValue = sourceValue;
                    long doubleAsLong = doubleValue.ToInt64();
                    halfwordResult = (ushort)(doubleAsLong & 0xFFFF);
                    // Check for overflow
                    overflow = doubleAsLong < -32768 || doubleAsLong > 32767;
                    break;
            }

            // Handle overflow trap. Per the C reference (Hconv.c), HCONV does NOT write
            // the destination on overflow (unlike BYCONV, which writes the truncated
            // result before trapping) -- the ignorable integer overflow (O) trap is raised and the
            // instruction returns without touching <dest> or the Z/S/C/O flags.
            if (overflow)
            {
                // ND-05.009.4 15.2 trap conditions: "Integer overflow (O)" - ST bit 9, not the
                // illegal operand value bit 16 this used to raise. nd500x Hconv.c raises TRAP_O.
                cpu.RaiseTrap(CpuND500.TrapCondition.O, regs.PC, 0, "Integer overflow in halfword conversion");
                return;
            }

            // Write result to destination halfword operand (always H type)
            WriteOperandValue(fi.Operands[1], halfwordResult, DataType.H, 2);

            // Set status bits based on result.
            regs.ST.Z = (halfwordResult == 0);

            // SIGN FLAG = the sign bit of the HALFWORD result, for every source type.
            //
            // HISTORY, kept because the wrong answer was "verified" once. From 2026-07-27 to
            // 2026-09-09 W HCONV (0xFD55) forced S = 0 ("word-width sign of a zero-extended
            // halfword"), adjudicated by single-stepping B30 words 001545 -> 001546 -> 003217 ->
            // 003220. Those words are HCONVW - the LABE names are source-CONV-target, so HCONVW is
            // the HALFWORD-to-WORD convert (H WCONV, 0xFD50), not this instruction. The dispatch map
            // sent 0xFD55 there until the direction correction of 2026-09-08 (rung 2 of the
            // swapper ladder, IntConvertDispatchDirectionTests), so the single-step measured the
            // other instruction, with a zero-extended SARG on top. W HCONV is WCONVH @001556:
            //   001557  ALU,A TYP,HW A,SC3 B,X1 D,ALU,REG37 ST,SAVA WRITE
            // - the status save is TYPED HALFWORD by the microword itself, so S is bit 15 of the
            // result. The manual says the same ("result.signbit -> S", chapter 15.2), and so did
            // this file before 2026-07-27. Five FLOAT_MATH_hconv vectors carried the S=0 reading
            // and were corrected with this change. [W HCONV S restored 2026-09-09]
            regs.ST.S = ((short)halfwordResult < 0); // sign bit of the halfword result
            regs.ST.C = false;
            regs.ST.O = wordOverflow;

            if (wordOverflow)
            {
                cpu.TrapIntegerOverflow(regs.PC, "Integer overflow in halfword conversion");
            }

            // DEBUG: Logger.Log($"ND-500: HCONV instruction implemented at PC={regs.PC:X8} (source: {sourceValue:X} -> halfword: {halfwordResult:X4})", Logger.LogLevel.Machine);
        }
    }
}
