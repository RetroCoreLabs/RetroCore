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
        /// RLADDR - Load address into record register
        ///
        /// Format: t RLADDR &lt;operand/aa/t&gt;
        ///
        /// Assembly:
        ///   BI RLADDR (bit load address to R)        Hex 0xFC55
        ///   BY RLADDR (byte load address to R)       Hex 0xFC5A
        ///   H  RLADDR (halfword load address to R)   Hex 0xFCB1
        ///   W  RLADDR (word load address to R)       Hex 0xBE
        ///   F  RLADDR (float load address to R)      Hex 0xBE
        ///   D  RLADDR (double float load address to R) Hex 0xFCB2
        ///
        /// Operation: addr(&lt;operand&gt;) -&gt; R
        ///
        /// Description:
        ///   The address of the operand is loaded into the record register.
        ///   Registers and constants have no address in memory and are illegal
        ///   as operands. The record register R is used for indirect addressing
        ///   and record manipulation operations.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: address = 0 -&gt; Z
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.5
        /// </summary>
        void Rladdr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: RLADDR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Get operand address
            // A register has no memory address, so RLADDR cannot take one: an illegal
            // operand specifier. It was reading the field, which is zero.
            if (fi.Operands[0].Mode == AddressingMode.REGISTER)
            {
                cpu.TrapIllegalOperand(regs.PC, "RLADDR cannot take the address of a register");
                return;
            }

            uint operandAddress = fi.Operands[0].EffectiveAddress;

            // Load calculated address into record register R
            regs.R = operandAddress;

            // Data-status from the RESOLVED ADDRESS via the microcode ST,SAVA. ADJUDICATED against
            // the real B30 microcode: RLADDR @000767 "ALU,XOR A,SPEC,DACR B,SC14 D,DAC,LDRES ST,SAVA"
            // latches the four data-status bits from the resolved-address ALU result, so S = address
            // bit31 (NOT a forced 0). The manual prose lists only "address==0 -> Z". C,O = 0. Aligned
            // with LADDR/BLADDR; every corpus address is B(8192)+small so S is 0 there.
            regs.ST.Z = (operandAddress == 0);
            regs.ST.S = (operandAddress & 0x80000000) != 0;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: RLADDR instruction implemented at PC={regs.PC:X8} (address: 0x{operandAddress:X8} -> R)", Logger.LogLevel.Machine);
        }
    }
}
