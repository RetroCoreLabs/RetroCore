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
        /// WPHS - Write to physical segment
        ///
        /// Format: WPHS &lt;logical address/r/W&gt;, &lt;physical segment/r/W&gt;, &lt;number of bytes/r/W&gt;
        ///
        /// Assembly:
        ///   WPHS (write to physical segment)         Hex 0xFFF4
        ///
        /// Operation: Copy number of bytes from logical address on the domain to logical address on physical segment.
        ///
        /// Description:
        ///   Privileged instruction that copies a specified number of bytes from
        ///   a logical address on the current domain to a logical address on a
        ///   physical segment. This is used for direct memory access operations
        ///   and system-level memory management. The parameters specify the source
        ///   logical address, destination physical segment, and number of bytes to copy.
        ///
        /// Trap conditions: Addressing traps, Illegal instruction code (IIC)
        ///
        /// Data status bits: Status bits set according to operation result
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.32
        /// </summary>
        /// <remarks>
        /// WPHS is RPHS with the direction reversed. ND-05.009.4 section 16.32:
        /// <code>
        ///   while I1 &gt; 0 do
        ///     S(&lt;domain number&gt;.I2) -&gt; D(I4.I3)
        ///     I3 + 1 -&gt; I3
        ///     I2 + 1 -&gt; I2
        ///     I1 - 1 -&gt; I1
        ///   enddo
        /// </code>
        /// I1 = byte count, I2 = logical address on the domain (SOURCE here), I3 = address on
        /// the physical segment (DESTINATION here), I4 = physical segment number, operand =
        /// domain number. Same page-boundary stop and same Z rule as RPHS - see Rphs.cs for the
        /// full quotation and for the record of what the previous implementation got wrong.
        /// CORRECTED 2026-08-03 alongside RPHS.
        /// </remarks>
        void Wphs()
        {
            var fi = regs.fetchedInstruction;

            // ONE operand: the source DOMAIN number. The old code demanded three.
            if (fi.OperandCount != 1)
            {
                cpu.TrapIllegalInstruction(regs.PC, $"WPHS expects 1 operand (domain number), got {fi.OperandCount}");
                return;
            }

            // Check privileged mode - WPHS requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "WPHS requires privileged mode");
                return;
            }

            uint sourceDomain = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            if (cpu.InstructionAborted) return;

            uint byteCount = regs.I1;       // I1 - bytes remaining
            uint sourceAddress = regs.I2;   // I2 - logical address on the domain
            uint destOffset = regs.I3;      // I3 - address on the physical segment
            uint physicalSegment = regs.I4; // I4 - physical segment number

            // KNOWN GAP: the source domain operand is not honoured when it differs from CED -
            // see the matching note in Rphs.cs.
            if (sourceDomain != regs.CED && Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] WPHS: source domain {sourceDomain} != CED {regs.CED} - "
                    + "reading from CED (cross-domain WPHS is not modelled)", Logger.LogLevel.CPU);
            }

            // Stop at a page boundary on the PHYSICAL SEGMENT - the destination here.
            uint moved = 0;
            while (byteCount > 0)
            {
                if (moved > 0 && (destOffset & PHYSICAL_SEGMENT_PAGE_MASK) == 0)
                {
                    break;
                }

                byte value = (byte)ReadMemoryValue(sourceAddress, 1);
                if (cpu.InstructionAborted) break;

                uint destPhysical = cpu.TranslatePhysicalSegmentAddress(physicalSegment, destOffset, isWrite: true);
                if (cpu.InstructionAborted) break;

                cpu.WritePhysicalByteForMonitor(destPhysical, value);

                destOffset++;
                sourceAddress++;
                byteCount--;
                moved++;
            }

            regs.I1 = byteCount;
            regs.I2 = sourceAddress;
            regs.I3 = destOffset;

            // Z reflects COMPLETION, not success.
            // Status is ST,SAVA on I1 (WPHS_1 @010603): Z when no bytes are left and S
            // from I1, with C and O reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.Z = (byteCount == 0);

            // DEBUG: Logger.Log($"ND-500: WPHS moved {moved} bytes from domain {sourceDomain}:0x{regs.I2:X8} to physical segment {physicalSegment}:0x{regs.I3:X8}, {byteCount} left", Logger.LogLevel.Machine);
        }
    }
}
