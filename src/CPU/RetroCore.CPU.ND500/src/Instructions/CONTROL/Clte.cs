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
        /// CLTE - Clear bit in trap enable register
        ///
        /// Format: CLTE &lt;bit no/r/BY&gt;
        ///
        /// Assembly:
        ///   CLTE (clear bit in own trap enable register) Hex 0xFD3A
        ///
        /// Operation: Clear bit &lt;bit no&gt; in own trap enable register
        ///
        /// Description:
        ///   The specified bit in the Own Trap Enable register is cleared. An ignorable
        ///   trap condition will be ignored and no trap handler invoked unless the
        ///   corresponding MTE bit is set. A non-ignorable trap condition will be
        ///   propagated to the mother domain.
        ///
        ///   The &lt;bit no&gt; operand is compared with a modify mask (TEMM) found in the
        ///   domain description table. If a bit in this mask is set, the corresponding
        ///   bit in the local trap-enable register is modifiable. An attempt to modify
        ///   a non-modifiable bit will cause an illegal operand value trap condition.
        ///
        /// Trap conditions: Addressing traps, Illegal operand value (IOV)
        ///
        /// Data status bits: Unaffected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.6
        /// </summary>
        void Clte()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: CLTE expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read bit number operand: a byte (16.5, 16.6), so of a register only bits 0-7
            uint bitNumber = (uint)ReadOperandValue(fi.Operands[0], DataType.BY, 1);

            // Validate bit number range (0-63 for 64-bit trap enable register)
            if (bitNumber > 63)
            {
                // DEBUG: Logger.Log($"ND-500: CLTE at PC={regs.PC:X8}: Bit number {bitNumber} out of range (must be 0-63)", Logger.LogLevel.Machine);
                // Operand value out of legal range is IOV (bit 16), not IVO (bit 11).
                // ND-05.009.4 6.5.3.1 names the bit-field/call family as its example.
                cpu.TrapIllegalOperandValue(regs.PC, $"CLTE bit number {bitNumber} out of range");
                return;
            }

            // TEMM gating. ND-05.009.4 16.6 (CLTE): "The <bit no> operand is compared with a
            // modify mask (TEMM) found in the domain description table. If a bit in this mask is
            // set, the corresponding bit in the local trap enable register is modifiable. An
            // attempt to modify a non-modifiable bit will cause an illegal operand value trap
            // condition." (6.5.6 says such a change "will be ignored"; the instruction pages are
            // followed here, as nd500x does.) The register is left unchanged.
            // A bit that is clear already is no change, so no trap: the microprogram compares the old register with the
            // new one and then looks at the mask (ND-500 012533B and 012534B, ND-5000 012141B to 012144B).
            cpu.TakeTrapEnableMaskFromDIT();
            uint temmHalf = bitNumber < 32 ? regs.TEMM1 : regs.TEMM2;
            uint bit = 1U << (int)(bitNumber & 31);
            bool isSet = ((bitNumber < 32 ? cpu.OwnTrapEnables1 : cpu.OwnTrapEnables2) & bit) != 0;
            if (isSet && (temmHalf & bit) == 0)
            {
                cpu.TrapIllegalOperandValue(regs.PC, $"CLTE bit {bitNumber} not modifiable (TEMM)");
                return;
            }

            // Clear bit in Own Trap Enable register (OTE1 for bits 0-31, OTE2 for bits 32-63)
            if (bitNumber < 32)
            {
                cpu.OwnTrapEnables1 &= ~(1U << (int)bitNumber);
            }
            else
            {
                cpu.OwnTrapEnables2 &= ~(1U << (int)(bitNumber - 32));
            }

            // DEBUG: Logger.Log($"ND-500: CLTE disabled trap bit {bitNumber} (OTE=0x{regs.OTE2:X8}{regs.OTE1:X8}) at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // BPT, DR, STO and STU that are enabled now go off in the status, so that an old one does not trap (as OTE:=, see Ote1Set.cs).
            regs.ST.ST1 &= ~(regs.OTE1 & 0x1A100000u);

            // Data status bits are unaffected for this instruction
        }
    }
}
