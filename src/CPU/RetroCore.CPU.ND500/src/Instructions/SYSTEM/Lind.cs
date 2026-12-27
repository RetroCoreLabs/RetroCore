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
        /// LIND - Load index
        ///
        /// Format: tn LIND &lt;index/r/t&gt;, &lt;lower/r/t&gt;, &lt;upper/r/t&gt;
        ///
        /// Assembly:
        ///   BYn LIND (byte load index)                 Hex 0xFDC0+(n-1)
        ///   Hn  LIND (halfword load index)             Hex 0xFD10+(n-1)
        ///   Wn  LIND (word load index)                 Hex 0xAC+(n-1)
        ///   Fn  LIND (floating load index)             Hex 0xFFC8+(n-1)
        ///   Dn  LIND (double floating load index)      Hex 0xFFCC+(n-1)
        ///
        /// Operation:
        ///   &lt;index&gt; -&gt; Rn
        ///   if &lt;index&gt; &lt; &lt;lower&gt; or &lt;index&gt; &gt; &lt;upper&gt; then
        ///     1 -&gt; K
        ///     1 -&gt; IX
        ///   else
        ///     0 -&gt; K
        ///     0 -&gt; IX
        ///   endif
        ///
        /// Description:
        ///   The &lt;index&gt; operand is loaded into the specified register and checked
        ///   to ensure it is within the bounds defined by &lt;lower&gt; and &lt;upper&gt; operands.
        ///   If the index is out of bounds, the K flag and IX (Illegal Index) status
        ///   bit are set. This instruction is used for array bounds checking.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits:
        ///   index out of bounds -&gt; K=1, IX=1
        ///   index in bounds -&gt; K=0, IX=0
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.8
        /// </summary>
        void Lind()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 3)
            {
                // DEBUG: Logger.Log($"ND-500: LIND expects 3 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands
            ulong index = ReadOperandValue(fi.Operands[0], fi.DataType, fi.DataWidth);
            ulong lower = ReadOperandValue(fi.Operands[1], fi.DataType, fi.DataWidth);
            ulong upper = ReadOperandValue(fi.Operands[2], fi.DataType, fi.DataWidth);

            // Load index into target register
            WriteIntegerRegister(fi.TargetRegister, (uint)index);

            // Check if index is within bounds (lower <= index <= upper)
            bool outOfBounds = SignExtendByDataType(index, fi.DataType) < SignExtendByDataType(lower, fi.DataType)
                || SignExtendByDataType(index, fi.DataType) > SignExtendByDataType(upper, fi.DataType);

            // Set status bits based on bounds check
            regs.ST.K = outOfBounds;
            regs.ST.IX = outOfBounds;

            // Data status bits per ND-500 Reference Manual, Chapter 15.8 ("LIND"):
            //   <index> = 0        -> Z
            //   <index>.signbit    -> S
            // The bounds check drives K/IX; the LOADED index value ALSO drives the
            // arithmetic Z and S flags exactly like a plain typed load. This was
            // previously omitted, which made LIND the single largest diverging family
            // (~648 vectors) against the microword CpuND5000UC - whose real B30 microcode
            // (MICRO-5800-B30 @001576 "LIND ... ST,SAVA") faithfully latches Z/S here.
            // Verified with the ND-500 Reference Manual §15.8 "Data status bits" block
            // AND the microword oracle (index=0 -> Z=1, index=-1 -> S=1).
            // Z is taken on the datatype-width value (byte/half masked); S is the
            // sign bit at the datatype's sign position (see IsNegativeResult).
            bool indexIsZero = (fi.DataType == DataType.D)
                ? (index == 0)
                : (MaskToDataType((uint)index, fi.DataType) == 0);
            // C and O are named by neither instruction, so they are reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.Z = indexIsZero;
            regs.ST.S = IsNegativeResult(index, fi.DataType);

            // DEBUG: Logger.Log($"ND-500: LIND instruction implemented at PC={regs.PC:X8} (index: {index} -> R{fi.TargetRegister}, bounds: [{lower}, {upper}], outOfBounds: {outOfBounds})", Logger.LogLevel.Machine);
        }
    }
}
