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
        /// Byte offset mask within one ND-500 page. An address is ON a page boundary when
        /// (address &amp; this) == 0. Pages are 2048 bytes (PGSHIFT = 11), matching
        /// PAGE_OFFSET_MASK in CpuND500.MMU.cs - which is private to CpuND500, hence the
        /// declaration here. Used by RPHS and WPHS, which both stop at a page boundary on the
        /// physical segment (ND-05.009.4 sections 16.31 and 16.32).
        /// </summary>
        private const uint PHYSICAL_SEGMENT_PAGE_MASK = 0x7FF;

        /// <summary>
        /// RPHS - Read from physical segment
        ///
        /// Format: RPHS &lt;domain number/r/W&gt;      -- ONE operand
        ///
        /// Assembly:
        ///   RPHS (read from physical segment)         Hex 0xFFF5   Octal 177765B
        ///
        /// Operation (ND-05.009.4 section 16.31, verbatim):
        /// <code>
        ///   while I1 &gt; 0 do
        ///     S([I4,I3) -&gt; D(&lt;domain number&gt;.I2)
        ///     I3 + 1 -&gt; I3
        ///     I2 + 1 -&gt; I2
        ///     I1 - 1 -&gt; I1
        ///   enddo
        /// </code>
        ///
        /// Description:
        ///   Privileged. Copy bytes from a logical address on a PHYSICAL SEGMENT to a logical
        ///   address on a domain.
        ///
        ///   I1 : number of bytes to be moved.
        ///   I2 : logical address on the domain      (DESTINATION)
        ///   I3 : address on the physical segment    (SOURCE)
        ///   I4 : physical segment number            (SOURCE segment)
        ///   Operand : domain number.
        ///
        ///   "The copy operation is continued until the number of bytes left is equal to 0
        ///   (I1 = 0) or a page boundary is reached on the physical segment." So this is a
        ///   PARTIAL-MOVE instruction: it may stop early with I1/I2/I3 left mid-transfer, and
        ///   the caller loops until I1 reaches 0.
        ///
        ///   "The physical segment number is used together with the physical segment table
        ///   pointer to find the physical page number of the wanted data page or of the
        ///   corresponding index page." - i.e. the source address is translated by the PST
        ///   walk rooted at I4, NOT by the current domain's capability table.
        ///
        /// Trap conditions: Addressing traps, Illegal instruction code (IIC)
        ///
        /// Data status bits (section 16.31):
        ///   no bytes left = 0                    : 1 -&gt; Z
        ///   page boundary and no bytes left &lt; 0  : 0 -&gt; Z
        ///
        /// Reference: ND-500 Reference Manual ND-05.009.4, chapter 16.31
        ///
        /// CORRECTED 2026-08-03. The previous implementation was wrong in five ways at once and
        /// could never execute: it required THREE operands while the decoder (correctly) emits
        /// ONE, so the guard fired on every RPHS and the instruction silently did nothing. It
        /// also took the source from operand 0 instead of [I4,I3], ignored I3 and I4 entirely,
        /// never stopped at a page boundary, and set Z unconditionally.
        /// </summary>
        void Rphs()
        {
            var fi = regs.fetchedInstruction;

            // ONE operand: the destination DOMAIN number. The old code demanded three.
            if (fi.OperandCount != 1)
            {
                cpu.TrapIllegalInstruction(regs.PC, $"RPHS expects 1 operand (domain number), got {fi.OperandCount}");
                return;
            }

            // Check privileged mode - RPHS requires privileged access
            if (!regs.ST.PIA)
            {
                cpu.TrapIllegalInstruction(regs.PC, "RPHS requires privileged mode");
                return;
            }

            uint destDomain = (uint)ReadOperandValue(fi.Operands[0], DataType.W, 4);
            if (cpu.InstructionAborted) return;

            uint byteCount = regs.I1;      // I1 - bytes remaining
            uint destAddress = regs.I2;    // I2 - logical address on the domain
            uint sourceOffset = regs.I3;   // I3 - address on the physical segment
            uint physicalSegment = regs.I4; // I4 - physical segment number

            // KNOWN GAP: the destination domain operand is not honoured when it differs from
            // CED. WriteMemoryValue translates in the CURRENT domain, and the MMU has no
            // "translate in domain N" entry point yet (TranslateVirtualAddress reads regs.CED
            // internally, as does TryReadGuestCapability). Flagged rather than faked - inventing
            // a mapping here would be a hidden unknown. Every RPHS seen so far targets CED.
            if (destDomain != regs.CED && Logger.IsLogEnabled(Logger.LogLevel.CPU))
            {
                Logger.Log($"[ND-500] RPHS: destination domain {destDomain} != CED {regs.CED} - "
                    + "copying into CED (cross-domain RPHS is not modelled)", Logger.LogLevel.CPU);
            }

            // Copy until I1 runs out OR a page boundary is reached ON THE PHYSICAL SEGMENT.
            // The boundary is checked BEFORE each byte and only after at least one byte has
            // moved, so an I3 that already sits on a boundary still transfers its page.
            uint moved = 0;
            while (byteCount > 0)
            {
                if (moved > 0 && (sourceOffset & PHYSICAL_SEGMENT_PAGE_MASK) == 0)
                {
                    // Reached a page boundary on the physical segment - stop, bytes still left.
                    break;
                }

                uint sourcePhysical = cpu.TranslatePhysicalSegmentAddress(physicalSegment, sourceOffset, isWrite: false);
                if (cpu.InstructionAborted) break;

                byte value = cpu.ReadPhysicalByteForMonitor(sourcePhysical);
                WriteMemoryValue(destAddress, value, 1);
                if (cpu.InstructionAborted) break;

                sourceOffset++;
                destAddress++;
                byteCount--;
                moved++;
            }

            // The registers are updated in place - a partial move must leave the caller able to
            // resume, which is the whole point of the page-boundary stop.
            regs.I1 = byteCount;
            regs.I2 = destAddress;
            regs.I3 = sourceOffset;

            // Z reflects COMPLETION, not success: set only when every byte was moved.
            // Status is ST,SAVA on I1 (RPHS_1 @010676): Z when no bytes are left and S
            // from I1, with C and O reset (manual 6.5.1).
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.Z = (byteCount == 0);

            // DEBUG: Logger.Log($"ND-500: RPHS moved {moved} bytes from physical segment {physicalSegment}:0x{regs.I3:X8} to domain {destDomain}:0x{regs.I2:X8}, {byteCount} left", Logger.LogLevel.Machine);
        }
    }
}
