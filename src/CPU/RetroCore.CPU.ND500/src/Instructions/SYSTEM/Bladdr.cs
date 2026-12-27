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
        /// BLADDR - Load address into base register
        ///
        /// Format: t BLADDR &lt;operand/aa/t&gt;
        ///
        /// Assembly:
        ///   BI BLADDR (bit load address to B)        Hex 0xFCB3
        ///   BY BLADDR (byte load address to B)       Hex 0xFCBC
        ///   H  BLADDR (halfword load address to B)    Hex 0xFD37
        ///   W  BLADDR (word load address to B)       Hex 0xFD63
        ///   F  BLADDR (float load address to B)      Hex 0xFD63
        ///   D  BLADDR (double float load address to B) Hex 0xFD38
        ///
        /// Operation: addr(&lt;operand&gt;) -&gt; B
        ///
        /// Description:
        ///   The address of the operand is loaded into the base register.
        ///   Registers and constants have no address in memory and are illegal
        ///   as operands. The base register B is used for base-relative addressing
        ///   and provides a base address for memory access operations.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: address = 0 -&gt; Z
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.6
        /// </summary>
        void Bladdr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: BLADDR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Get operand address
            // A register has no memory address, so BLADDR cannot take one: that is an
            // illegal operand specifier. It was reading the field, which is zero.
            if (fi.Operands[0].Mode == AddressingMode.REGISTER)
            {
                cpu.TrapIllegalOperand(regs.PC, "BLADDR cannot take the address of a register");
                return;
            }

            uint operandAddress = fi.Operands[0].EffectiveAddress;

            // Load calculated address into base register B
            regs.B = operandAddress;

            // Data-status from the RESOLVED ADDRESS via the microcode ST,SAVA. ADJUDICATED against
            // the real B30 microcode: BLADDR @000772 "ALU,A A,DAC,EAO B,X1 D,DAC,REG04 ST,SAVA"
            // passes the effective address through the ALU and latches ALL FOUR data-status bits, so
            // S = address bit31 (NOT a forced 0). The manual prose lists only "address==0 -> Z". C,O =
            // 0. Aligned with LADDR/RLADDR; every corpus address is B(8192)+small so S is 0 there.
            regs.ST.Z = (operandAddress == 0);
            regs.ST.S = (operandAddress & 0x80000000) != 0;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: BLADDR instruction implemented at PC={regs.PC:X8} (address: 0x{operandAddress:X8} -> B)", Logger.LogLevel.Machine);
        }
    }
}
