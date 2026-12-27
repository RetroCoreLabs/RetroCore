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
        /// FREEB - Free Buddy Element (Release to Heap)
        ///
        /// Format: FREEB &lt;log size/r/BY&gt;, &lt;element/s/W&gt;
        ///
        /// Assembly:
        ///   FREEB (free buddy)                          Hex 0xFDB6
        ///
        /// Operation: Release &lt;element&gt; of size 2^&lt;log size&gt; words to heap
        ///
        /// Description:
        ///   Releases a previously allocated memory block back to the heap's buddy system freelist.
        ///   The block is appended to the appropriate freelist based on its size (2^log_size words).
        ///   The element is simply linked to the head of the freelist for its size class.
        ///
        ///   IMPORTANT: Elements are NOT automatically combined (no buddy coalescing).
        ///   Coalescing of adjacent free blocks into larger blocks may be done by trap handlers,
        ///   typically during stack overflow conditions when the heap needs to be compacted or
        ///   expanded. This deferred coalescing strategy keeps FREEB fast (simple freelist append).
        ///
        ///   Heap Structure (pointed to by TOS register):
        ///   TOS + 0:  MAXL      - Maximum log size allowed (4 bytes/word)
        ///   TOS + 4:  STAH      - Start of heap address (4 bytes/word)
        ///   TOS + 8:  ENDH      - End of heap address (4 bytes/word)
        ///   TOS + 12: FLOG[0]   - Freelist for 2^0 = 1 word blocks (4 bytes/word pointer)
        ///   TOS + 16: FLOG[1]   - Freelist for 2^1 = 2 word blocks (4 bytes/word pointer)
        ///   TOS + 20: FLOG[2]   - Freelist for 2^2 = 4 word blocks (4 bytes/word pointer)
        ///   ...
        ///   TOS + (12 + 4*n): FLOG[n] - Freelist for 2^n word blocks
        ///
        ///   Free Operation:
        ///   1. Read current head of FLOG[log_size]
        ///   2. Write that address to first word of block being freed (block.next = old_head)
        ///   3. Update FLOG[log_size] to point to newly freed block (FLOG[log_size] = block)
        ///
        ///   The TOS register must point to the heap variable structure when executing FREEB.
        ///   This is the same structure used by GETB, ENTB, and RETB instructions.
        ///
        ///   Write access to the element is required. If the element is addressed using a
        ///   descriptor (DESC prefix), the index register is not updated during the operation.
        ///
        /// Trap conditions:
        ///   - Addressing traps if element address or TOS register is invalid
        ///   - Invalid operation if log_size > MAXL
        ///   - Privilege violation if executed in user mode (supervisor privilege required)
        ///
        /// Data status bits:
        ///   - All flags unaffected per ND-500 Reference Manual §15.14
        ///
        /// Performance:
        ///   - Best case:  8-12 cycles (simple freelist append)
        ///   - Worst case: 12+ cycles (descriptor validation, complex addressing)
        ///   - Much faster than GETB (no searching or splitting required)
        ///
        /// Key Characteristics:
        ///   - Buddy system deallocation (power-of-2 size classes)
        ///   - No automatic coalescing (deferred to trap handlers for efficiency)
        ///   - Supervisor privilege required (OS-level memory management operation)
        ///   - Log size must match original allocation size
        ///   - DESC prefix prevents index register update
        ///   - Essential for OS memory managers and high-level language runtimes
        ///
        /// Usage Notes:
        ///   - The log_size MUST match the value used when allocating the block with GETB
        ///   - Freeing a block with incorrect size causes undefined behavior and heap corruption
        ///   - Unlike GETB which is user-level, FREEB requires supervisor privilege
        ///   - Blocks are simply added to freelists; coalescing is handled separately
        ///
        /// Reference: ND-500 Reference Manual, Chapter 3.3 (Heap Allocation), §15.14 (FREEB)
        /// Documentation: nd500x/docs/instructions/asm/freeb.md
        ///
        /// IMPLEMENTATION STATUS: FULLY IMPLEMENTED
        /// Uses shared buddy system deallocation helpers from Instructionset.BuddySystem.cs
        /// </summary>
        void Freeb()
        {
            var fi = regs.fetchedInstruction;

            // Validate operand count - FREEB requires exactly 2 operands (log size and element address)
            if (fi.OperandCount != 2)
            {
                // DEBUG: Logger.Log($"ND-500: FREEB expects 2 operands, got {fi.OperandCount} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;
            }

            // Read operands:
            // Operand 0: log_size (byte) - base-2 logarithm of block size (must match original allocation)
            // Operand 1: element address (word) - address of block to free (returned by GETB)
            // The <element> operand has access code "s", special (manual 15.14): it
            // contributes its ADDRESS, the way LADDR does, not the word stored at it. A
            // register or a constant has no address, so either is an illegal operand
            // specifier. This read the VALUE, so the wrong word was linked into the freelist.
            AddressingMode elementMode = fi.Operands[1].Mode;
            if (elementMode == AddressingMode.REGISTER || elementMode == AddressingMode.CONSTANT
                || elementMode == AddressingMode.CONSTANT_SHORT)
            {
                cpu.TrapIllegalOperand(regs.PC, "FREEB element has no address");
                return;
            }
            byte logSize = (byte)ReadOperandValue(fi.Operands[0], DataType.BY, 1);
            uint elementAddress = fi.Operands[1].EffectiveAddress;

            // Calculate element size for debugging
            // Example: logSize=6 → elementSize=64 words = 256 bytes
            uint elementSize = (uint)(1 << logSize);

            // Validate element address is not null
            // A null address indicates a programming error (trying to free unallocated block)
            if (elementAddress == 0)
            {
                // DEBUG: Logger.Log($"ND-500: FREEB called with null element address at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                return;  // Silently ignore null frees (defensive programming)
            }

            // Free block back to heap using shared buddy system deallocation helper
            // This will:
            // 1. Validate log_size against MAXL (maximum heap block size)
            // 2. Read current head of FLOG[logSize]
            // 3. Write old head address to first word of freed block (block.next = old_head)
            // 4. Update FLOG[logSize] to point to freed block (making it new head)
            // Returns false if validation fails (log_size > MAXL)
            if (!FreeHeapBlock(elementAddress, logSize))
            {
                // FreeHeapBlock failed validation - log_size exceeds MAXL
                // DEBUG: Logger.Log($"ND-500: FREEB failed to free block at 0x{elementAddress:X8} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                cpu.TrapInvalidOperation(regs.PC, $"FREEB: invalid log size {logSize} for block at 0x{elementAddress:X8}");
                return;
            }

            // DEBUG: Logger.Log($"ND-500: FREEB freed block at 0x{elementAddress:X8}, log size={logSize} (2^{logSize}={elementSize} words) at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // Data status bits are unaffected per ND-500 Reference Manual §15.14
            // NOTE: Block is added to freelist but NOT coalesced with buddies
            // Coalescing is handled by stack overflow trap handlers when heap needs compaction
        }
    }
}
