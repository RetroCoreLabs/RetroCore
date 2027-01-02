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
        /// LOOP - Loop general
        ///
        /// Format: LOOP &lt;index/rw/t&gt;, &lt;step/r/t&gt;, &lt;limit/r/t&gt;, &lt;&lt;displacement&gt;&gt;
        ///
        /// Assembly:
        ///   BY LOOP:B (byte loop general step, byte displacement)       Hex 0xFD2D
        ///   BY LOOP:H (byte loop general step, halfword displacement)   Hex 0xFD32
        ///   H  LOOP:B (halfword loop general step, byte displacement)   Hex 0xFD2E
        ///   H  LOOP:H (halfword loop general step, halfword displacement) Hex 0xFD33
        ///   W  LOOP:B (word loop general step, byte displacement)       Hex 0xFD2F
        ///   W  LOOP:H (word loop general step, halfword displacement)   Hex 0xFD34
        ///   F  LOOP:B (float loop general step, byte displacement)      Hex 0xFD30
        ///   F  LOOP:H (float loop general step, halfword displacement)  Hex 0xFD35
        ///   D  LOOP:B (double float loop general step, byte displacement) Hex 0xFD31
        ///   D  LOOP:H (double float loop general step, halfword displacement) Hex 0xFD36
        ///
        /// Operation:
        ///   &lt;index&gt; + &lt;step&gt; -&gt; &lt;index&gt;
        ///   if &lt;index&gt; &lt;= &lt;limit&gt; then P + &lt;&lt;displacement&gt;&gt; -&gt; P
        ///
        /// Description:
        ///   A general loop instruction that increments the index by the step value
        ///   and jumps back if the index is less than or equal to the limit.
        ///   The loop continues until the index exceeds the limit. This provides
        ///   a flexible loop mechanism with configurable step sizes.
        ///
        /// Trap conditions: Addressing traps, Illegal operand value (step=0)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 13.6
        /// </summary>
        void Loop()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 4)
            {
                // DEBUG: Logger.Log($"ND-500: LOOP expects 4 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // fi.DataType is now reliable (the nd500-opcodes exporter numbers LOOP variants
            // displacement-major since 2026-07-27, so (variantNumber % dataTypeCount) decodes the
            // counter type correctly). This switch is KEPT because LOOP maps the FLOAT variant's
            // dataType to W (with isFloatType set) - a deliberate operand-handling choice that
            // fi.DataType (which returns F) does not encode - and because the displacement width is
            // opcode-derived (a separate axis). Mirror the C reference (Loop.c).
            //
            // LOOP opcodes:
            //   :B variants (byte displacement):     0xFD2D=BY, 0xFD2E=H, 0xFD2F=W, 0xFD30=F, 0xFD31=D
            //   :H variants (halfword displacement):  0xFD32=BY, 0xFD33=H, 0xFD34=W, 0xFD35=F, 0xFD36=D
            byte opcodeLow = (byte)(fi.OpCode & 0xFF);
            bool isHalfwordDisp = (opcodeLow >= 0x32);

            DataType dataType;
            bool isFloatType;
            if (isHalfwordDisp)
            {
                switch (opcodeLow)
                {
                    case 0x32: dataType = DataType.BY; isFloatType = false; break;
                    case 0x33: dataType = DataType.H; isFloatType = false; break;
                    case 0x34: dataType = DataType.W; isFloatType = false; break;
                    case 0x35: dataType = DataType.W; isFloatType = true; break;  // F
                    case 0x36: dataType = DataType.D; isFloatType = true; break;  // D
                    default: dataType = DataType.W; isFloatType = false; break;
                }
            }
            else
            {
                switch (opcodeLow)
                {
                    case 0x2D: dataType = DataType.BY; isFloatType = false; break;
                    case 0x2E: dataType = DataType.H; isFloatType = false; break;
                    case 0x2F: dataType = DataType.W; isFloatType = false; break;
                    case 0x30: dataType = DataType.W; isFloatType = true; break;  // F
                    case 0x31: dataType = DataType.D; isFloatType = true; break;  // D
                    default: dataType = DataType.W; isFloatType = false; break;
                }
            }

            // Read the displacement's raw bytes at the width dictated by the opcode variant
            // (not by the instruction data type), and sign-extend accordingly. Mirrors the
            // C reference's direct read of disp_op->data[] (the decoder's own data_len for
            // this operand cannot be trusted either -- see the byte-width fix note below).
            DecodedOperand dispOperand = fi.Operands[3];
            byte dispWidth = isHalfwordDisp ? (byte)2 : (byte)1;
            long displacement = (long)ReadOperandValue(dispOperand, DataType.H, dispWidth);
            if (dispWidth == 1)
            {
                displacement = (sbyte)(byte)displacement;
            }
            else
            {
                displacement = (short)(ushort)displacement;
            }

            bool shouldLoop;

            if (isFloatType)
            {
                bool isDouble = (dataType == DataType.D);

                // Index is always read/written as a float/double register or memory
                // operand (never a constant -- it is the read-write destination).
                double fpIndex = ReadOperandAsIeeeFloat(fi.Operands[0], isDouble);

                // Step and limit may be integer constants even in the F/D variants;
                // an integer constant is converted from its plain integer value, not
                // reinterpreted as float bits.
                double fpStep = ReadOperandAsIeeeFloatOrIntConstant(fi.Operands[1], isDouble);
                double fpLimit = ReadOperandAsIeeeFloatOrIntConstant(fi.Operands[2], isDouble);

                if (cpu.InstructionAborted)
                    return;

                if (fpStep == 0)
                {
                    LoopStepIsZero(ReadOperandValue(fi.Operands[0], isDouble ? DataType.D : DataType.F, (byte)(isDouble ? 8 : 4)), isDouble ? DataType.D : DataType.F);
                    return;
                }

                double fpNewIndex = fpIndex + fpStep;

                ulong nativeBits = WriteOperandAsIeeeFloat(fi.Operands[0], fpNewIndex, isDouble);

                // 13.6: "modified index = 0 -> Z, modified index.signbit -> S", as in LOOPI and LOOPD.
                SetStatusZS(nativeBits, isDouble ? DataType.D : DataType.F);

                double diff = fpNewIndex - fpLimit;
                bool exitLoop = (fpStep > 0 && diff > 0) || (fpStep < 0 && diff < 0);
                shouldLoop = !exitLoop;
            }
            else
            {
                // Integer variants: <index> is read AND written at the instruction's own
                // data type, like <step> and <limit>.
                //
                // ND-05.009.4 section 13.6: "The <index>, <step> and <limit> operands are
                // of the same data type, which may be BY, H, W, F or D." Confirmed in the
                // ND-5800-B30 microcode (ND/5000/Decode/MICRO-5800-B30.LIST), where
                // the LOOP family runs under TYP,DR = "data type controlled by ICA"
                // (MICROCODE-FIELDS.md bits 100-98). The hardware never widens the index.
                //
                // NOTE: an earlier revision forced DataType.W here, believing that writing
                // a BY index back through the data-type path was "the wrong (integer)
                // register width path" because it stored only 1 byte. That is not a bug --
                // it is the architecture. ND-05.009.4 line 2718: "When using the integer
                // registers for BIt, BYte and Halfword, the unused upper part of the
                // register is always zero-filled rather than sign-extended when data is
                // loaded to the register." WriteRegisterValue already implements exactly
                // that masking, so the data-type path is the correct one.
                //
                // Forcing WORD is actively harmful when <index> is a MEMORY operand: the
                // read pulls in neighbouring bytes and the write-back clobbers them. That
                // is what broke LOOPI and, through it, the ND linker's NRF record scanner.
                // See nd500x docs/HANDOFF_LOOPI_INDEX_DATATYPE.md.
                long index = (long)ReadOperandValue(fi.Operands[0], dataType, FetchedInstruction.GetDataWidth(dataType));
                long step = (long)ReadOperandValue(fi.Operands[1], dataType, FetchedInstruction.GetDataWidth(dataType));
                long limit = (long)ReadOperandValue(fi.Operands[2], dataType, FetchedInstruction.GetDataWidth(dataType));

                // ABORT if reading index/step/limit page-faulted: do not write back a garbage
                // index or branch. LOOP re-executes after pagein. See InstructionAborted.
                if (cpu.InstructionAborted)
                    return;

                // ReadOperandValue's byte-width (BY) case does not sign-extend beyond the
                // byte itself (SignExtendConstant's BY branch truncates to (byte)) -- it
                // only guarantees correctness for register-width BY *storage*. LOOP's step
                // must be added as a full-width signed value (e.g. BY LOOP step $4294967295
                // == byte 0xFF == -1, which must add as -1, not zero-extend to +255).
                // Sign-extend from the instruction's own data type here before the add,
                // matching the C reference's explicit int8_t/int16_t/int32_t step cast.
                switch (dataType)
                {
                    case DataType.BY: step = (sbyte)step; break;
                    case DataType.H: step = (short)step; break;
                    default: step = (int)step; break;
                }

                // step == 0 -> Illegal Operand VALUE (IOV) trap, per manual 13.6.
                // (Was TrapIllegalOperand = IOS, the wrong trap vector.)
                if (step == 0)
                {
                    LoopStepIsZero((ulong)index, dataType);
                    return;
                }

                long newIndex = index + step;

                WriteOperandValue(fi.Operands[0], (ulong)newIndex, dataType, FetchedInstruction.GetDataWidth(dataType));

                // 13.6: "modified index = 0 -> Z, modified index.signbit -> S", as in LOOPI and LOOPD.
                SetStatusZS((ulong)newIndex, dataType);

                // Signed comparison based on the opcode-derived data type.
                bool exitLoop;
                switch (dataType)
                {
                    case DataType.BY:
                    {
                        sbyte sStep = (sbyte)step;
                        sbyte sNew = (sbyte)newIndex;
                        sbyte sLimit = (sbyte)limit;
                        exitLoop = (sStep > 0 && sNew > sLimit) || (sStep < 0 && sNew < sLimit);
                        break;
                    }
                    case DataType.H:
                    {
                        short sStep = (short)step;
                        short sNew = (short)newIndex;
                        short sLimit = (short)limit;
                        exitLoop = (sStep > 0 && sNew > sLimit) || (sStep < 0 && sNew < sLimit);
                        break;
                    }
                    default: // DataType.W
                    {
                        int sStep = (int)step;
                        int sNew = (int)newIndex;
                        int sLimit = (int)limit;
                        exitLoop = (sStep > 0 && sNew > sLimit) || (sStep < 0 && sNew < sLimit);
                        break;
                    }
                }

                shouldLoop = !exitLoop;
            }

            if (shouldLoop)
            {
                // ABORT if a fault was raised while evaluating the operands above: do not overwrite
                // PC (possibly the installed handler PC) with the branch target. See InstructionAborted.
                if (cpu.InstructionAborted)
                    return;

                // Continue loop - jump back (relative to instruction START address)
                regs.PC = (uint)(fi.StartAddress + displacement);
                cpu.NoteJump();

                // Per ND-500 Reference Manual Section 13.6:
                // - Data status bits: Z and S follow the modified index, set above
                // - BT trap only occurs on target address protection violation (handled by addressing traps)
                // - No BT flag is set on normal branch execution
            }
            // else: fall through to next instruction (PC advance handled by the fetch/execute pipeline)
        }

        /// <summary>
        /// LOOP with the step 0: an illegal operand value. The index stays as it was and the next instruction follows.
        /// </summary>
        /// <remarks>
        /// The ND-500 takes Z and S from the index (002330B-002333B, 002335B-002340B), as the manual says in 13.6. In the ND-5000
        /// both are off: 000637B and 000643B save the status of a zero, but LOOP_IOV saves it again, from the constant 1 (003676B, 003703B).
        /// </remarks>
        /// <param name="index">
        /// The index, by its bits.
        /// </param>
        /// <param name="dataType">
        /// The data type of the instruction.
        /// </param>
        private void LoopStepIsZero(ulong index, DataType dataType)
        {
            // A constant index is an illegal operand specifier. On the ND-500 IOV is noted first, and the handler finds its bit on; the ND-5000
            // refuses the constant first. (Norsk Data's test program, TRAP-N-4 case 37, has both machines.)
            DecodedOperand indexOperand = regs.fetchedInstruction.Operands[0];
            if (indexOperand.IsConstant && cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                regs.ST.IOV = true;
            }

            if (DestinationRefused(indexOperand))
            {
                return;
            }

            if (cpu.Generation == Servicer.Nd500Generation.ND500)
            {
                SetStatusZS(index, dataType);
            }
            else
            {
                SetStatusZS(1, DataType.W);
            }
            cpu.RaiseTrap(CpuND500.TrapCondition.IOV, regs.PC, 0, "LOOP step cannot be zero");
        }
    }
}
