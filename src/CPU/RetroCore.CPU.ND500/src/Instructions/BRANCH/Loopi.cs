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
        /// LOOPI - Loop with increment
        ///
        /// Format: t LOOPI &lt;index/rw/t&gt;, &lt;limit/r/t&gt;, &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   BY LOOPI:B (byte loop increment)      Hex 0xFCDE
        ///   BY LOOPI:H (byte loop increment)      Hex 0xFD1E
        ///   H LOOPI:B  (halfword loop increment)  Hex 0xFCDF
        ///   H LOOPI:H  (halfword loop increment)  Hex 0xFD1F
        ///   W LOOPI:B  (word loop increment)      Hex 0x00BF
        ///   W LOOPI:H  (word loop increment)      Hex 0x00E1
        ///   F LOOPI:B  (float loop increment)     Hex 0xFD1C
        ///   F LOOPI:H  (float loop increment)     Hex 0xFD21
        ///   D LOOPI:B  (double float loop increment) Hex 0xFD1D
        ///   D LOOPI:H  (double float loop increment) Hex 0xFD22
        ///
        /// Operation:
        ///   if (&lt;index&gt; + 1) - &lt;limit&gt; &gt; 0 then
        ///     address of next instruction -&gt; P
        ///   else
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        ///   &lt;index&gt; + 1 -&gt; &lt;index&gt;
        ///
        /// Description:
        ///   The &lt;index&gt; operand is incremented by one and compared with &lt;limit&gt;.
        ///   If it is less than or equal to &lt;limit&gt;, the signed &lt;&lt;displacement&gt;&gt;
        ///   is added to the program counter; otherwise control goes to the next
        ///   instruction.
        ///
        ///   Normally the LOOPI instruction will be placed at the end of the loop,
        ///   with a negative &lt;&lt;displacement&gt;&gt;.
        ///
        /// Trap conditions:
        ///   - Addressing traps
        ///   - Branch trap (BT)
        ///
        /// Data status bits:
        ///   - Integer variants (BY/H/W): unaffected.
        ///   - Float variants (F/D): modified index = 0 -&gt; Z, modified index.signbit -&gt; S.
        ///     BT is set when the F/D variant takes the branch.
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.4
        /// </summary>
        void Loopi()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: LOOPI expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The counter data type is the instruction's data type. fi.DataType is now reliable:
            // DetermineDataType derives it from (variantNumber % dataTypeCount) and the nd500-opcodes
            // exporter numbers the LOOPI variants displacement-major (fixed at the source 2026-07-27),
            // so e.g. 0xFD1E "BY LOOPI:H" = variant 5 -> BY. (This used to need a per-opcode switch
            // because the exporter's datatype-major numbering made fi.DataType wrong.)
            DataType dataType = fi.DataType;
            bool isFloatType = (dataType == DataType.F || dataType == DataType.D);

            // Displacement width is determined by the OPCODE variant, NOT the data type.
            //   :H variants (halfword displacement): 0xFD1E, 0xFD1F, 0x00E1, 0xFD21, 0xFD22
            //   all other LOOPI opcodes use a 1-byte signed displacement.
            bool isHalfwordDisp = (fi.OpCode == 0xFD1E || fi.OpCode == 0xFD1F ||
                                   fi.OpCode == 0x00E1 || fi.OpCode == 0xFD21 ||
                                   fi.OpCode == 0xFD22);

            bool shouldLoop;

            if (isFloatType)
            {
                bool isDouble = (dataType == DataType.D);

                // Index is always the float/double register or memory read-write operand.
                double fpIndex = ReadOperandAsIeeeFloat(fi.Operands[0], isDouble);

                // Limit may be an integer constant even in the F/D variants.
                double fpLimit = ReadOperandAsIeeeFloatOrIntConstant(fi.Operands[1], isDouble);

                fpIndex += 1.0;

                ulong nativeBits = WriteOperandAsIeeeFloat(fi.Operands[0], fpIndex, isDouble);

                // Z/S flags reflect the modified index, using the raw IEEE-754 bits written
                // by WriteOperandAsIeeeFloat (bit31 sign / all-zero-bits zero-test are the
                // same test SetStatusZS already performs, so it works unchanged here).
                SetStatusZS(nativeBits, isDouble ? DataType.D : DataType.F);

                shouldLoop = (fpIndex <= fpLimit);
            }
            else
            {
                // Integer variants: <index> is read AND written at the instruction's own
                // data type, NOT forced to WORD.
                //
                // ND-05.009.4 section 13.4: "The <index> and <limit> operands are of the
                // same data type, which may be BY, H, W, F or D." Confirmed in the
                // ND-5800-B30 microcode (ND/5000/Decode/MICRO-5800-B30.LIST),
                // where the whole LOOP family runs under TYP,DR = "data type controlled
                // by ICA" (MICROCODE-FIELDS.md bits 100-98).
                //
                // This was a REAL, observed bug, not a theoretical one. The ND linker's
                // NRF record scanner reads (control & 7) length bytes with a HALFWORD
                // index in memory:
                //     B001D813: by2 =:  b.0x16      ; unrelated byte, ADJACENT
                //     B001D816: h stz   b.0x14      ; index = 0, two bytes only
                //     B001D891: FC DF 45 48 93      ; H LOOPI:B b.0x14, b.0x20, -109
                // A WORD read of b.0x14 also swallowed b.0x16, so the index came back as
                // 0x00000800 instead of 0, incremented to 0x0801, and (short)0x0801 =
                // 2049 > limit 1 ended the loop after ONE iteration instead of two. The
                // scanner then desynchronised from the record stream and the linker
                // rejected EVERY object file with
                //   *** ERROR - "4" in module  is illegal control byte.  (0054:16)
                // See nd500x docs/HANDOFF_LOOPI_INDEX_DATATYPE.md.
                //
                byte indexWidth = (byte)FetchedInstruction.GetDataWidth(dataType);
                ulong index = ReadOperandValue(fi.Operands[0], dataType, indexWidth);
                ulong limit = ReadOperandValue(fi.Operands[1], dataType, FetchedInstruction.GetDataWidth(dataType));

                // ABORT if reading the index or limit page-faulted: do not write back a garbage
                // index or branch on a garbage comparison. LOOPI re-executes after pagein.
                // See CpuND500.Trap.cs InstructionAborted.
                if (cpu.InstructionAborted)
                    return;

                index++;

                WriteOperandValue(fi.Operands[0], index, dataType, indexWidth);

                // 13.4: "modified index = 0 -> Z, modified index.signbit -> S", as in LOOPD.
                SetStatusZS(index, dataType);

                switch (dataType)
                {
                    case DataType.BY:
                        shouldLoop = ((sbyte)index <= (sbyte)limit);
                        break;
                    case DataType.H:
                        shouldLoop = ((short)index <= (short)limit);
                        break;
                    default: // DataType.W
                        shouldLoop = ((int)index <= (int)limit);
                        break;
                }
            }

            if (shouldLoop)
            {
                DecodedOperand dispOperand = fi.Operands[2];
                byte dispWidth = isHalfwordDisp ? (byte)2 : (byte)1;
                long displacement = (long)ReadOperandValue(dispOperand, DataType.H, dispWidth);
                displacement = isHalfwordDisp ? (short)(ushort)displacement : (sbyte)(byte)displacement;

                // ABORT if the displacement read page-faulted: do not overwrite P (possibly the
                // installed handler PC) with a garbage branch target. See InstructionAborted.
                if (cpu.InstructionAborted)
                    return;

                // Jump back to start of loop (relative to instruction START address)
                regs.P = (uint)((long)fi.StartAddress + displacement);

                // BT (Branch Trap, bit 18) is only set for the F/D variants when the
                // branch is taken -- mirrors the C reference.
                if (isFloatType)
                {
                    regs.ST.BT = true;
                }
            }
            // else: fall through to next instruction (PC advance handled by the fetch/execute pipeline)
        }
    }
}
