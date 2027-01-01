//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class Instructionset
    {
        /// <summary>
        /// TSET - Test and Set (Atomic Synchronization)
        /// 
        /// Format: BY TSET &lt;operand/BY&gt;
        /// 
        /// Assembly:
        ///   BY TSET &lt;operand&gt;  (test and set byte)  Hex 0xFD40-0xFDBB
        /// 
        /// Operation:
        ///   Read operand value (test)
        ///   Set status flags based on value
        ///   Write 0xFF (all bits set) to operand
        /// 
        /// Description:
        ///   Atomic test-and-set operation used for synchronization primitives
        ///   (mutexes, semaphores, locks). The instruction:
        ///   1. Reads the current value of the operand
        ///   2. Sets status flags based on the read value
        ///   3. Writes 0xFF to the operand location
        ///   
        ///   The operation is atomic, meaning no other processor or instruction
        ///   can access the memory location between the read and write phases.
        ///   
        ///   Typical usage:
        ///   - 0 (or 0x00) = lock available
        ///   - non-zero (or 0xFF) = lock taken
        ///   - Test Z flag after TSET to check if lock was acquired
        /// 
        /// Trap conditions:
        ///   - IOS (Illegal Operand Specifier) if operand is register or constant
        ///   - Addressing traps if memory access fails
        /// 
        /// Data status bits:
        ///   - Z=1 if operand was 0 (lock was available)
        ///   - Z=0 if operand was non-zero (lock was already taken)
        ///   - S is set if operand value has sign bit set
        /// 
        /// Reference: ND-500 Reference Manual, Chapter 6.5.3.2 (Synchronization)
        /// </summary>
        void Tset()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: TSET expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // TSET requires a MEMORY operand. Register and constant operands are illegal and
            // raise an Illegal-Operand-Specifier (IOS) trap - ND-500 Reference Manual §16.3:
            // "Register and constant operands are illegal, and will cause an illegal operand
            // specifier trap condition." The atomic read-modify-write only has meaning against
            // main memory (the bus-lock protects a memory cell, not a CPU register). [TSET IOS 2026-07-25]
            var op0 = fi.Operands[0];
            if (op0.Mode == AddressingMode.REGISTER
                || op0.Mode == AddressingMode.CONSTANT
                || op0.Mode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC, "TSET with register/constant operand (memory operand required)");
                return;
            }

            // The plain read comes first: it raises the read-access traps the instruction must
            // raise, and a faulting operand aborts the instruction with nothing stored.
            byte oldValue = (byte)ReadOperandValue(fi.Operands[0], DataType.BY, 1);
            if (cpu.InstructionAborted)
            {
                return;
            }

            // The store IS the test: one exchange, so no other CPU on the shared memory can
            // come between the read and the write (ND-05.009.4 section 16.3: "uninterruptible
            // by other processors"). The old value the status bits are set from is the one the
            // exchange returned, not the read above.
            if (op0.NeedsMemoryRead)
            {
                cpu.UseAlternativeDomain((op0.Prefix & OperandPrefix.ALT) != 0);
                bool stored = cpu.TestAndSetVirtualMemory8(op0.EffectiveAddress, out byte exchanged);
                cpu.UseAlternativeDomain(false);
                if (!stored)
                {
                    return;   // the store did not translate; nothing is stored, no status is set
                }
                oldValue = exchanged;
            }
            else
            {
                WriteOperandValue(fi.Operands[0], 0xFF, DataType.BY, 1);
            }

            // Set status flags based on old value
            // TSET names only Z and S, so C and O are reset:
            // manual 6.5.1: a data status bit the instruction's list does not name is reset
            regs.ST.C = false;
            regs.ST.O = false;
            regs.ST.Z = (oldValue == 0);           // Z=1 if lock was available
            regs.ST.S = ((oldValue & 0x80) != 0);  // S=1 if sign bit set

            // DEBUG: Logger.Log($"ND-500: TSET instruction at PC={regs.PC:X8} (old value: 0x{oldValue:X2}, Z: {regs.ST.Z}, S: {regs.ST.S})", Logger.LogLevel.Machine);

            // NOTE: In a real hardware implementation, the read-modify-write cycle
            // would be atomic via bus locking or cache coherency protocols.
            // For single-threaded emulation, the sequential read-write is sufficient.
        }
    }
}
