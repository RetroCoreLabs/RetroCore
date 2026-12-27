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
        /// PHYLADR - Get physical address
        ///
        /// Format: tn PHYLADR &lt;operand/aa/W&gt;
        ///
        /// Assembly:
        ///   tn PHYLADR (get physical address)        Hex 0xFFF0+(n-1)
        ///
        /// Operation: tr(addr(&lt;operand&gt;)) -&gt; In
        ///
        /// Description:
        ///   The physical address corresponding to the logical address of the
        ///   operand is loaded into the specified integer register. This instruction
        ///   performs address translation from logical to physical address space.
        ///   This is an '87 extension instruction for advanced memory management.
        ///
        /// Trap conditions: Addressing traps
        ///
        /// Data status bits: None affected
        ///
        /// Reference: ND-500 Reference Manual, Chapter 16.37
        /// </summary>
        void Phyladr()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: PHYLADR expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // A register or a constant has no address, so PHLADR_1 @004561 sends it to
            // ILL_OP_SPEC: an illegal operand specifier (IOS).
            AddressingMode mode = fi.Operands[0].Mode;
            if (mode == AddressingMode.REGISTER || mode == AddressingMode.CONSTANT
                || mode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC, "PHYLADR operand has no address");
                return;
            }

            // Get logical (virtual) address of operand
            uint logicalAddress = fi.Operands[0].EffectiveAddress;

            // Translate virtual to physical address using MMU
            // Use existing TranslateVirtualAddress from CpuND500.MMU.cs
            uint physicalAddress = cpu.TranslateVirtualAddress(logicalAddress, isWrite: false, isInstruction: false);

            // Load physical address into target register
            WriteIntegerRegister(fi.TargetRegister, physicalAddress);

            // Status is ST,SAVA over the physical address: Z and S from it, C and O reset
            // (manual 6.5.1). Only Z was written before.
            SetStatusZS(physicalAddress, DataType.W);

            // DEBUG: Logger.Log($"ND-500: PHYLADR instruction at PC={regs.PC:X8} - Virtual: 0x{logicalAddress:X8} -> Physical: 0x{physicalAddress:X8} -> I{fi.TargetRegister}", Logger.LogLevel.Machine);
        }
    }
}
