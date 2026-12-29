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
        /// ENTB - Enter block (Enter subroutine with buddy allocation)
        ///
        /// Format: ENTB &lt;log size/r/BY&gt;
        ///
        /// Assembly:
        ///   ENTB (enter block)                        Hex 0xBD
        ///
        /// Operation: Allocate heap block and enter subroutine
        ///
        /// Description:
        ///   A local area for use by a subroutine may be allocated by executing the
        ///   ENTB instruction. This contains an indication of the required block size
        ///   (log size). On routine entry, the address of the allocated block is loaded
        ///   into the B register, and the block size is stored in the AUX/LOG location.
        ///   In all other respects the local data area is initialized as for a stack routine.
        ///
        ///   The heap is described by heap variables pointed to by the TOS register:
        ///   TOS + 0:  MAXL      - Max log size allowed
        ///   TOS + 4:  STAH      - Start of heap
        ///   TOS + 8:  ENDH      - End of heap
        ///   TOS + 12: FLOG0     - Free list for 2^0 (1 word blocks)
        ///   TOS + 16: FLOG1     - Free list for 2^1 (2 word blocks)
        ///   TOS + 20: FLOG2     - Free list for 2^2 (4 word blocks)
        ///   ...
        ///   TOS + (12 + 4*n): FLOG[n] - Free list for 2^n word blocks
        ///
        ///   Free list format:
        ///   - Simple linked list, one per block size
        ///   - First word of each free block = address of next block (0 = end of list)
        ///   - FLOG[n] points to first block of size 2^n words
        ///
        ///   Block allocation algorithm (Buddy System):
        ///   1. If exact size available, unlink from FLOG[logSize]
        ///   2. If not, find larger block and split in half repeatedly
        ///   3. Link unused halves back to appropriate free lists
        ///   4. If no blocks available or logSize &gt; MAXL, raise STO trap
        ///
        /// Trap conditions: Addressing traps, Stack overflow (STO), Instruction sequence error (ISE)
        ///
        /// Data status bits: Unaffected
        ///
        /// Initializations performed:
        /// - address of heap element -&gt; B
        /// - oldB -&gt; B.PREVB
        /// - oldB.SP -&gt; B.SP
        /// - return address -&gt; B.RETA, L
        /// - &lt;log size&gt; -&gt; B.AUX/LOG
        /// - argument count -&gt; B.N
        /// - argument addresses -&gt; B.20+
        ///
        /// Reference: ND-500 Reference Manual, Chapter 3.3, Page 223
        /// </summary>
        void Entb()
        {
            var fi = regs.fetchedInstruction;

            if (fi.OperandCount != 1)
            {
                // DEBUG: Logger.Log($"ND-500: ENTB expects 1 operand, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read log size operand (logarithm base 2 of block size in words)
            uint logSize = (uint)ReadOperandValue(fi.Operands[0], DataType.BY, 1);

            // Stack frame offsets (same as ENTS)
            const uint OFFSET_PREVB = 0;
            const uint OFFSET_RETA = 4;
            const uint OFFSET_SP = 8;
            const uint OFFSET_AUX_LOG = 12;  // AUX/LOG location
            const uint OFFSET_N = 16;
            const uint OFFSET_ARG1 = 20;

            // STEP 1: Validate instruction sequence (must follow CALL)
            if (cpu.PendingCallReturnAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: ENTB instruction sequence error - not preceded by CALL", Logger.LogLevel.Machine);
                cpu.TrapInstructionSequenceError(regs.PC, "ENTB must follow CALL/CALLG");
                return;
            }

            // STEP 2: Read heap variables from TOS (using shared helper)
            uint maxL = ReadHeapMaxL();

            // STEP 3: Check if requested size is valid
            if (logSize > maxL)
            {
                // DEBUG: Logger.Log($"ND-500: ENTB requested log size {logSize} > MAXL {maxL}", Logger.LogLevel.Machine);
                regs.ST.STO = true;
                cpu.TrapStackOverflow(regs.PC, $"ENTB: requested log size {logSize} exceeds MAXL {maxL}");
                return;
            }

            // STEP 4: Try to allocate block from heap (using shared buddy system helper)
            uint blockAddress = AllocateHeapBlock(logSize);

            if (blockAddress == 0)
            {
                // No block available - raise stack overflow trap
                // DEBUG: Logger.Log($"ND-500: ENTB no heap block available for log size {logSize}", Logger.LogLevel.Machine);
                regs.ST.STO = true;
                cpu.TrapStackOverflow(regs.PC, $"ENTB: no heap blocks available for size 2^{logSize}");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: ENTB allocated block at 0x{blockAddress:X8}, log size {logSize} (2^{logSize} = {1u << (int)logSize} words)", Logger.LogLevel.Machine);

            // STEP 5: Initialize local data area (same as ENTS)
            uint oldB = regs.B;

            // Write old B to new frame's PREVB
            WriteMemory(blockAddress + OFFSET_PREVB, oldB, 4);

            // Write return address to new frame's RETA and to L register
            uint returnAddr = cpu.PendingCallReturnAddress;
            WriteMemory(blockAddress + OFFSET_RETA, returnAddr, 4);

            // Inherit SP from old frame (same as ENTB spec: oldB.SP -> B.SP)
            uint oldSP = ReadMemory(oldB + OFFSET_SP, 4);

            // A fault on that read leaves the value garbage; abort before it is used.
            if (cpu.InstructionAborted)
            {
                return;
            }
            WriteMemory(blockAddress + OFFSET_SP, oldSP, 4);

            // Store log size in AUX/LOG location (offset 12)
            WriteMemory(blockAddress + OFFSET_AUX_LOG, logSize, 4);

            // Write argument count to B.N
            uint argCount = cpu.PendingCallArgCount;
            WriteMemory(blockAddress + OFFSET_N, argCount, 4);

            // Copy argument addresses to B.20+
            for (uint i = 0; i < argCount && i < 256; i++)
            {
                uint argAddr = cpu.PendingCallArgAddresses[i];
                WriteMemory(blockAddress + OFFSET_ARG1 + (i * 4), argAddr, 4);
            }

            // STEP 6: Update B register to point to new heap block

            // A memory fault on any access above must abort BEFORE the commit below: the
            // real machine loads L and releases the CALL/ENT* sequence interlock only in
            // the TERMINAL microword (MICRO-5800-B30 ENTS_END @004206 loads L via
            // D,DAC,REG05; ENTSN_3 @004254 asserts C,SEQ / INVSEQ), both alongside the
            // final WRITE and the exit to the next instruction. Earlier frame writes are
            // separate microwords, so a fault there leaves L and the interlock untouched
            // and the retried entry instruction still sees its CALL. Without this the
            // retry raises a FALSE ISE - the defect that killed vi through ENTS.
            // Mirrors the matching nd500x C file - these must not diverge.
            if (cpu.InstructionAborted)
            {
                return;
            }

            regs.B = blockAddress;

            // L is a terminal-microword effect - committed here, not at the RETA write.
            regs.L = returnAddr;

            // STEP 7: Clear pending call state (consumed by ENTB)
            cpu.PendingCallReturnAddress = 0;
            cpu.PendingCallArgCount = 0;

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). Both overflow
            // paths above return with STO set; reaching here means this ENTB allocated its
            // heap block successfully, so clear STO (it was only ever SET before and went
            // stale). Mirrors the C reference Entb.c (cpu->ST1 &= ~TRAP_STO on success).
            regs.ST.STO = false;

            // DEBUG: Logger.Log($"ND-500: ENTB completed - B=0x{regs.B:X8}, log size={logSize}, return addr=0x{returnAddr:X8}, args={argCount}", Logger.LogLevel.Machine);

            // Data status bits are unaffected
        }
    }
}
