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
        /// BFILL - Byte Fill
        /// Code: 140 130
        /// Format: BFILL
        ///
        /// This instruction has only one operand. The destination operand is specified in the X, and T registers.
        /// The right-most byte in the A-reg. (bits 0-7) is filled into the destination field.
        ///
        /// After execution, the X-register and T-register bit 15 point to the end of the field(after the last byte).
        /// The T-register bits(0-11) equal zero.
        ///
        /// The instruction will always have a skip return (no error condition)
        ///
        /// VERBATIM port of nd100x ndfunc_bfill (src/cpu/cpu_instr.c) — the byte address
        /// is computed arithmetically as dest + ((i + right) >> 1) with the byte half
        /// selected by (i + right) &amp; 1 (0 = left/MSB, 1 = right/LSB). The end state is
        /// T &amp;= 0x7000 with bit 15 = end parity, X = word after the last byte written.
        /// </summary>
        void BFILL()
        {
            ushort right = (ushort)((regs.currentRegisters.T & (1 << 15)) != 0 ? 1 : 0);  /* Start with right byte? (LSB) */
            CpuND100.PageTable pt = ((regs.currentRegisters.T & (1 << 14)) != 0)          /* Use APT or not? (T bit 14) */
                ? CpuND100.PageTable.AlternativePageTable
                : CpuND100.PageTable.StandardPageTable;
            ushort thebyte = (ushort)(regs.currentRegisters.A & 0xFF);
            ushort len = (ushort)(regs.currentRegisters.T & 0x0FFF); /* Number of bytes to do */
            ushort d1 = regs.currentRegisters.X;

            int i;
            for (i = 0; i < len; i++)
            {
                ushort addr = (ushort)(d1 + ((i + right) >> 1)); /* Word address of byte to write */
                cpu.WriteVirtualMemory(addr, thebyte, pt, (((i + right) & 1) != 0) ? WriteMode.LSB : WriteMode.MSB);
            }

            regs.currentRegisters.T &= 0x7000;                                  /* Null number of bytes, as per manual, also null bit 15 */
            regs.currentRegisters.T |= (ushort)(((i + right) & 1) << 15);       /* set bit 15 to point to next free byte */
            regs.currentRegisters.X = (ushort)(d1 + ((i + right) >> 1));

            // Skip return
            regs.PC++;
        }

        /// <summary>
        /// MOVB - Move bytes
        /// Code: 140 131
        /// Format: MOVB
        ///
        /// This instruction moves a block of bytes from the location specified for the source operand to the location specified for the destination operand.
        /// The move operation takes care of source- and destination-field overlap.
        /// The number of bytes moved is determined by the shortest field length of the operands.
        ///
        /// After execution, the A, D and X, T registers (bit 16 in D and T) point to the end of the field that is moved(after the last byte).
        /// D-reg.bits 0-11 equal zero and T-reg.bits 0-11 contain the number of bytes moved.
        ///
        /// The T-reg.bits 12-13 and the D-reg.bit 12 are used during the execution, and are left cleared.
        /// T12 = 0 (MOVB), T12=1 (MOVBF)
        /// D12 = 1 (Overlap), D12=0 (No overlap)
        /// Bit 13 must be zero before execution(used as an interrupt mark).
        ///
        /// Tne instruction will always have a skip return (no error condition).
        /// </summary>
        void MOVB()
        {

            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"MOVB PONI={regs.PONI} PTM={regs.currentRegisters.STS.PTM} Src (A)={Numeric.Num2Str(regs.currentRegisters.A)} Dst(X)={Numeric.Num2Str(regs.currentRegisters.X)} len_s(D) ={regs.currentRegisters.D & 0xFFF}  len_d(T) ={regs.currentRegisters.T & 0xFFF}", Logger.LogLevel.CPU);

            // VERBATIM port of nd100x DoMOVB (src/cpu/cpu_instr.c) — the previously used
            // doMoveBytes() diverged from the C reference in page-table selection (it
            // forced the APT for both operands instead of honouring D/T bit 14), copy
            // loop and, critically, the END-STATE REGISTERS that SINTRAN's console/ERS
            // code uses to advance its ring-buffer write cursor
            // (see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md).
            ushort source = regs.currentRegisters.A;
            ushort dest = regs.currentRegisters.X;
            ushort lens = (ushort)(regs.currentRegisters.D & 0x0FFF);
            ushort lend = (ushort)(regs.currentRegisters.T & 0x0FFF);
            ushort s_lr = (ushort)((regs.currentRegisters.D >> 15) & 1);
            ushort d_lr = (ushort)((regs.currentRegisters.T >> 15) & 1);
            CpuND100.PageTable s_pt = (((regs.currentRegisters.D >> 14) & 1) != 0) ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
            CpuND100.PageTable d_pt = (((regs.currentRegisters.T >> 14) & 1) != 0) ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
            ushort len = (lens < lend) ? lens : lend; /* get smallest length as number to copy */

            /* Check overlap if any and direction to copy.
             *
             * FIX B (2026-08-21). The nd100x C reference compares WORD addresses only
             * (`dir = source < dest`), which ignores the byte half each field starts on.
             * That is wrong whenever the two fields sit in the SAME word but on different
             * halves - the classic in-place "shift a packed string right by one byte to
             * open room for a leading character". There source == dest as words, so the
             * old test chose ASCENDING, and an ascending copy of an overlapping field that
             * moves FORWARD overwrites each source byte before it is read.
             *
             * The manual is explicit that MOVB "takes care of source- and destination-field
             * overlap" (nd100-markdown cpu_documentation.md, MOVB), so the direction must be
             * decided on the real BYTE positions, not on the word addresses.
             *
             * MEASURED: SINTRAN's ND-500 monitor builds "(user)TERMINAL-1" at 100236B-100244B
             * with exactly this call - source == dest, s_lr = 0, d_lr = 1, len = 16 - and the
             * old test made "SYSTEM" print as "YSTSMS S S S S S". See
             * E:\Dev\Ronny\ND500UC\docs\ (the MOVB investigation) and
             * DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md for the earlier sighting of the same
             * instruction family garbling SINTRAN text.
             *
             * Byte position = 2*wordAddress + halfSelect, so comparing (2*addr + lr) is the
             * same comparison the hardware must be making. */
            int srcBytePos = (source << 1) + s_lr;
            int dstBytePos = (dest << 1) + d_lr;
            int dir = (srcBytePos < dstBytePos) ? 1 : 0;

            ushort addr_s = 0;
            ushort addr_d = 0;
            int i;

            if (dir != 0)
            { /* high to low */
                for (i = len - 1; i >= 0; i--)
                {
                    addr_s = (ushort)(source + ((i + s_lr) >> 1)); /* Word address of byte to read */
                    ushort thebyte = (ushort)cpu.ReadVirtualMemory(addr_s, s_pt);
                    /* FIX A (2026-08-21): the SOURCE byte-half must be selected with s_lr.
                     * This line used d_lr "exactly as the C reference". It is incoherent with
                     * the line above: that picks the source WORD with s_lr, and these two
                     * together identify ONE source byte, so they must use the SAME selector.
                     * Harmless while s_lr == d_lr, wrong the moment they differ. */
                    thebyte = (((i + s_lr) & 1) != 0) ? thebyte : (ushort)((thebyte >> 8) & 0xFF); /* right, LSB : left, MSB */
                    addr_d = (ushort)(dest + ((i + d_lr) >> 1));   /* Word address of byte to write */
                    cpu.WriteVirtualMemory(addr_d, thebyte, d_pt, (((i + d_lr) & 1) != 0) ? WriteMode.LSB : WriteMode.MSB);
                }
                // NOTE: the nd100x C reference resets i to 0 here, which then leaks into the
                // end-state "next free byte" parity below. That is WRONG - see the endHalf
                // computation after the loop, which no longer uses i.
                i = 0;
            }
            else
            { /* low to high */
                for (i = 0; i < len; i++)
                {
                    addr_s = (ushort)(source + ((i + s_lr) >> 1)); /* Word address of byte to read */
                    ushort thebyte = (ushort)cpu.ReadVirtualMemory(addr_s, s_pt);
                    /* FIX A (2026-08-21) - see the identical note in the descending branch. */
                    thebyte = (((i + s_lr) & 1) != 0) ? thebyte : (ushort)((thebyte >> 8) & 0xFF); /* right, LSB : left, MSB */
                    addr_d = (ushort)(dest + ((i + d_lr) >> 1));   /* Word address of byte to write */
                    cpu.WriteVirtualMemory(addr_d, thebyte, d_pt, (((i + d_lr) & 1) != 0) ? WriteMode.LSB : WriteMode.MSB);
                }
            }

            // MICROCODE-VALIDATED 2026-07-20: the end-state byte-half parity is (len + d_lr) & 1,
            // NOT (i + d_lr) & 1.
            //
            // The manual is explicit - "After execution, bit 15 of the D and T registers point to
            // the end of the field that has been moved" (nd100-markdown cpu_documentation.md:5481).
            // "End of the field" = the byte AFTER the last one written, so its half is the start
            // half advanced by the number of bytes moved: (len + d_lr) & 1.
            //
            // The descending (dir != 0, source < dest) branch above resets i to 0 - a verbatim
            // artefact of the nd100x C reference - so the old "(i + d_lr) & 1" evaluated the START
            // half instead of the END half whenever the move ran high-to-low. It only showed up
            // for ODD byte counts (an even count leaves the parity unchanged, which is why the
            // len=2 vectors always passed and the len=3 ones always failed).
            //
            // Live RASK oracle, source 01500 -> dest 01540 (descending), destination word 0360:
            //   len=3 half=L -> D=8000 T=8003 X=0361   (parity 1 = (3+0)&1)
            //   len=3 half=R -> D=0000 T=0003 X=0362   (parity 0 = (3+1)&1)
            // Both are self-consistent with the bytes actually written (the next free byte really
            // is 0361-right / 0362-left), and reproduce bit-for-bit across runs. The ASCENDING
            // branch is unaffected: there i ends at len, so (i + d_lr) == (len + d_lr) already.
            int endHalf = (len + d_lr) & 1;

            regs.currentRegisters.D &= 0x7000;                                    /* Null number of bytes, as per manual, also null bit 15 */
            regs.currentRegisters.T &= 0x7000;                                    /* Null number of bytes, also null bit 15 */
            regs.currentRegisters.D |= (ushort)(endHalf << 15);                   /* set bit 15 to point to next free byte */
            regs.currentRegisters.T |= (ushort)(endHalf << 15);                   /* set bit 15 to point to next free byte */
            regs.currentRegisters.T |= (ushort)(len & 0x0FFF);                    /* number of bytes done to lowest 12 bits */

            regs.currentRegisters.A = (ushort)(addr_s + ((len + s_lr) >> 1));
            regs.currentRegisters.X = (ushort)(addr_d + ((len + d_lr) >> 1));

            regs.PC++; /* This function has a SKIP return on no error, which is always */
        }

        /// <summary>
        /// MOVBF - Move bytes forward
        /// Code 140 132
        /// Format: MOVBF
        ///
        /// This instruction moves a block of bytes from the location specified as the source operand to the location specified as the destination operand.
        ///
        /// The move operation always starts with the first byte (lower address). The number of bytes moved is determined by the shortest field length of the operands.
        /// Forbidden overlap exists when the source data to be moved, will be destroyed.That happens when a byte is stored in a word before that word is read from memory.
        /// This is reported by an error return (no skip).
        ///
        /// After successful execution, the AD and X, T registers (bit 15 in D and T) point to the end of the fields that are moved(after the last byte).
        /// The numbers initially contained in the D and T-registers, bits 0-11, are decremented by the number of bytes moved.
        ///
        /// The T-reg bits 12-13 and the D-reg bit 12 are used during the execution and are left cleared.
        /// Bit 13 must be zero before execution (used as an interrupt mark).
        ///
        /// When there is overlapping memory, this function will return with NO SKIP to indicate error.
        /// The instruction will have a skip-return when no illegal overlap exists.
        /// </summary>
        void MOVBF()
        {
            if (Logger.IsLogEnabled(Logger.LogLevel.CPU))
                Logger.Log($"MOVBF PONI={regs.PONI} PTM={regs.currentRegisters.STS.PTM} Src (A)={Numeric.Num2Str(regs.currentRegisters.A)} Dst(X)={Numeric.Num2Str(regs.currentRegisters.X)} len_s(D) ={regs.currentRegisters.D & 0xFFF}  len_d(T) ={regs.currentRegisters.T & 0xFFF}", Logger.LogLevel.CPU);

            // VERBATIM port of nd100x DoMOVBF (src/cpu/cpu_instr.c).
            // NOTE: the C reference COPIES even when a forbidden overlap exists —
            // overlap only suppresses the skip return. The old doMoveBytes() returned
            // early without copying, and produced different end-state registers.
            ushort source = regs.currentRegisters.A;
            ushort dest = regs.currentRegisters.X;
            ushort lens = (ushort)(regs.currentRegisters.D & 0x0FFF);
            ushort lend = (ushort)(regs.currentRegisters.T & 0x0FFF);
            ushort s_lr = (ushort)((regs.currentRegisters.D >> 15) & 1);
            ushort d_lr = (ushort)((regs.currentRegisters.T >> 15) & 1);
            CpuND100.PageTable s_pt = (((regs.currentRegisters.D >> 14) & 1) != 0) ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
            CpuND100.PageTable d_pt = (((regs.currentRegisters.T >> 14) & 1) != 0) ? PageTable.AlternativePageTable : PageTable.StandardPageTable;
            ushort len = (lens < lend) ? lens : lend; /* get smallest length as number to copy */

            /* Forbidden-overlap detection, exactly as the C reference:
               C computes ceil(len / 2) with INTEGER division, i.e. effectively len / 2. */
            bool overlap;
            if (source > dest)
                overlap = false;
            else if ((ushort)((ushort)(len / 2) + source - 1) > dest)
                overlap = true;
            else
                overlap = false;

            ushort addr_s = 0;
            ushort addr_d = 0;
            int i;

            for (i = 0; i < len; i++)
            {
                addr_s = (ushort)(source + ((i + s_lr) >> 1)); /* Word address of byte to read */
                ushort thebyte = (ushort)cpu.ReadVirtualMemory(addr_s, s_pt);
                /* FIX A (2026-08-21): the SOURCE byte-half must be selected with s_lr, to match
                 * the source WORD address computed on the line above. Same defect as MOVB - see
                 * the long note there. MOVBF forbids overlap, so it needs FIX A only, not FIX B. */
                thebyte = (((i + s_lr) & 1) != 0) ? thebyte : (ushort)((thebyte >> 8) & 0xFF); /* right, LSB : left, MSB */
                addr_d = (ushort)(dest + ((i + d_lr) >> 1));   /* Word address of byte to write */
                cpu.WriteVirtualMemory(addr_d, thebyte, d_pt, (((i + d_lr) & 1) != 0) ? WriteMode.LSB : WriteMode.MSB);
                lens--;
                lend--;
            }

            regs.currentRegisters.A = (ushort)(source + ((len + s_lr) >> 1));
            regs.currentRegisters.X = (ushort)(dest + ((len + d_lr) >> 1));

            // MICROCODE-VALIDATED 2026-07-20: bit 15 must be ASSIGNED the end-of-field parity, not
            // OR-ed on top of the start half.
            //
            // Manual: "After execution, bit 15 of the D and T registers point to the end of the
            // field that has been moved" (nd100-markdown cpu_documentation.md:5526). The masks
            // below (0xEFFF / 0xCFFF, and the later 0xF000) all PRESERVE bit 15, so the old
            // "|= parity << 15" could only ever SET it - a descriptor that started on the right
            // byte (bit 15 = 1) could never come back pointing at a left byte. It therefore only
            // diverged when the parity had to flip back to 0 (odd length starting on the right).
            //
            // Live RASK oracle, source 01500 -> dest 01540, destination word 0360:
            //   len=2 half=L -> D=0000 T=0000 X=0361   len=2 half=R -> D=8000 T=8000 X=0361
            //   len=3 half=L -> D=8000 T=8000 X=0361   len=3 half=R -> D=0000 T=0000 X=0362
            // i.e. exactly (len + d_lr) & 1 in all four cases (i == len here, the loop is always
            // ascending, so (i + d_lr) is already the right parity - only the CLEAR was missing).
            int endHalf = (i + d_lr) & 1;

            regs.currentRegisters.D &= 0xEFFF;                                    /* Null bit 12 */
            regs.currentRegisters.T &= 0xCFFF;                                    /* Null bit 12 & 13 */
            regs.currentRegisters.D &= 0x7FFF;                                    /* Null bit 15 before assigning the end-of-field half */
            regs.currentRegisters.T &= 0x7FFF;                                    /* Null bit 15 before assigning the end-of-field half */
            regs.currentRegisters.D |= (ushort)(endHalf << 15);                   /* set bit 15 to point to next free byte */
            regs.currentRegisters.T |= (ushort)(endHalf << 15);                   /* set bit 15 to point to next free byte */

            regs.currentRegisters.D &= 0xF000;                                    /* clean lowest bits before or */
            regs.currentRegisters.T &= 0xF000;                                    /* clean lowest bits before or */
            regs.currentRegisters.D |= (ushort)(lens & 0x0FFF);                   /* decremented byte counter to lowest 12 bits */
            regs.currentRegisters.T |= (ushort)(lend & 0x0FFF);                   /* decremented byte counter to lowest 12 bits */

            if (!overlap)
                regs.PC++; /* This function has a SKIP return on no error */
        }


        /// <summary>
        /// Move bytes in memory
        ///
        /// Note: This is part of the commercial instruction set
        /// It seems SINTRAN doesnt use this function for booting and operating
        ///
        /// RETIRED 2026-07-11: no longer called. MOVB/MOVBF are now verbatim ports of
        /// nd100x DoMOVB/DoMOVBF — this implementation diverged from the C reference in
        /// page-table selection (always APT, ignoring D/T bit 14), overlap behaviour and
        /// end-state registers (see DOCS\BUG_SINTRAN_M_ErrorText_Garbled.md). Kept for
        /// reference until the M-pack garble is fully closed out.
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
