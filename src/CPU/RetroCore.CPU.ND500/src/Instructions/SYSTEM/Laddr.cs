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
        /// LADDR - Load address
        ///
        /// Format: tn LADDR &lt;operand/aa/t&gt;
        ///
        /// Assembly:
        ///   BIn LADDR (bit load address)          Hex 0xFE20+(n-1)
        ///   BYn LADDR (byte load address)         Hex 0xFE24+(n-1)
        ///   Hn  LADDR (halfword load address)     Hex 0xFE28+(n-1)
        ///   Wn  LADDR (word load address)         Hex 0xFD3C+(n-1)
        ///   Fn  LADDR (float load address)        Hex 0xFD3C+(n-1)
        ///   Dn  LADDR (double float load address) Hex 0xFE2C+(n-1)
        ///
        /// Operation: addr(&lt;operand&gt;) -&gt; Rn
        ///
        /// Description:
        ///   The address of the operand is loaded into the specified register.
        ///   Registers and constants have no address in memory and are illegal
        ///   as operands. Formats other than Wn are used to give the correct
        ///   scaling factor if &lt;operand&gt; is indexed. Fn is equivalent to Wn,
        ///   but may improve readability.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: address = 0 -&gt; Z
        ///
        /// Reference: ND-500 Reference Manual, Chapter 15.4
        /// </summary>
        void Laddr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: LADDR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Get operand address
            uint operandAddress = fi.Operands[0].EffectiveAddress;

            // Load calculated address into target register
            WriteIntegerRegister(fi.TargetRegister, operandAddress);

            // Data-status from the RESOLVED ADDRESS via the microcode ST,SAVA. ADJUDICATED against
            // the real B30 microcode: LADDRN @000762 "ALU,A A,DAC,EAO B,X1 D,ALU,REG37 ST,SAVA"
            // passes the effective address through the ALU and latches ALL FOUR data-status bits, so
            // S = address bit31 (NOT a forced 0). The manual prose lists only "address==0 -> Z"; the
            // executed microcode also sets S from the address sign. C and O are 0 (ALU,A has no carry
            // or overflow). Golden blind spot: every corpus address is B(8192)+small, so S was never
            // exercised - a high address (bit31 set) resolves to S=1.
            regs.ST.Z = (operandAddress == 0);
            regs.ST.S = (operandAddress & 0x80000000) != 0;
            regs.ST.C = false;
            regs.ST.O = false;

            // DEBUG: Logger.Log($"ND-500: LADDR instruction implemented at PC={regs.PC:X8} (address: 0x{operandAddress:X8} -> R{fi.TargetRegister})", Logger.LogLevel.Machine);
        }
    }
}
