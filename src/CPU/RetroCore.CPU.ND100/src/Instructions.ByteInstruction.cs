//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

using static RetroCore.CPU.ND100.CpuND100;

// Status:
// Implemented LBYT, SBYT, BFILL, MOVB, MOVBF, MOVEW 
// Missing: Testcode for all (including edge case testing)
// 


namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {
        #region Byte Instructions


        /*
		 
		To facilitate the handling of character strings, the ND-100 provides two instruction for byte handling, load byte, LBYT and store byte, SBYT.
		Because of the requirements of full 64K addressing, the LBYT and SBYT use an addressing scheme different from the normal ND-100 addressing.

		For byte addressing, two of the ND-100 registers, the T and X registers are used for addressing the byte.

		The contents of the T register point to the beginning of the character string, and the contents of the X register point to a byte within this string.

		Thus, the address of the word which contains the byte equals:

			(T) + 1/2 (X).

		If the X register is even (X, = 0}, the byte is in the left part of the word,
		if X = 1, the byte is in the right part of the word.

		*/


        /// <summary>
        /// LBYT Load byte
        /// Code: 142200
        /// Format: LBYT
        ///
        /// The 8 bit byte specified by the contents of the T and X registers is loaded into the A register bits 0-7, with the A register bits 8-15 cleared.
        ///
        /// Affected: (A)
        /// </summary>
        void LBYT()
        {

            uint memval;

            memval = (ushort)cpu.ReadVirtualMemory((uint)(regs.currentRegisters.T + (ushort)(regs.currentRegisters.X >> 1)), CpuND100.PageTable.AlternativePageTable);


            if ((regs.currentRegisters.X & 1) != 0)
            {
                // Odd byte, read low value
                regs.currentRegisters.A = (ushort)(memval & 0xFF);
            }
            else
            {
                // Even byte, read high value
                regs.currentRegisters.A = (ushort)((memval >> 8) & 0xFF);
            }

            // DIAGNOSTIC PC watch (see CpuND100.DiagWatchLbytPc). regs.PC here is already past
            // the LBYT word, so compare against watch+1.
            if (CpuND100.DiagWatchLbytPc >= 0 && regs.PC == CpuND100.DiagWatchLbytPc + 1
                && CpuND100.DiagLbytLog.Count < CpuND100.DiagLbytMax)
            {
                int b = regs.currentRegisters.A & 0xFF;
                CpuND100.DiagLbytLog.Add(
                    $"LBYT@{System.Convert.ToString(CpuND100.DiagWatchLbytPc, 8)}B PIL={regs.PIL}"
                    + $" T=0o{System.Convert.ToString((ushort)regs.currentRegisters.T, 8)}"
                    + $" X=0o{System.Convert.ToString((ushort)regs.currentRegisters.X, 8)}"
                    + $" word@0o{System.Convert.ToString((ushort)(regs.currentRegisters.T + (ushort)(regs.currentRegisters.X >> 1)), 8)}"
                    + $"=0o{System.Convert.ToString((ushort)memval, 8)} byte=0x{b:X2} '{(b >= 0x20 && b < 0x7F ? (char)b : '.')}'");
            }
        }

        /// <summary>
        /// SBYT - Store byte
        /// Code: 142 600
        /// Format: SBYT
        ///
        /// The byte contained in the A register bits 0-7 is stored in one half of the effective location pointed by the T and X registers,
        /// the second half of this effective location being unchanged. The contents of the A register are unchanged.
        ///
        /// Affected: (EL)
        /// </summary>
        void SBYT()
        {
            if ((regs.currentRegisters.X & 1) != 0)
            {
                // Odd byte, write LSB value
                cpu.WriteVirtualMemory((uint)(regs.currentRegisters.T + (regs.currentRegisters.X >> 1)), (ushort)regs.currentRegisters.A, CpuND100.PageTable.AlternativePageTable, CpuND100.WriteMode.LSB);
            }
            else
            {
                // Even byte, write MSB value
                cpu.WriteVirtualMemory((uint)(regs.currentRegisters.T + (regs.currentRegisters.X >> 1)), (ushort)regs.currentRegisters.A, CpuND100.PageTable.AlternativePageTable, CpuND100.WriteMode.MSB);
            }
        }
        #endregion Byte Instructions

        #region Extended Byte Instructions

        /*
		Byte operands occupy fields in the memory that may start and end at any byte address.
		A byte operand is specified by a two word descriptor, giving start address and field length:

		The descriptor’s words have the following format:

			D1. Bit 0-16 Give the byte operand’s word address in the memory.

			D2: Bit 15. This bit specifies whether the operand starts in the left byte or the right byte.
				Bit 15=0, left byte
				Bit 15=1, right byte
				Bit 14. Page table mode (bit 14=1 selects the alternativepage table}.
				Bit 13. This bit should be 0 when the instruction is started.
				Bit (0-11). Field length (number of bytes).

		The descriptor of the source operand is contained in the A, and D registers; The descriptor of the destination operand is in the X, and T registers (for D1, D2 respectively).
		Field length may be of any size less than 4K-1 bytes. Sufficient interruptability is taken care of during execution.

		The extended byte-instructions may run on all program levels.

		*/


        /// <summary>
        /// BFILL - Byte fill
        /// Code: 140 130
        /// Format: BFILL
        ///
        /// Bits 0-7 of the A register are written to every byte of the destination field, which is given by X and T.
        /// After execution X and bit 15 of T point to the end of the field (after the last byte), and bits 0-11 of T are zero.
        /// Bits 12-14 of T are not changed. The instruction always has a skip return.
        ///
        /// When the last byte of the field is a left byte, the end is the right byte of the same word. The ND-100 sets
        /// bit 15 of T then. The ND-110 and the ND-120 leave bit 15 zero: they store the last byte before they work out the
        /// end, and the routine that stores it (BTL) has by then counted the byte count down by one.
        ///
        /// A single byte at the start or at the end is put into its word by a read and a write of the word. All words
        /// between are written whole, from the lowest address up.
        ///
        /// The instruction can be interrupted after each whole word. X and T then hold what is left of the field, and P
        /// points to the instruction again. A page fault in the words between comes before X and T are changed for them,
        /// so the restarted instruction fills them once more. For a single byte that is so on the ND-110 and the ND-120
        /// only. The ND-100 changes the registers first (002720 and 002731), so after a page fault there the restarted
        /// instruction starts one word too far on, or has nothing left to do.
        ///
        /// ND-06.014 chapter 3.2.1.7 and ND-06.029.1 page 93. Microcode: ND-110 001303 - 001336 (BFILL), 003102 (BFIL3),
        /// ND-100 002725 - 002760, ND-120 001333.
        ///
        /// Affected: (X), (T), (P), the field
        /// </summary>
        void BFILL()
        {
            GeneralRegisters r = regs.currentRegisters;
            PageTable pageTable = BytePageTable(r.T);
            ushort fill = (ushort)((r.A & 0xFF) * 0x0101);
            ushort address = r.X;
            int count = r.T & BYTE_COUNT;
            bool registersFirst = IsNd100Microprogram;
            bool leftByteAtEnd = false;
            int words = 0;

            if (count != 0)
            {
                if ((r.T & BYTE_RIGHT) != 0)
                {
                    // The first byte is a right byte
                    if (registersFirst) r.X++;
                    StoreRightByte(address, fill, pageTable);
                    if (!registersFirst) r.X++;
                    address++;
                    count--;
                    r.T = (ushort)((r.T & ~(BYTE_RIGHT | BYTE_COUNT)) | (registersFirst ? count + 1 : count));
                }

                words = count >> 1;
                for (int done = 1; done <= words; done++)
                {
                    cpu.WriteVirtualMemory(address, fill, pageTable);
                    address++;

                    if (IsInterruptWaiting())
                    {
                        // 001330 (BFILQ)
                        r.X += (ushort)done;
                        r.T = (ushort)((r.T & ~BYTE_COUNT) | (count - (done << 1)));
                        r.P--;
                        return;
                    }
                }

                leftByteAtEnd = (count & 1) != 0;
            }

            if (leftByteAtEnd && !registersFirst) StoreLeftByte(address, fill, pageTable);

            r.X += (ushort)words;
            r.T = (ushort)(r.T & ~BYTE_COUNT);

            if (leftByteAtEnd && registersFirst)
            {
                r.T |= BYTE_RIGHT;
                StoreLeftByte(address, fill, pageTable);
            }

            r.P++;
        }

        // The second word of a byte descriptor (the D and T registers)
        private const int BYTE_RIGHT = 1 << 15;         // The operand starts in the right byte
        private const int BYTE_ALTERNATIVE = 1 << 14;   // The operand is in the alternative page table
        private const int BYTE_STARTED = 1 << 13;       // T: the lengths are set up, the instruction may have been interrupted
        private const int BYTE_MARK = 1 << 12;          // T: the instruction is MOVBF. D: the move goes backwards
        private const int BYTE_COUNT = 0xFFF;           // Field length in bytes (7777 octal)

        /// <summary>
        /// Page table of a byte operand: bit 14 of the second descriptor word selects the alternative one.
        /// </summary>
        /// <param name="descriptor">The D or the T register.</param>
        /// <returns>The page table that every access to the operand uses.</returns>
        private static PageTable BytePageTable(ushort descriptor)
        {
            return (descriptor & BYTE_ALTERNATIVE) != 0 ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
        }

        /// <summary>
        /// True for the processors that run the ND-100 microprogram. The ND-110 and the ND-120 have one of their own each,
        /// with small differences in these instructions.
        /// </summary>
        private bool IsNd100Microprogram => regs.cpuType < CpuType.ND110;

        /// <summary>
        /// Tells if an interrupt to a higher level is waiting. BFILL, MOVB and MOVBF ask after each word they have written
        /// (microcode COND,IRQ at 001246).
        /// </summary>
        /// <returns>True when the level is to change before the instruction goes on.</returns>
        private bool IsInterruptWaiting()
        {
            return regs.checkit && regs.IONI && regs.PK > regs.PIL;
        }

        /// <summary>
        /// Puts a byte in the left half of a word: the word is read, changed and written. Microcode: ND-110 001267 (BTL).
        /// </summary>
        /// <param name="address">The address of the word.</param>
        /// <param name="value">The byte, in bits 8-15.</param>
        /// <param name="pageTable">The page table of the operand.</param>
        private void StoreLeftByte(ushort address, int value, PageTable pageTable)
        {
            int word = cpu.ReadVirtualMemory(address, pageTable);
            cpu.WriteVirtualMemory(address, (ushort)((value & 0xFF00) | (word & 0xFF)), pageTable);
        }

        /// <summary>
        /// Puts a byte in the right half of a word: the word is read, changed and written. Microcode: ND-110 001275 (BTR).
        /// </summary>
        /// <param name="address">The address of the word.</param>
        /// <param name="value">The byte, in bits 0-7.</param>
        /// <param name="pageTable">The page table of the operand.</param>
        private void StoreRightByte(ushort address, int value, PageTable pageTable)
        {
            int word = cpu.ReadVirtualMemory(address, pageTable);
            cpu.WriteVirtualMemory(address, (ushort)((word & 0xFF00) | (value & 0xFF)), pageTable);
        }

        /// <summary>
        /// MOVB - Move bytes
        /// Code: 140 131
        /// Format: MOVB
        ///
        /// Moves a block of bytes from the source field (A and D) to the destination field (X and T). The number of bytes
        /// moved is the shortest of the two field lengths. If the destination starts inside the source field, the move goes
        /// from the last byte down, otherwise from the first byte up, so an overlap does no harm.
        ///
        /// After execution A, D and X, T (bit 15 in D and T) point to the end of the fields that are moved. Bits 0-11 of D are
        /// zero and bits 0-11 of T hold the number of bytes moved. Bits 12 and 13 of T and bit 12 of D are cleared.
        /// The instruction always has a skip return.
        ///
        /// ND-06.014 chapter 3.2.1.7 and ND-06.029.1 page 93. Microcode: ND-110 001360 - 001731.
        ///
        /// Affected: (A), (D), (X), (T), (P), the destination field
        /// </summary>
        void MOVB()
        {
            regs.currentRegisters.T = (ushort)(regs.currentRegisters.T & ~BYTE_MARK);
            MoveByteField(false);
        }

        // The forward move of whole words works in blocks when there are many words (001675 - 001717)
        private const int BLOCK_WORDS = 8;
        private const int BLOCK_MOVE_FROM = 32;         // 40 octal
        private const int BLOCK_MOVE_LEAVES = 9;        // 11 octal: fewer words than this are moved one by one

        /// <summary>
        /// The common part of MOVB and MOVBF. Microcode: ND-110 001364 (MOVB3).
        ///
        /// The registers hold the state of the move, so it can be interrupted after any word:
        ///   T bit 13: the lengths are set up. For MOVB, D bits 0-11 are the bytes that are left and T bits 0-11 the number to report.
        ///   T bit 12: the instruction is MOVBF.
        ///   D bit 12: the move goes backwards. A and X then stay at the start of the fields and only D counts down.
        /// In a forward move A and X are advanced and D (and T for MOVBF) counted down by what is done.
        /// P is set back to the instruction, which finds its way from the registers when it is started again.
        /// </summary>
        /// <param name="forwardOnly">True for MOVBF: an overlap that needs a backward move is an error.</param>
        private void MoveByteField(bool forwardOnly)
        {
            GeneralRegisters r = regs.currentRegisters;

            // The length is the shortest of the two. MOVB finds it once and stores it in both registers.
            int count = r.D & BYTE_COUNT;
            if (forwardOnly || (r.T & BYTE_STARTED) == 0)
            {
                count = Math.Min(count, r.T & BYTE_COUNT);
                r.T |= BYTE_STARTED;
                if (!forwardOnly)
                {
                    r.T = (ushort)((r.T & ~BYTE_COUNT) | count);
                    r.D = (ushort)((r.D & ~BYTE_COUNT) | count);
                }
            }

            if (count == 0)
            {
                // 001354 (MOVB9)
                if ((r.D & BYTE_MARK) != 0) EndBackwardMove();
                else EndForwardMove(0, forwardOnly);
                r.P++;
                return;
            }

            PageTable sourceTable = BytePageTable(r.D);
            PageTable destinationTable = BytePageTable(r.T);
            TouchBytePages(count, sourceTable, destinationTable);

            // A test for overlap is only needed when the source starts below the destination. With a source that starts in a
            // left byte the microprogram also makes the test when the two word addresses are equal.
            bool backwards = false;
            if ((r.D & BYTE_RIGHT) != 0 ? r.A < r.X : r.A <= r.X)
            {
                if (((r.D ^ r.T) & BYTE_ALTERNATIVE) == 0)
                {
                    backwards = (r.D & BYTE_MARK) != 0;
                    if (!backwards && IsDestinationInsideSource(count))
                    {
                        if (forwardOnly)
                        {
                            // 001574 (MBERR)
                            r.T = (ushort)(r.T & ~(BYTE_STARTED | BYTE_MARK));
                            return;
                        }

                        r.D |= BYTE_MARK;
                        backwards = true;
                    }
                }
            }

            bool finished = backwards
                ? MoveBytesBackward(count, sourceTable, destinationTable)
                : MoveBytesForward(count, forwardOnly, sourceTable, destinationTable);

            if (finished) r.P++;
            else r.P--;
        }

        /// <summary>
        /// Reads the last, the middle and the first word of both fields, and writes the words of the destination back
        /// unchanged (the ND-100 does not write them back, 003033 - 003042). A field covers three pages at most, so every page fault and protection violation comes here,
        /// before a byte is moved. Microcode: ND-110 001410 - 001421, 001255 (PFSRC), 001262 (PFDST).
        /// </summary>
        /// <param name="count">The number of bytes to move, not zero.</param>
        /// <param name="sourceTable">The page table of the source.</param>
        /// <param name="destinationTable">The page table of the destination.</param>
        private void TouchBytePages(int count, PageTable sourceTable, PageTable destinationTable)
        {
            GeneralRegisters r = regs.currentRegisters;
            ushort source = (ushort)(r.A + ((count - 1 + (r.D >> 15)) >> 1));
            ushort destination = (ushort)(r.X + ((count - 1 + (r.T >> 15)) >> 1));
            TouchWords(source, destination, sourceTable, destinationTable);

            TouchWords((ushort)(r.A + (count >> 2)), (ushort)(r.X + (count >> 2)), sourceTable, destinationTable);
            TouchWords(r.A, r.X, sourceTable, destinationTable);
        }

        /// <summary>
        /// Reads one word of the source, and reads one word of the destination and, but for the ND-100, writes it back.
        /// </summary>
        /// <param name="source">The address in the source field.</param>
        /// <param name="destination">The address in the destination field.</param>
        /// <param name="sourceTable">The page table of the source.</param>
        /// <param name="destinationTable">The page table of the destination.</param>
        private void TouchWords(ushort source, ushort destination, PageTable sourceTable, PageTable destinationTable)
        {
            cpu.ReadVirtualMemory(source, sourceTable);
            ushort word = (ushort)cpu.ReadVirtualMemory(destination, destinationTable);
            if (!IsNd100Microprogram) cpu.WriteVirtualMemory(destination, word, destinationTable);
        }

        /// <summary>
        /// Tells if the destination starts below the end of the source. Asked only when it does not start below the start of
        /// the source. Microcode: ND-110 001540 - 001561 (TOLAP, OLAP1, OXEQ6).
        /// </summary>
        /// <param name="count">The number of bytes to move.</param>
        /// <returns>True when a forward move would destroy source bytes that are not yet read.</returns>
        private bool IsDestinationInsideSource(int count)
        {
            GeneralRegisters r = regs.currentRegisters;

            // The byte after the last one of the source. The address is 16 bits; it wraps as in the machine.
            int bytes = count + (r.D >> 15);
            ushort end = (ushort)(r.A + (bytes >> 1));
            if (end != r.X) return end > r.X;

            return (bytes & 1) != 0 && (r.T & BYTE_RIGHT) == 0;
        }

        /// <summary>
        /// Moves from the first byte up. Microcode: ND-110 001427 (MB8), 001451 (MB6), 001471 (MB4), 001517 (MB2).
        /// </summary>
        /// <param name="count">The number of bytes to move.</param>
        /// <param name="forwardOnly">True for MOVBF.</param>
        /// <param name="sourceTable">The page table of the source.</param>
        /// <param name="destinationTable">The page table of the destination.</param>
        /// <returns>True when all is moved, false when the move was interrupted.</returns>
        private bool MoveBytesForward(int count, bool forwardOnly, PageTable sourceTable, PageTable destinationTable)
        {
            GeneralRegisters r = regs.currentRegisters;
            ushort source = r.A;
            ushort destination = r.X;
            int word = 0;
            bool wordIsRead = false;

            if ((r.T & BYTE_RIGHT) != 0)
            {
                // Move one byte so the destination goes on at the start of a word
                word = cpu.ReadVirtualMemory(source, sourceTable);
                bool fromRight = (r.D & BYTE_RIGHT) != 0;
                StoreRightByte(destination, fromRight ? word : word >> 8, destinationTable);

                destination++;
                r.X = destination;
                r.T = (ushort)(r.T & ~BYTE_RIGHT);
                if (forwardOnly) r.T--;

                if (fromRight)
                {
                    source++;
                    r.A = source;
                    r.D = (ushort)((r.D & ~BYTE_RIGHT) - 1);
                }
                else
                {
                    r.D = (ushort)((r.D | BYTE_RIGHT) - 1);
                    wordIsRead = true;
                }

                count--;
            }

            int words = count >> 1;
            int done;
            bool interrupted;

            if ((r.D & BYTE_RIGHT) == 0)
            {
                done = MoveWordsForward(source, destination, words, sourceTable, destinationTable, out interrupted);
            }
            else
            {
                // Each word of the destination is made of the right byte of one source word and the left byte of the next
                if (!wordIsRead) word = cpu.ReadVirtualMemory(source, sourceTable);
                done = 0;
                interrupted = false;
                while (done < words && !interrupted)
                {
                    done++;
                    int next = cpu.ReadVirtualMemory((ushort)(source + done), sourceTable);
                    cpu.WriteVirtualMemory((ushort)(destination + done - 1), (ushort)((word << 8) | (next >> 8)), destinationTable);
                    word = next;
                    interrupted = IsInterruptWaiting();
                }

                word <<= 8; // The byte that is left over is a right byte; it goes to a left byte
            }

            if (interrupted)
            {
                // 001562 (IRQFW)
                r.A += (ushort)done;
                r.X += (ushort)done;
                r.D -= (ushort)(done << 1);
                if (forwardOnly) r.T -= (ushort)(done << 1);
                return false;
            }

            bool sourceIsAligned = (r.D & BYTE_RIGHT) == 0;
            EndForwardMove(count, forwardOnly);
            if ((count & 1) != 0)
            {
                if (sourceIsAligned) word = cpu.ReadVirtualMemory((ushort)(source + words), sourceTable);
                StoreLeftByte((ushort)(destination + words), word, destinationTable);
            }

            return true;
        }

        /// <summary>
        /// Moves whole words from the lowest address up. From 32 words on the microprogram reads eight words and then writes
        /// eight words, as long as nine or more are left. That order can be seen when the two fields are the same physical
        /// memory through two page tables. Microcode: ND-110 001631 (FWLOO), 001675 (FWFST).
        /// </summary>
        /// <param name="source">The address of the first source word.</param>
        /// <param name="destination">The address of the first destination word.</param>
        /// <param name="words">The number of words to move.</param>
        /// <param name="sourceTable">The page table of the source.</param>
        /// <param name="destinationTable">The page table of the destination.</param>
        /// <param name="interrupted">True when the move stopped for an interrupt.</param>
        /// <returns>The number of words that are moved.</returns>
        private int MoveWordsForward(ushort source, ushort destination, int words, PageTable sourceTable, PageTable destinationTable, out bool interrupted)
        {
            int done = 0;

            if (words >= BLOCK_MOVE_FROM)
            {
                Span<ushort> block = stackalloc ushort[BLOCK_WORDS];
                while (words - done >= BLOCK_MOVE_LEAVES)
                {
                    for (int i = 0; i < block.Length; i++)
                        block[i] = (ushort)cpu.ReadVirtualMemory((ushort)(source + done + i), sourceTable);
                    for (int i = 0; i < block.Length; i++)
                        cpu.WriteVirtualMemory((ushort)(destination + done + i), block[i], destinationTable);
                    done += BLOCK_WORDS;

                    // The interrupt is served by the loop below, after one more word
                    if (IsInterruptWaiting()) break;
                }
            }

            interrupted = false;
            while (done < words && !interrupted)
            {
                ushort value = (ushort)cpu.ReadVirtualMemory((ushort)(source + done), sourceTable);
                cpu.WriteVirtualMemory((ushort)(destination + done), value, destinationTable);
                done++;
                interrupted = IsInterruptWaiting();
            }

            return done;
        }

        /// <summary>
        /// Moves from the last byte down. Microcode: ND-110 001437 (MB7), 001455 (MB5), 001502 (MB3), 001526 (MB1).
        /// </summary>
        /// <param name="count">The number of bytes to move.</param>
        /// <param name="sourceTable">The page table of the source.</param>
        /// <param name="destinationTable">The page table of the destination.</param>
        /// <returns>True when all is moved, false when the move was interrupted.</returns>
        private bool MoveBytesBackward(int count, PageTable sourceTable, PageTable destinationTable)
        {
            GeneralRegisters r = regs.currentRegisters;
            int sourceRight = r.D >> 15;
            int destinationRight = r.T >> 15;
            bool aligned = sourceRight == destinationRight;

            // The words that hold the last byte of each field
            ushort source = (ushort)(r.A + ((count - 1 + sourceRight) >> 1));
            ushort destination = (ushort)(r.X + ((count - 1 + destinationRight) >> 1));
            int word = 0;

            if (((count - 1 + destinationRight) & 1) == 0)
            {
                // The last byte goes to a left byte. Move it so the destination goes on at the end of a word.
                r.D--;
                word = cpu.ReadVirtualMemory(source, sourceTable);
                StoreLeftByte(destination, aligned ? word : word << 8, destinationTable);
                source--;
                destination--;
                count--;
            }
            else if (!aligned)
            {
                word = cpu.ReadVirtualMemory(source, sourceTable);
                source--;
            }

            int words = count >> 1;
            int done = 0;
            bool interrupted = false;
            while (done < words && !interrupted)
            {
                int next = cpu.ReadVirtualMemory(source, sourceTable);

                // Not aligned: the left byte of one source word and the right byte of the word before it
                cpu.WriteVirtualMemory(destination, (ushort)(aligned ? next : (next << 8) | (word >> 8)), destinationTable);
                word = next;
                source--;
                destination--;
                done++;
                interrupted = IsInterruptWaiting();
            }

            if (interrupted)
            {
                // 001570 (IRQBW)
                r.D -= (ushort)(done << 1);
                return false;
            }

            if (destinationRight != 0)
            {
                // The first byte of the field goes to a right byte
                if (aligned) word = cpu.ReadVirtualMemory(source, sourceTable);
                StoreRightByte(destination, aligned ? word : word >> 8, destinationTable);
            }

            EndBackwardMove();
            return true;
        }

        /// <summary>
        /// Sets the registers after a forward move. Microcode: ND-110 001576 (MBXFW), 001602 (MOVBX), 001610 (MBX1).
        /// </summary>
        /// <param name="count">The bytes that A and X are not yet advanced for.</param>
        /// <param name="forwardOnly">True for MOVBF.</param>
        private void EndForwardMove(int count, bool forwardOnly)
        {
            GeneralRegisters r = regs.currentRegisters;
            AdvanceByteFields(count);

            if (forwardOnly)
            {
                r.T -= (ushort)count;
                r.D -= (ushort)count;
            }
            else
            {
                r.D = (ushort)(r.D & ~BYTE_COUNT);
            }
        }

        /// <summary>
        /// Sets the registers after a backward move: A and X are still at the start of the fields and are advanced by the
        /// length in T. Microcode: ND-110 001606 (MBXBW).
        /// </summary>
        private void EndBackwardMove()
        {
            GeneralRegisters r = regs.currentRegisters;
            AdvanceByteFields(r.T & BYTE_COUNT);
            r.D = (ushort)(r.D & ~BYTE_COUNT);
        }

        /// <summary>
        /// Advances both byte pointers and clears the marks used during the move. Bit 13 of D is not used and not changed.
        /// Microcode: ND-110 001614 (MBXSR), 001235 (MBXS1).
        /// </summary>
        /// <param name="count">The number of bytes.</param>
        private void AdvanceByteFields(int count)
        {
            GeneralRegisters r = regs.currentRegisters;
            int source = count + (r.D >> 15);
            int destination = count + (r.T >> 15);

            r.A += (ushort)(source >> 1);
            r.D = (ushort)((r.D & ~(BYTE_RIGHT | BYTE_MARK)) | ((source & 1) << 15));
            r.X += (ushort)(destination >> 1);
            r.T = (ushort)((r.T & ~(BYTE_RIGHT | BYTE_STARTED | BYTE_MARK)) | ((destination & 1) << 15));
        }

        /// <summary>
        /// MOVBF - Move bytes forward
        /// Code: 140 132
        /// Format: MOVBF
        ///
        /// Moves a block of bytes from the source field (A and D) to the destination field (X and T), always from the
        /// lowest address up. The number of bytes moved is the shortest of the two field lengths.
        ///
        /// Forbidden overlap is a destination that starts inside the source field, after its first byte. A destination at the
        /// first byte of the source is also forbidden when that byte is a left byte, but not when it is a right byte (the
        /// microprogram compares A with X in different ways, 001425 and 001515). The return is then without skip and no
        /// byte is moved; only bits 12 and 13 of T are cleared.
        ///
        /// After a move A, D and X, T (bit 15 in D and T) point to the end of the fields that are moved. Bits 0-11 of D and T
        /// are the lengths they had, less the number of bytes moved. Bits 12 and 13 of T and bit 12 of D are cleared.
        /// The return is with skip.
        ///
        /// ND-06.014 chapter 3.2.1.7. Microcode: ND-110 001362 - 001731.
        ///
        /// Affected: (A), (D), (X), (T), (P), the destination field
        /// </summary>
        void MOVBF()
        {
            regs.currentRegisters.T |= BYTE_MARK;
            MoveByteField(true);
        }


        /// <summary>
        /// Move bytes in memory
        ///
        /// Note: This is part of the commercial instruction set
        /// It seems SINTRAN doesnt use this function for booting and operating
        ///
        /// RETIRED: not called. It differs from the microcode of MOVB and MOVBF in page-table
        /// selection (always APT, ignoring D/T bit 14), overlap behaviour and end-state registers.
        /// </summary>
        /// <param name="checkOverlapping">MOVBF sets this to true, MOVB sets this to false</param>
        void doMoveBytes(bool checkOverlapping)
        {
            int LEN_MASK = 0xFFF;
            int readValue;


            int numBytesSource = regs.currentRegisters.D & LEN_MASK; // Source length
            int numBytesDest = regs.currentRegisters.T & LEN_MASK; // Destination length
            if (numBytesDest < numBytesSource)
                numBytesSource = numBytesDest; // Cap number of bytes to max lengthof Destination


            // If Bit 13 is set, then setup has been executed and we are returning from an interrupt

            if (!regs.currentRegisters.D.BIT(13))
            {
                regs.currentRegisters.T = (ushort)((regs.currentRegisters.T & 0xC000) | numBytesSource); // 
                regs.currentRegisters.D = (ushort)((regs.currentRegisters.T & 0xC000));

                // Mark D bit 13 with setup done
                regs.currentRegisters.D = regs.currentRegisters.D.SetBIT(13);

            }

            if (checkOverlapping)
            {
                // Convert byte count to word count for addressing
                var numWordsD = numBytesSource >> 1; // Same as numBytesD / 2


                // Calculate start and end positions for source and destination in terms of words
                int sourceStart = regs.currentRegisters.A;
                int destinationStart = regs.currentRegisters.X;
                int sourceEnd = sourceStart + numWordsD; // Use word count for end position
                int destinationEnd = destinationStart + numWordsD; // Use word count for end position


                // Check for forbidden overlap
                // Overlap is forbidden if destination overlaps source before it is read
                if (destinationStart < sourceEnd && destinationEnd > sourceStart)
                {
                    // OVERLAP EXISTS - ILLEGAL IF 'MOVBF'!!

                    // Forbidden overlap exists, return with error (no skip)
                    return;
                }
            }



            CpuND100.PageTable sourcePageTable = PageTable.AlternativePageTable;
            CpuND100.PageTable destinationPageTable = PageTable.AlternativePageTable;

            CpuND100.WriteMode readMode;
            CpuND100.WriteMode writeMode;

            if (regs.currentRegisters.X < regs.currentRegisters.A)
            {
                // NOTE: Not tested by "INSTRUCTION", logic is not tested.

                // Hight to low
                for (int i = (regs.currentRegisters.T & LEN_MASK); i > 0; i--)
                {
                    // Bit 15:  0=>MSB, 1=> LSB 
                    readMode = regs.currentRegisters.D.BIT(15) ? WriteMode.LSB : WriteMode.MSB;
                    readValue = cpu.ReadVirtualMemory(regs.currentRegisters.A, sourcePageTable);

                    if (readMode == WriteMode.MSB)
                    {
                        readValue = (byte)((readValue >> 8) & 0xFF);
                    }
                    else
                    {
                        readValue = (byte)(readValue & 0xFF);
                    }

                    writeMode = regs.currentRegisters.T.BIT(15) ? WriteMode.LSB : WriteMode.MSB;
                    cpu.WriteVirtualMemory(regs.currentRegisters.X, (byte)readValue, destinationPageTable, writeMode);

                    regs.currentRegisters.D = regs.currentRegisters.D.FlipBIT(15);// Flip D bit 15
                    if (!regs.currentRegisters.D.BIT(15)) regs.currentRegisters.A--;

                    regs.currentRegisters.T = regs.currentRegisters.T.FlipBIT(15);// Flip T bit 15
                    if (!regs.currentRegisters.T.BIT(15)) regs.currentRegisters.X--;
                }
            }
            else
            {
                // Low to High
                for (int i = (regs.currentRegisters.D & LEN_MASK); i < (regs.currentRegisters.T & LEN_MASK); i++)
                {
                    // Bit 15:  0=>MSB, 1=> LSB
                    readMode = regs.currentRegisters.D.BIT(15) ? WriteMode.LSB : WriteMode.MSB;
                    readValue = cpu.ReadVirtualMemory(regs.currentRegisters.A, sourcePageTable);

                    if (readMode == WriteMode.MSB)
                    {
                        readValue = (byte)((readValue >> 8) & 0xFF);
                    }
                    else
                    {
                        readValue = (byte)(readValue & 0xFF);
                    }

                    // Bit 15:  0=>MSB, 1=> LSB
                    writeMode = regs.currentRegisters.T.BIT(15) ? WriteMode.LSB : WriteMode.MSB;
                    cpu.WriteVirtualMemory(regs.currentRegisters.X, (byte)readValue, destinationPageTable, writeMode);

                    regs.currentRegisters.D = regs.currentRegisters.D.FlipBIT(15);// Flip D bit 15
                    if (!regs.currentRegisters.D.BIT(15)) regs.currentRegisters.A++;

                    regs.currentRegisters.T = regs.currentRegisters.T.FlipBIT(15);// Flip T bit 15
                    if (!regs.currentRegisters.T.BIT(15)) regs.currentRegisters.X++;
                }
            }



            // After execution, bit 15 of the D and T registers point to the end of the field that has been moved.
            // Note: DON'T CLEAR bit 15 of D and T, but clear bits 13 and 12.

            // After execution the the field length of the D (source) equals Zero
            // Note: Clear setup and count bits
            regs.currentRegisters.D &= 0xC000;

            // NOTE: This does not match documentation, but must be done to make "INSTRUCTION" test program happy!!!
            // Documentation for MOVB and MOVBF says the same: (ND-06.029.1 EN - Page 93 and 94)
            //			The T register(destination) field length is equal to the number of bytes moved
            //
            // But reading doccumentation someplace else it says this for MOVBF
            //			The numbers initially contained in the D and T-registers, bits 0-11,
            //			are decremented by the number of bytes moved. So both should end with 0.
            if (checkOverlapping)
                regs.currentRegisters.T &= 0xC000; //MOVBF
            else
                regs.currentRegisters.T &= 0xCFFF;  //MOVB

            //SKIP return
            regs.PC++;
        }


        #endregion Extended Byte Instructions

        #region Word Block Instructions

        /// <summary>
        /// MOVEW - WORD BLOCK INSTRUCTION
        ///
        /// Code 143 1nn
        /// If the memory management system is off, bank 0 of physical memory is addressed. (Bit PTM of the STS register is zero) and the following transfer fields become equivalent:
        ///   nn = 00 = 01 = 03 = 04
        ///   nn = 02 = 05
        ///   nn = 06 = 07
        ///
        /// MOVEW can be interrupted. L, A, D, X, T and P registers are then changed to restart execution.
        /// 
        /// A and D - Source address
        /// X and T - Destination address
        /// L		- The number of words to be moved (max 2048)
        ///
        /// A and/or X are used for physical memory-block moves and are incremented when the D and/or T registers overflow.
        ///
        /// If the L register contains a value grater then 2048 (L=o4000) no words are moved and A,D, T and X are unchanged.
        ///
        /// After transfer the register contains: A,D, T,X - The addresses after the last moved word . L = zero
        /// 
        /// Format: MOVEW 
        /// </summary>
        void MOVEW()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"MOVEW PONI={regs.PONI} PTM={regs.currentRegisters.STS.PTM} Src (D)={Numeric.Num2Str(regs.currentRegisters.D)} Dst(T)={Numeric.Num2Str(regs.currentRegisters.T)} WC(L) ={regs.currentRegisters.L} MODE({regs.fetched.mriDisplacement})", Logger.LogLevel.CPU);

            ushort cnt = (ushort)regs.currentRegisters.L;
            if (cnt > 2048) return;

            uint sourceAddress = regs.currentRegisters.D;
            uint destinationAddress = regs.currentRegisters.T;

            bool isSourcePhysical = false;
            bool isDestinationPhysical = false;
            switch (regs.fetched.mriDisplacement)
            {
                case 2:
                case 5:
                    destinationAddress |= (uint)regs.currentRegisters.X << 16;
                    isDestinationPhysical = true;
                    break;

                case 6:
                case 7:
                    sourceAddress |= (uint)regs.currentRegisters.A << 16;
                    isSourcePhysical = true;
                    break;
                case 8:
                    destinationAddress |= (uint)regs.currentRegisters.X << 16;
                    isDestinationPhysical = true;

                    sourceAddress |= (uint)regs.currentRegisters.A << 16;
                    isSourcePhysical = true;
                    break;
            }

            if (regs.fetched.mriDisplacement > 8)
            {
                cpu.InternalInterruptLvl14(InternalInterrupt.ILLEGAL_INSTRUCTION, regs.fetched.OpCode, regs.PC, $"Invalid instruction 'MOVEW {regs.fetched.mriDisplacement}'");  // Illegal instruction => will generate Trap() and a new CPUException()	// Illegal instruction
                return;
            }

            // Warning: In the loop of read/write below, PageFault can occur, and the instruction can be restarted.
            ushort temp = 0;

            while (cnt > 0)
            {
                switch (regs.fetched.mriDisplacement)
                {
                    case 0: // move from PT to PT
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.StandardPageTable);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.StandardPageTable);
                        break;
                    case 1: // move from PT to APT
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.StandardPageTable);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.AlternativePageTable);
                        break;
                    case 2: // move from PT to physical memory
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.StandardPageTable);
                        cpu.WritePhysicalMemory(destinationAddress, temp, true);
                        break;
                    case 3: // move from APT to PT
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.AlternativePageTable);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.StandardPageTable);
                        break;
                    case 4: // move from APT to APT
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.AlternativePageTable);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.AlternativePageTable);
                        break;
                    case 5: // move from APT to physical memory
                        temp = (ushort)cpu.ReadVirtualMemory(sourceAddress, CpuND100.PageTable.AlternativePageTable);
                        cpu.WritePhysicalMemory(destinationAddress, temp, true);
                        break;
                    case 6: // move from physical memory to PT
                        temp = (ushort)cpu.ReadPhysicalMemory(sourceAddress);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.StandardPageTable);
                        break;
                    case 7: // move from physical memory to APT
                        temp = (ushort)cpu.ReadPhysicalMemory(sourceAddress, true);
                        cpu.WriteVirtualMemory(destinationAddress, temp, CpuND100.PageTable.AlternativePageTable);
                        break;

                    case 8: // move from physical memory to physical memory
                        temp = (ushort)cpu.ReadPhysicalMemory(sourceAddress, true);
                        cpu.WritePhysicalMemory(destinationAddress, temp, true);
                        break;

                    default:
                        break;

                }
                sourceAddress++;
                destinationAddress++;
                cnt--;
            }

            // After here, no PageFault can occur - update register values

            // update L
            regs.currentRegisters.L = cnt;

            // Update Source with the new address
            regs.currentRegisters.D = (ushort)(sourceAddress & 0xFFFF);
            if (isSourcePhysical)
            {
                regs.currentRegisters.A = (ushort)((sourceAddress >> 16) & 0xFFFF);
            }

            // Update destination
            regs.currentRegisters.T = (ushort)(destinationAddress & 0xFFFF);
            if (isDestinationPhysical)
            {
                regs.currentRegisters.X = (ushort)((destinationAddress >> 16) & 0xFFFF);
            }


        }

        #endregion Word Block Instructions
        /// <summary>
        /// RDUS - Read don't use cache Code: 140127
        /// Code: 140 127
        /// Format: RDUS
        ///
        ///  This instruction reads the content of the memory location pointed to by the T—register into the A—register.
        ///  The address in the T-register is a logical memory address.Translation to a physical memory address is normally done by using the page tables.
        ///  However, the translation will use the alternative page table when PTM is on (Page Table Modus) (status register bit 0 is 1) and the paging system is on, PON.
        /// </summary>
        void RDUS()
        {
            regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory(regs.currentRegisters.T, PageTable.AlternativePageTable);
        }


        /// <summary>
        /// TSET - Test and set
        /// Code: 140 123
        /// Format: TSET
        ///
        /// This instruction writes -1 into the memory address pointed to by the T—register.
        /// Simultaneously, the old content of the same address is read into the A-register.This read/write sequence is performed with the memory system ’locked',
        /// so that the two memory accesses cannot be split by other accesses on other memory channels.
        /// This may be used to implement processor synchronizing.
        /// The address in the T—register is a logical memory address.
        /// Translation to a physical memory address is normally done by using the page tables.
        /// However, the translation will use the alternative page table when PTM is on (Page Table Modus) (status register bit 0 is 1) and the paging system is on, PON.
        ///
        /// The old content of the memory address is always read from the memory, and never from the cache, Data is written both to memory and cache.
        /// </summary>
        void TSET()
        {
            // "Performed with the memory system locked". SINTRAN's SLOCK takes the ND-5000
            // mailbox semaphore X5SEM with this instruction (CC-P2-N500.NPL 023665), and the
            // ND-5000 stations take the same cell from their own threads under this lock
            // (MpmWindow.TryTakeSemaphore). Without it a station's take or release could land
            // between the read and the write here, and the cell stayed set with no owner:
            // "ND-5000 lock timeout" and "CPU locked". MEASURED 12-OCT-2026, four ND-5000 CPUs.
            lock (RetroCore.SystemBus.Memory.RAM.AnyTestAndSetLock)
            {
                regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory(regs.currentRegisters.T, PageTable.AlternativePageTable);
                cpu.WriteVirtualMemory(regs.currentRegisters.T, 0xFFFF, PageTable.AlternativePageTable); // Write -1
            }
        }
    }
}
