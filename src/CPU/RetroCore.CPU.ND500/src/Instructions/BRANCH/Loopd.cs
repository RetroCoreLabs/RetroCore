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
        /// LOOPD - Loop with decrement
        ///
        /// Format: t LOOPD &lt;index/rw/t&gt;, &lt;limit/r/t&gt;, &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   BY LOOPD:B (byte loop decrement)      Hex 0xFD23
        ///   BY LOOPD:H (byte loop decrement)      Hex 0xFD28
        ///   H LOOPD:B  (halfword loop decrement)  Hex 0xFD24
        ///   H LOOPD:H  (halfword loop decrement)  Hex 0xFD29
        ///   W LOOPD:B  (word loop decrement)      Hex 0xFD25
        ///   W LOOPD:H  (word loop decrement)      Hex 0xFD2A
        ///   F LOOPD:B  (float loop decrement)     Hex 0xFD26
        ///   F LOOPD:H  (float loop decrement)     Hex 0xFD2B
        ///   D LOOPD:B  (double float loop decrement) Hex 0xFD27
        ///   D LOOPD:H  (double float loop decrement) Hex 0xFD2C
        ///
        /// Operation:
        ///   if (&lt;index&gt; - 1) - &lt;limit&gt; &lt; 0 then
        ///     address of next instruction -&gt; P
        ///   else
        ///     P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///   endif
        ///   &lt;index&gt; - 1 -&gt; &lt;index&gt;
        ///
        /// Description:
        ///   The &lt;index&gt; operand is decremented by one and compared with &lt;limit&gt;.
        ///   If it is greater than or equal to &lt;limit&gt;, the signed &lt;&lt;displacement&gt;&gt;
        ///   is added to the program counter; otherwise control goes to the next
        ///   instruction.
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
        /// Reference: ND-500 Reference Manual, Chapter 13.5
        /// </summary>
        void Loopd()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: LOOPD expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // The counter data type is the instruction's data type. fi.DataType is now reliable:
            // DetermineDataType derives it from (variantNumber % dataTypeCount) and the nd500-opcodes
            // exporter numbers the LOOPD variants displacement-major (fixed at the source 2026-07-27),
            // so e.g. 0xFD24 = H, 0xFD25 = W. (This used to need a per-opcode switch because the
            // exporter's datatype-major numbering made fi.DataType wrong.)
            DataType dataType = fi.DataType;
            bool isFloatType = (dataType == DataType.F || dataType == DataType.D);

            // Displacement width is determined by the OPCODE variant:
            //   :B variants (0xFD23, 0xFD24, 0xFD25, 0xFD26, 0xFD27): 1-byte signed displacement
            //   :H variants (0xFD28, 0xFD29, 0xFD2A, 0xFD2B, 0xFD2C): 2-byte signed displacement
            bool isHalfwordDisp = (fi.OpCode == 0xFD28 || fi.OpCode == 0xFD29 ||
                                   fi.OpCode == 0xFD2A || fi.OpCode == 0xFD2B ||
                                   fi.OpCode == 0xFD2C);

            bool shouldLoop;

            if (isFloatType)
            {
                bool isDouble = (dataType == DataType.D);

                // Index is always the float/double register or memory read-write operand.
                double fpIndex = ReadOperandAsIeeeFloat(fi.Operands[0], isDouble);

                // Limit may be an integer constant even in the F/D variants.
                double fpLimit = ReadOperandAsIeeeFloatOrIntConstant(fi.Operands[1], isDouble);

                fpIndex -= 1.0;

                ulong nativeBits = WriteOperandAsIeeeFloat(fi.Operands[0], fpIndex, isDouble);

                // Z/S flags reflect the modified index, using the raw IEEE-754 bits written
                // by WriteOperandAsIeeeFloat (bit31 sign / all-zero-bits zero-test are the
                // same test SetStatusZS already performs, so it works unchanged here).
                SetStatusZS(nativeBits, isDouble ? DataType.D : DataType.F);

                shouldLoop = (fpIndex >= fpLimit);
            }
            else
            {
                // Integer variants: <index> is read AND written at the instruction's own
                // data type, NOT forced to WORD.
                //
                // ND-05.009.4 section 13.5: "The <index> and <limit> operands are of the
                // same data type, which may be BY, H, W, F or D."
                //
                // Confirmed in the ND-5800-B30 microcode listing
                // (/mnt/d/ND/5000/Decode/MICRO-5800-B30.LIST): LOOPDB @000612 and
                // LOOPDH @000616 run every step -- the decrement ALU,A-1, the compare
                // ALU,B-A and the write-back ALU,A ... WRITE -- under TYP,DR, which
                // MICROCODE-FIELDS.md bits 100-98 define as "data type controlled by
                // ICA". The hardware never widens the index to a word.
                //
                // Forcing WORD is wrong whenever <index> is a MEMORY operand: the read
                // pulls in neighbouring bytes and the write-back clobbers them. The same
                // bug in LOOPI desynchronised the ND linker's NRF record scanner and made
                // it reject every object file. See nd500x
                // docs/HANDOFF_LOOPI_INDEX_DATATYPE.md and
                // docs/HANDOFF_LOOP_LOOPD_DATATYPE_AND_ZEROFILL.md.
                //
                byte indexWidth = (byte)FetchedInstruction.GetDataWidth(dataType);
                ulong index = ReadOperandValue(fi.Operands[0], dataType, indexWidth);
                ulong limit = ReadOperandValue(fi.Operands[1], dataType, FetchedInstruction.GetDataWidth(dataType));

                // ABORT if reading the index or limit page-faulted (see LOOPI / InstructionAborted).
                if (cpu.InstructionAborted)
                    return;

                index--;

                WriteOperandValue(fi.Operands[0], index, dataType, indexWidth);

                // Integer LOOPD DOES modify Z/S: the microcode LOOPDB @000615 / LOOPDH @000621 run
                // ST,SAVA on the decremented index (TYP,DR width), so Z = (index == 0 at the datatype
                // width) and S = the index's sign bit at that width. The earlier "integer LOOPD does NOT
                // modify status flags" (from the C reference) is wrong - the microword saves them.
                // Adjudicated microword-right (real microcode authority, same pattern as
                // SLOCA/CHAIN/F-COMP/PUTBF). [LOOPD Z/S flags 2026-07-27]
                SetStatusZS(index, dataType);

                switch (dataType)
                {
                    case DataType.BY:
                        shouldLoop = ((sbyte)index >= (sbyte)limit);
                        break;
                    case DataType.H:
                        shouldLoop = ((short)index >= (short)limit);
                        break;
                    default: // DataType.W
                        shouldLoop = ((int)index >= (int)limit);
                        break;
                }
            }

            if (shouldLoop)
            {
                DecodedOperand dispOperand = fi.Operands[2];
                byte dispWidth = isHalfwordDisp ? (byte)2 : (byte)1;
                long displacement = (long)ReadOperandValue(dispOperand, DataType.H, dispWidth);
                displacement = isHalfwordDisp ? (short)(ushort)displacement : (sbyte)(byte)displacement;

                // ABORT if the displacement read page-faulted (see LOOPI / InstructionAborted).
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
