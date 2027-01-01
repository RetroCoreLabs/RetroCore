//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Diagnostics;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Buddy System Heap Management Helper Functions
    ///
    /// The ND-500 buddy system heap is described by heap variables pointed to by the TOS register:
    ///   TOS + 0:  MAXL      - Max log size allowed
    ///   TOS + 4:  STAH      - Start of heap
    ///   TOS + 8:  ENDH      - End of heap
    ///   TOS + 12: FLOG0     - Free list for 2^0 (1 word blocks)
    ///   TOS + 16: FLOG1     - Free list for 2^1 (2 word blocks)
    ///   TOS + 20: FLOG2     - Free list for 2^2 (4 word blocks)
    ///   ...
    ///   TOS + (12 + 4*n): FLOG[n] - Free list for 2^n word blocks
    ///
    /// Free list format:
    ///   - Simple linked list, one per block size
    ///   - First word of each free block = address of next block (0 = end of list)
    ///   - FLOG[n] points to first block of size 2^n words
    ///
    /// Used by instructions: GETB, FREEB, ENTB, RETB, RETBK
    /// Reference: ND-500 Reference Manual, Chapter 4.1.5 (Buddy System)
    /// </summary>
    public partial class Instructionset
    {
        #region Heap trace (env-gated, uncapped)

        // A GETB that traps STO is INVISIBLE from outside: the program's own ENTT
        // handler catches it, grows the heap through MON 422B GSWSP and RETTs, so no
        // MON call and no ND-100 traffic ever records the event. That is exactly the
        // loop CPU-STAT sat in for 15 minutes, so the only way to see it is from
        // inside the instruction. Set ND500_HEAPLOG=<path> to get one line per GETB
        // with the WHOLE heap descriptor the buddy allocator actually read.
        private static System.IO.StreamWriter s_heapLog;
        private static bool s_heapLogTried;
        private static long s_heapLogSeq;

        /// <summary>
        /// Open (once) the heap trace named by ND500_HEAPLOG. Returns null when the
        /// variable is unset - the normal case, so the hot path costs one null test.
        /// </summary>
        private static System.IO.StreamWriter HeapLog()
        {
            if (s_heapLogTried) return s_heapLog;
            s_heapLogTried = true;
            string path = System.Environment.GetEnvironmentVariable("ND500_HEAPLOG");
            if (string.IsNullOrWhiteSpace(path)) return null;
            try
            {
                s_heapLog = new System.IO.StreamWriter(path, false) { AutoFlush = true };
                s_heapLog.WriteLine("# ND-500 buddy-heap trail - every GETB, the descriptor it read, and the outcome");
            }
            catch (System.IO.IOException) { s_heapLog = null; }
            catch (System.UnauthorizedAccessException) { s_heapLog = null; }
            return s_heapLog;
        }

        /// <summary>
        /// Record one GETB attempt: PC, the requested log size, the heap descriptor as
        /// the allocator saw it (TOS/MAXL/STAH/ENDH) and every non-empty free list.
        /// The free lists are the point - the program rebuilds them after each grow,
        /// so "grew but still trapped" and "never linked anything" look identical from
        /// the outside and completely different here.
        /// </summary>
        private void LogHeapGetb(uint pc, uint logSize, uint result, string note)
        {
            System.IO.StreamWriter w = HeapLog();
            if (w == null) return;
            System.Text.StringBuilder sb = new System.Text.StringBuilder(256);
            sb.Append('#').Append(++s_heapLogSeq).Append(' ');
            sb.Append("GETB pc=0x").Append(pc.ToString("X8"));
            sb.Append(" want=2^").Append(logSize);
            sb.Append(" TOS=0x").Append(regs.TOS.ToString("X8"));
            uint maxL = ReadMemory(regs.TOS + HEAP_MAXL_OFFSET, 4);
            sb.Append(" MAXL=").Append(maxL);
            sb.Append(" STAH=0x").Append(ReadMemory(regs.TOS + HEAP_STAH_OFFSET, 4).ToString("X8"));
            sb.Append(" ENDH=0x").Append(ReadMemory(regs.TOS + HEAP_ENDH_OFFSET, 4).ToString("X8"));
            sb.Append(" -> ").Append(result == 0 ? "TRAP-STO" : "0x" + result.ToString("X8"));
            if (note != null) { sb.Append(' ').Append(note); }
            // Walk 0..31 rather than 0..MAXL on purpose: if MAXL is the thing that is
            // wrong, a MAXL-bounded dump would hide the very entry that proves it.
            sb.Append(" | FLOG:");
            bool any = false;
            for (uint i = 0; i < 32; i++)
            {
                uint head = ReadMemory(regs.TOS + HEAP_FLOG_BASE_OFFSET + i * HEAP_FLOG_ENTRY_SIZE, 4);
                if (head == 0) continue;
                any = true;
                sb.Append(' ').Append(i).Append("=0x").Append(head.ToString("X8"));
                // MARK ANYTHING PAST MAXL. Walking past it is deliberate (see above), but an
                // unmarked entry reads as a free list and is not one. MEASURED on
                // CAT-CAT5-B06 with MAXL=23: slots 28-31 came out as 0x68656170 0x206F7665
                // 0x72666C6F 0x77000000, which is the ASCII string "heap overflow" sitting in
                // the next object along. Four plausible-looking free-list heads that are a
                // message. The allocator never searches above MAXL, so this is a READER trap,
                // not an allocator bug - and it is exactly the kind that gets read as evidence.
                if (i > maxL) sb.Append("(>MAXL)");
            }
            if (!any) sb.Append(" (all empty)");
            try { w.WriteLine(sb.ToString()); }
            catch (System.IO.IOException) { }
        }

        #endregion

        /// <summary>
        /// Free-form line into the same trail as LogHeapGetb, so a GETB and the trap
        /// entry/exit that surrounds it interleave in ONE file in execution order.
        /// Two files would have to be zipped together by hand and the ordering guessed.
        /// </summary>
        internal void LogHeapNote(string line)
        {
            System.IO.StreamWriter w = HeapLog();
            if (w == null) return;
            try { w.WriteLine("#" + (++s_heapLogSeq) + " " + line); }
            catch (System.IO.IOException) { }
        }


        #region Heap Variable Offset Constants

        /// <summary>Offset from TOS to MAXL (max log size allowed)</summary>
        private const uint HEAP_MAXL_OFFSET = 0;

        /// <summary>Offset from TOS to STAH (start of heap address)</summary>
        private const uint HEAP_STAH_OFFSET = 4;

        /// <summary>Offset from TOS to ENDH (end of heap address)</summary>
        private const uint HEAP_ENDH_OFFSET = 8;

        /// <summary>Offset from TOS to FLOG array base (free list pointers start here)</summary>
        private const uint HEAP_FLOG_BASE_OFFSET = 12;

        /// <summary>Size of each FLOG entry in bytes (each is a 32-bit pointer)</summary>
        private const uint HEAP_FLOG_ENTRY_SIZE = 4;

        #endregion

        #region Heap Variable Access Helper Functions

        /// <summary>
        /// Read MAXL (max log size) from heap variables
        /// </summary>
        /// <returns>Maximum log size allowed for heap allocations</returns>
        private uint ReadHeapMaxL()
        {
            return ReadMemory(regs.TOS + HEAP_MAXL_OFFSET, 4);
        }

        /// <summary>
        /// Read STAH (start of heap) from heap variables
        /// </summary>
        /// <returns>Start address of heap</returns>
        private uint ReadHeapStartAddress()
        {
            return ReadMemory(regs.TOS + HEAP_STAH_OFFSET, 4);
        }

        /// <summary>
        /// Read ENDH (end of heap) from heap variables
        /// </summary>
        /// <returns>End address of heap</returns>
        private uint ReadHeapEndAddress()
        {
            return ReadMemory(regs.TOS + HEAP_ENDH_OFFSET, 4);
        }

        /// <summary>
        /// Read free list head pointer for a specific log size
        /// </summary>
        /// <param name="logSize">Log size (0 to MAXL)</param>
        /// <returns>Address of first free block of size 2^logSize, or 0 if list is empty</returns>
        private uint ReadHeapFreeListHead(uint logSize)
        {
            uint offset = HEAP_FLOG_BASE_OFFSET + (logSize * HEAP_FLOG_ENTRY_SIZE);
            return ReadMemory(regs.TOS + offset, 4);
        }

        /// <summary>
        /// Write free list head pointer for a specific log size
        /// </summary>
        /// <param name="logSize">Log size (0 to MAXL)</param>
        /// <param name="blockAddress">Address of new head block, or 0 if list is empty</param>
        private void WriteHeapFreeListHead(uint logSize, uint blockAddress)
        {
            uint offset = HEAP_FLOG_BASE_OFFSET + (logSize * HEAP_FLOG_ENTRY_SIZE);
            WriteMemory(regs.TOS + offset, blockAddress, 4);
        }

        /// <summary>
        /// Calculate offset to free list entry for a specific log size
        /// </summary>
        /// <param name="logSize">Log size (0 to MAXL)</param>
        /// <returns>Offset from TOS to FLOG[logSize]</returns>
        private uint GetHeapFreeListOffset(uint logSize)
        {
            return HEAP_FLOG_BASE_OFFSET + (logSize * HEAP_FLOG_ENTRY_SIZE);
        }

        #endregion

        #region Buddy System Allocation

        /// <summary>
        /// Allocate a heap block using buddy system algorithm
        /// </summary>
        /// <param name="requestedLogSize">Requested log size (2^logSize words)</param>
        /// <returns>Block address or 0 if allocation fails</returns>
        protected uint AllocateHeapBlock(uint requestedLogSize)
        {
            uint maxL = ReadHeapMaxL();

            // Validate requested size
            if (requestedLogSize > maxL)
            {
                // DEBUG: Debug.WriteLine($"ND-500: AllocateHeapBlock requested log size {requestedLogSize} > MAXL {maxL}");
                return 0;
            }

            // STEP 1: Check if exact size is available in FLOG[requestedLogSize]
            uint blockAddress = ReadHeapFreeListHead(requestedLogSize);

            if (blockAddress != 0)
            {
                // Exact size available - unlink from free list
                uint nextBlock = ReadMemory(blockAddress, 4);
                WriteHeapFreeListHead(requestedLogSize, nextBlock);
                // DEBUG: Debug.WriteLine($"ND-500: AllocateHeapBlock found exact block at 0x{blockAddress:X8} in FLOG[{requestedLogSize}]");
                return blockAddress;
            }

            // STEP 2: No exact size - search for larger blocks
            for (uint currentLogSize = requestedLogSize + 1; currentLogSize <= maxL; currentLogSize++)
            {
                blockAddress = ReadHeapFreeListHead(currentLogSize);

                if (blockAddress != 0)
                {
                    // Found larger block - unlink it
                    uint nextBlock = ReadMemory(blockAddress, 4);
                    WriteHeapFreeListHead(currentLogSize, nextBlock);
                    // DEBUG: Debug.WriteLine($"ND-500: AllocateHeapBlock found larger block at 0x{blockAddress:X8} in FLOG[{currentLogSize}], will split");

                    // STEP 3: Split block repeatedly until we get requested size
                    return SplitHeapBlock(blockAddress, currentLogSize, requestedLogSize);
                }
            }

            // STEP 4: No blocks available at all
            // DEBUG: Debug.WriteLine($"ND-500: AllocateHeapBlock no blocks available for log size {requestedLogSize}");
            return 0;
        }

        /// <summary>
        /// Split a heap block repeatedly using buddy system until reaching target size
        /// </summary>
        /// <param name="blockAddress">Address of block to split</param>
        /// <param name="currentLogSize">Current log size of the block</param>
        /// <param name="targetLogSize">Target log size to achieve</param>
        /// <returns>Address of allocated block at target size</returns>
        protected uint SplitHeapBlock(uint blockAddress, uint currentLogSize, uint targetLogSize)
        {
            // Split block in half until we reach target size
            while (currentLogSize > targetLogSize)
            {
                currentLogSize--;

                // Calculate size of half-block in words
                uint halfBlockSizeWords = 1u << (int)currentLogSize;
                uint halfBlockSizeBytes = halfBlockSizeWords * 4;  // Convert words to bytes

                // Calculate address of second half (buddy)
                uint buddyAddress = blockAddress + halfBlockSizeBytes;

                // Link second half (buddy) to free list for this size
                uint oldHead = ReadHeapFreeListHead(currentLogSize);

                // Set buddy's next pointer to old head
                WriteMemory(buddyAddress, oldHead, 4);

                // Update FLOG[currentLogSize] to point to buddy
                WriteHeapFreeListHead(currentLogSize, buddyAddress);

                // DEBUG: Debug.WriteLine($"ND-500: SplitHeapBlock split block, kept 0x{blockAddress:X8}, returned buddy 0x{buddyAddress:X8} to FLOG[{currentLogSize}]");
            }

            // Return first half as allocated block
            return blockAddress;
        }

        #endregion

        #region Buddy System Deallocation

        /// <summary>
        /// Free a heap block back to the appropriate free list
        /// Does NOT perform buddy merging (that's done by STO trap handler)
        /// </summary>
        /// <param name="blockAddress">Address of block to free</param>
        /// <param name="logSize">Log size of the block</param>
        /// <remarks>
        /// MAXL is not read: a log size above it uses the word that far beyond the list heads (ND-500 002643B-002650B, ND-5000 004367B-004375B).
        /// </remarks>
        protected void FreeHeapBlock(uint blockAddress, uint logSize)
        {
            // Get current head of free list for this size
            uint currentHead = ReadHeapFreeListHead(logSize);

            // A page fault: a read that did not happen gives 0, which must not become the link.
            if (cpu.InstructionAborted)
            {
                return;
            }

            // Link block to head of free list
            // block.NEXT = old head
            WriteMemory(blockAddress, currentHead, 4);
            if (cpu.InstructionAborted)
            {
                return;
            }

            // FLOG[logSize] = block
            WriteHeapFreeListHead(logSize, blockAddress);

            // DEBUG: Debug.WriteLine($"ND-500: FreeHeapBlock freed block 0x{blockAddress:X8} to FLOG[{logSize}], old head was 0x{currentHead:X8}");

            // Note: Blocks are NOT automatically combined (no buddy merging)
            // Buddy merging is the responsibility of the STO trap handler
        }

        #endregion
    }
}
