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
        /// GETB - Get Buddy Element (Allocate from Heap)
        ///
        /// Format: Wn GETB &lt;log size/r/BY&gt;
        ///
        /// Assembly:
        ///   W1 GETB &lt;log_size&gt;  (allocate block, address → R1)
        ///   W2 GETB &lt;log_size&gt;  (allocate block, address → R2)
        ///   W3 GETB &lt;log_size&gt;  (allocate block, address → R3)
        ///   W4 GETB &lt;log_size&gt;  (allocate block, address → R4)
        ///
        /// Operation: Allocate 2^log_size words from buddy system heap → Rn
        ///
        /// Description:
        ///   Allocates a data element from the buddy system heap using power-of-2 sized blocks.
        ///   The size is specified as a logarithmic value (log_size), where the actual size is
        ///   2^log_size words. The address of the allocated block is loaded into the target register.
        ///
        ///   Buddy System Algorithm:
        ///   1. If a block of the requested size is available in FLOG[log_size], unlink and return it
        ///   2. If not available, search for larger blocks in FLOG[log_size+1], FLOG[log_size+2], etc.
        ///   3. When a larger block is found, split it repeatedly until reaching the requested size
        ///   4. Add the unused "buddy" halves to their respective freelists
        ///   5. If no suitable block is available, raise stack overflow trap (STO)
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
        ///   Each freelist is a simple linked list where the first word of each free block
        ///   contains the address of the next free block (0 = end of list).
        ///
        /// Trap conditions:
        ///   - STO (Stack Overflow) if no blocks of requested size or larger are available
        ///   - STO if requested log_size is larger than MAXL value
        ///   - Addressing traps if TOS register or operand address is invalid
        ///
        /// Data status bits:
        ///   - All flags unaffected per ND-500 Reference Manual §15.13
        ///
        /// Performance:
        ///   - Best case:  10-20 cycles (exact size available on freelist)
        ///   - Worst case: 50+ cycles (requires block splitting from much larger block)
        ///   - Degrades with heap fragmentation
        ///
        /// Key Characteristics:
        ///   - Buddy system dynamic memory allocation
        ///   - Power-of-2 block sizes (2^N words)
        ///   - Automatic block splitting when needed
        ///   - Essential for high-level language runtimes (heap-based data structures)
        ///   - 4 register variants (W1-W4) to receive allocated address
        ///
        /// Common Block Sizes:
        ///   log_size=3: 2^3 = 8 words = 32 bytes
        ///   log_size=4: 2^4 = 16 words = 64 bytes
        ///   log_size=5: 2^5 = 32 words = 128 bytes
        ///   log_size=6: 2^6 = 64 words = 256 bytes
        ///   log_size=7: 2^7 = 128 words = 512 bytes
        ///
        /// Reference: ND-500 Reference Manual, Chapter 3.3 (Heap Allocation), §15.13 (GETB)
        /// Documentation: nd500x/docs/instructions/asm/getb.md
        ///
        /// IMPLEMENTATION STATUS: FULLY IMPLEMENTED
        /// Uses shared buddy system allocation helpers from Instructionset.BuddySystem.cs
        /// </summary>
        void Getb()
        {
            var fi = regs.fetchedInstruction;

            // RECORD AT ENTRY, BEFORE ANY BAIL-OUT. The ND500_HEAPLOG trace writes only from this
            // instruction's OUTCOME paths, so a GETB that returns early writes nothing and the
            // absent trace file is indistinguishable from an instruction that never ran. That is
            // exactly what happened on 2026-09-03: cpu-stat's single `getb` at 0x08004149 is in
            // straight-line code between two `tos:=` that both show up in the TOS trail, so it ran,
            // and the heap log was never even created.
            if (regs.GetbTrail.Count < Registers.GetbTrailMax)
            {
                regs.GetbTrail.Add(
                    $"GETB pc=0x{regs.PC:X8} operands={fi.OperandCount} target=W{fi.TargetRegister} "
                    + $"TOS=0x{regs.TOS:X8} PS={regs.PS}");
            }

            // Validate operand count - GETB requires exactly 1 operand (log size)
            if (fi.OperandCount != 1)
            {
                // NEVER A SILENT NO-OP. This used to `return` with the log commented out, which
                // leaves the destination register holding whatever it held before and lets the
                // program treat that as an allocated pointer - measured: the caller stored
                // 0x0000000A and later wrote through it, landing a halfword on another frame.
                // A decode we cannot honour must be LOUD, not invisible.
                if (regs.GetbTrail.Count < Registers.GetbTrailMax)
                {
                    regs.GetbTrail.Add(
                        $"  BAILED: GETB expects exactly 1 operand, got {fi.OperandCount}"
                        + " - destination register left UNCHANGED and the program will read it"
                        + " as an allocated address");
                }
                Logger.Log(
                    $"ND-500: GETB at PC=0x{regs.PC:X8} has {fi.OperandCount} operands, expected 1"
                    + " - no allocation performed, destination register unchanged",
                    Logger.LogLevel.Error);
                return;
            }

            // Read log_size operand (byte value, 0-31)
            // This specifies the power of 2: block_size = 2^log_size words
            byte logSize = (byte)ReadOperandValue(fi.Operands[0], DataType.BY, 1);

            // Calculate actual block size in words for debugging
            // Example: logSize=6 → blockSize=64 words = 256 bytes
            uint blockSize = (uint)(1 << logSize);

            // Read MAXL from heap variables to validate request
            // MAXL defines the maximum log size the heap can allocate
            uint maxL = ReadHeapMaxL();

            // Validate requested size against heap's maximum
            // If log_size > MAXL, the request is invalid and we trap
            if (logSize > maxL)
            {
                // DEBUG: Logger.Log($"ND-500: GETB requested log size {logSize} > MAXL {maxL} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                regs.ST.STO = true;  // Set stack overflow flag
                LogHeapGetb(regs.PC, logSize, 0, "reason=logSize>MAXL");
                cpu.TrapStackOverflow(regs.PC, $"GETB: requested log size {logSize} exceeds MAXL {maxL}");
                return;
            }

            // Read heap variables for debugging
            uint heapSTAH = ReadMemory(regs.TOS + 4, 4);  // Start of heap
            uint heapENDH = ReadMemory(regs.TOS + 8, 4);  // End of heap

            // Allocate block from heap using shared buddy system algorithm
            // This will:
            // 1. Check FLOG[logSize] for exact size match
            // 2. If not found, search FLOG[logSize+1], FLOG[logSize+2], ... FLOG[maxL]
            // 3. If larger block found, split it repeatedly to get requested size
            // 4. Return address of allocated block, or 0 if allocation fails
            uint blockAddress = AllocateHeapBlock(logSize);

            // Check if allocation failed (no blocks available)
            if (blockAddress == 0)
            {
                // DEBUG: Emulated.Lib. Logger.Log($"[GETB] PC=0x{regs.PC:X8}: No free blocks for log_size={logSize}, TOS=0x{regs.TOS:X8}, MAXL={maxL}, STAH=0x{heapSTAH:X8}, ENDH=0x{heapENDH:X8}", Logger.LogLevel.Machine);
                // DEBUG: Logger.Log($"ND-500: GETB no heap block available for log size {logSize} at PC={regs.PC:X8}", Logger.LogLevel.Machine);
                regs.ST.STO = true;  // Set stack overflow flag
                LogHeapGetb(regs.PC, logSize, 0, "reason=no-free-block");
                cpu.TrapStackOverflow(regs.PC, $"GETB: no heap blocks available for size 2^{logSize}");
                return;
            }

            // Write allocated block address to target register
            // fi.TargetRegister is 1-4 for W1-W4 prefix
            WriteIntegerRegister(fi.TargetRegister, blockAddress);

            LogHeapGetb(regs.PC, logSize, blockAddress, null);

            // DEBUG: Emulated.Lib. Logger.Log($"[GETB] PC=0x{regs.PC:X8}: Allocated block at 0x{blockAddress:X8}, log_size={logSize}, TOS=0x{regs.TOS:X8}", Logger.LogLevel.Machine);
            // DEBUG: Logger.Log($"ND-500: GETB allocated block at 0x{blockAddress:X8}, log size={logSize} (2^{logSize}={blockSize} words) → R{fi.TargetRegister} at PC={regs.PC:X8}", Logger.LogLevel.Machine);

            // The STO status bit is set/RESET for each ENTS/ENTSN/ENTB/INIT/ENTM/GETB
            // instruction (ND-05.009.4, traps chapter, manual line 2192). We only ever SET
            // it on overflow, so once set it went stale forever after the first exhaustion.
            // A successful allocation must clear it, so the bit reflects THIS instruction's
            // outcome. Mirrors the C reference Getb.c (cpu->ST1 &= ~TRAP_STO on success).
            regs.ST.STO = false;

            // Data status bits are unaffected per ND-500 Reference Manual §15.13.
            // (The GETB heap allocator does NOT re-seed the freelists from STAH/ENDH on
            // exhaustion: §3.3 states "STAH and ENDH are not used by the heap instructions"
            // - they belong to the program's own STO trap handler, which extends the heap
            // via MON 422B GSWSP and retries. AllocateHeapBlock never touches STAH/ENDH.)
        }
    }
}
