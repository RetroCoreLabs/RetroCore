//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen 
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;

using Microsoft.VisualBasic;
using static RetroCore.CPU.ND100.CpuND100;


// Status: NEEDS IMPLEMENTATION
//

namespace RetroCore.CPU.ND100
{
    public partial class Instructions
    {
        #region ND-110 Specific - INSTRUCTIONS TO SPEED UP SINTRAN III SEGMENT HANDLING *  THE INSTRUCTION GROUP 'S3SEG‘ OPCODE 1403XX

        // PDF Page 101 (page number 99) in "MICROPROGRAMLISTNING FOR ND-110_32 BIT VERSION K-Gandalf-OCR.pdf"

        /// SINTRAN III CONTROL INSTRUCTIONS
        /// ALL ARE PRIVILEGED

        /// <summary>
        /// Clear Page Tables
        /// Code: 140 301
        /// Format: CLEPT
        ///
        /// Affected: (?)
        /// </summary>
        void CLEPT()
        {
            /*
			 OPCODE 140301 : CLEPT

			CLEPT:	JXZ * 11	% FINISHED
					LDBTX 10
					177777		% OLD BUG IN LDBTX
					LDA ,B
					JAZ * 3
					STATX 20
					STZ ,B		% ALWAYS INSIDE PAGE TABLE
					LDXTX 00
					JMP *-10

			Each time a loop is executed until (X becomes zero) the physical memory location addressed by X is loaded into the B register.
			The B register contents provide the address of a page table entry, which is loaded into the A register

			If the page table entry is zero (unused), the loop is restarted.

			if the page table entry is NOT zero (used) it is stored in a physical location addressed by X (8 locations away from its orignal entry)
			and the original page table entry cleared by placing zero in the location addressed by the B register.

			The physical location addressed by X is then loaded into the X register itself and the loop restarted.


			 */


            // TODO:  Make this logic directly on the paging table objects ?

            //int startValue = 0xFF00;// 177400
            //if (regs.SEXI)
            //	startValue = 0xFE00; // 177000

            //for (int b = startValue; b <= 0xFFFF; b++)
            //{
            //	regs.pagingTables.Write(b, 0, WriteMode.WORD, regs.SEXI);
            //}


            // Faithful to the RASK CLPU1/CLPT1 body with R7 = 0 (ND-110-RASK.LISTING.TXT 9340-9418,
            // shared with CLEPU). Walk the chain from X: each node is [X] = next-node pointer (the walk
            // terminates when X reaches 0), [X+1] = page index (the alternative-page-table entry lives at
            // 0177000 | (2*index)), [X+2] = save slot. For every non-zero (used) entry the microcode saves
            // it to [X+2] and clears it to 0. The next-pointer [X] is read at the START of every node
            // (PATA2 004122) - BEFORE [X+1] - and on the terminating X==0 pass the microcode still examines
            // [X] and loads X from it (oracle-verified access order + final X). The [X]/[X+1]/[X+2] accesses
            // are physical in segment T (calcEL); the entry read/clear use the alternative page table.
            while (true)
            {
                // 004121-004122 (PATA2): read the next-node pointer at [X] (physical, bank T).
                ushort nextX = (ushort)ReadEL(calcEL(0));

                // 004123: X == 0 ends the walk; the microcode loads X from [X] on this final pass.
                if (regs.currentRegisters.X == 0)
                {
                    regs.currentRegisters.X = nextX;
                    break;
                }

                // 004124-004130 (LDBTX 10): page index at [X+1] -> entry address B = 0177000 | (2*index).
                uint elval = ReadEL(calcEL(1));
                regs.currentRegisters.B = (ushort)(((elval + elval) & 0xFFFF) | 0xFE00); // 177000

                // 004074 / PATA4 (LDA ,B): read the page-table entry via the alternative page table.
                regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory(regs.currentRegisters.B, PageTable.AlternativePageTable);

                // 004075 (JAZ *3): a zero (unused) entry is skipped; a used entry is saved then cleared.
                if (regs.currentRegisters.A != 0)
                {
                    // 004077 (STATX 20): save the entry to [X+2] (physical, bank T).
                    WriteEL(calcEL(2), (ushort)regs.currentRegisters.A);

                    // 004116 (STZ ,B): clear the page-table entry to 0 via the alternative page table.
                    cpu.WriteVirtualMemory(regs.currentRegisters.B, 0, PageTable.AlternativePageTable);
                }

                // Advance to the next node (X := [X], already read at the top of this iteration).
                regs.currentRegisters.X = nextX;
            }
        }

        /// <summary>
        /// Clears the non-reentrant pages of a reentrant segment (SINTRAN III support).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140302</c> (ND-06.029.1 EN, CLNREENT). Available on ND-110/CX and ND-120/CX.
        /// Privileged. Walks an RT-description bitmap and clears the page-table entries whose bit is set.
        /// All memory accesses use the ALTERNATIVE page table (the operated-on process's page table).
        /// Operand registers on entry:
        ///  - <c>A + 2</c> points to the page-table pointer word (read but not otherwise consumed).
        ///  - <c>X</c> is the base of the RT-description bitmap; the first bitmap word is at <c>X + 25</c> (octal).
        ///  - <c>T</c> gives the bitmap length; the last bitmap word is at <c>X + T</c>.
        /// The page table is APT-relative from base <c>0177000</c> (octal), one entry every 2 words, 16
        /// entries per bitmap word (bit 0 = lowest entry). Only <c>Q</c> and scratch registers change;
        /// <c>A</c>, <c>X</c>, <c>T</c>, <c>D</c>, <c>B</c> are preserved and there is no skip return.
        /// Faithful to RASK microcode <c>CLNR1</c> (ND-110-RASK.LISTING.TXT lines 9460-9538); the
        /// per-bit clear follows the documented intent (listing line 9246) and is validated against the
        /// microcode oracle, since the listing's condition-latch timing does not pin the inner gating.
        /// </remarks>
        void CLNREENT()
        {
            /*
			OPCODE 140302 : CLNREENT

			READ ADDRESS A+2 TO FIND PAGE TABLE TO BE AFFECTED
			READ RT - DESCRIPTION BITMAP WORDS, FOUND FROM ADDRESS X + 25.
			CLEAR PAGE-TABLE ENTRIES CORRESPONDING TO 1 - BITS IN BITMAP.
			THE LAST BITMAP—ADDRESS IS IN ADDRESS X + T.


			*/

            ushort A = regs.currentRegisters.A;
            ushort X = regs.currentRegisters.X;
            ushort T = regs.currentRegisters.T;

            // 004132: the S3SG1 prologue leaves Q = A + 1, so F = Q + 1 = A + 2. If A + 2 == 0 the
            //         instruction does nothing and returns (RASK LISTING 9460 / 9467, cond0 -> CONTINUE).
            if ((ushort)(A + 2) == 0) return;

            // 004133: read the page-table pointer word via APT[A+2] (per the RASK %-comment "READ ADDRESS
            //         A+2"; oracle-confirmed - the microcode listing's A is pre-incremented by 2 at fetch).
            //         Its value is latched into Q but the rest of CLNR1 uses the fixed APT base 0177000
            //         instead, so this read is a side effect only (the oracle records the access, so the
            //         local impl must perform it too for the memory-access trace to match).
            _ = cpu.ReadVirtualMemory((ushort)(A + 2), PageTable.AlternativePageTable);

            // 004135-004141: R1 = 0177000 (octal) APT-relative page-table base; R2 = X + 25 (octal)
            //                bitmap read cursor; R3 = X + T + 1 bitmap end (last bitmap word at X + T).
            ushort R1 = 0xFE00;                        // 0177000 octal
            ushort R2 = (ushort)(X + 0x15);            // + 025 octal (= 21 decimal)
            ushort R3 = (ushort)(X + T + 1);

            // Outer loop over the bitmap words (CLNR1 004142..CLNR2 004152, LISTING 9490-9537).
            while (R3 != R2)                            // CLNR2: bitmap exhausted -> done
            {
                ushort addr = R2;                      // 004142: address = old R2, then R2++
                R2 = (ushort)(R2 + 1);

                ushort word = (ushort)cpu.ReadVirtualMemory(addr, PageTable.AlternativePageTable); // 004143

                if (word == 0)
                {
                    // CLNR5 004156: a zero bitmap word clears nothing; skip its 16 entries
                    // (R1 += 040 octal = 32 = 16 entries * 2-word stride).
                    R1 = (ushort)(R1 + 0x20);
                    continue;
                }

                // Inner loop: 16 bit positions, LSB first. Clear the page-table entry when its bit is
                // set (RASK 004150-004155; stride 2, one entry per bit). The clear-when-set predicate is
                // the documented intent (LISTING 9246); the exact microcode latch is oracle-validated.
                for (int bit = 0; bit < 16; bit++)
                {
                    if ((word & (1 << bit)) != 0)
                        cpu.WriteVirtualMemory(R1, 0, PageTable.AlternativePageTable); // 004155
                    R1 = (ushort)(R1 + 2);              // 004153: 2-word stride per entry
                }
            }
        }

#if _SINTRAN_L_SOURCE

032264   %==========================================================
032264   %      C C L N R E E N T R A N T
032264   %
032264   % LOCAL SUBROUTINE TO CLEAR "NON-REENTRANT" PAGES OF
032264   % A REENTRANT SEGMENT
032264   %
032264   INTEGER ARRAY POINTER RTDSCR,PTBLE
032266   CCLNREENTRANT:
032266          X:=X.RTDLGADDR
032267          X=:"RTDSCR"                     % X POINTS TO REGISTER BLOCK AND BITMAP.
032270          X:=SEGMC; T:=SEGTBANK           % SAVE B IN T AND SET TO SEGMENT
032272          *LOGAD@3 LDATX
032273          A/\1700 SH 1+174000=:"PTBLE"    % MAKE PIT POINTER FOR THIS SEGMENT.
032277          5BITMAP=:D; *POF                % DISPLACEMENT OF BITMAP INTO D, TURN OFF PAGING TO ACCESS PITS.
032302          FOR D TO "5BITMAP+7" DO         % TEST ALL BITMAP WORDS.
032305             "PTBLE"+40=:"PTBLE"          % POINTER TO END OF PIT FOR THIS WORD
032310             T:=0; X:="RTDSCR"+D; *LDATX  % GET BITMAP WORD
032314             IF A><0 THEN                 % IF ANY BIT SET IN THIS WORD THEN
032315                FOR X:=-20 DO             % TEST ALL BITS IN THIS WORD
032316                   A SHR -1               % MOVE BIT TO THE SIGN POSITION
032317                   IF A<0 THEN            % IF THIS BIT IS SET THEN
032320                       X=:T+X             % SAVE X IN T AND DOUBLE
032322                       0=:PTBLE(X)        % CLEAR PIT FOR THIS PAGE
032323                       X:=T               % RESTORE X
032324                   FI                     % ENDIF BIT
032324                OD                        % ENDDO BITS
032325             FI                           % ENDIF WORD
032325          OD                              % ENDDO WORDS
032327          *PON ; EXIT                     % TURN ONN PAGING AND RETURN.


#endif



        /// <summary>
        /// Changes the page tables by unlinking the first written (WIP) page from a reentrant chain.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140303</c> (ND-06.029.1 EN, CHREENTPAGES). Available on ND-110/CX and ND-120/CX.
        /// Privileged. Walks a singly-linked chain of page descriptors held in PHYSICAL memory addressed
        /// as <c>segment:offset</c> (a loaded segment selects a 64K bank), not the page table. On entry:
        ///  - <c>D</c> is the segment and <c>X</c> the offset of the chain head slot (the head link lives at <c>D:X</c>).
        ///  - <c>T</c> is the segment where the page descriptors live.
        /// For each linked page it reads the status word at <c>T:(link+2)</c> and tests WIP (bit 12). The
        /// first page whose WIP bit is set is unlinked: its successor (at <c>T:link</c>) is written into the
        /// previous slot, then <c>D</c>, <c>A</c>, <c>X</c> are set to the previous segment, previous offset
        /// and the unlinked page offset, and control returns normally (P+1). If the chain ends (a link is
        /// zero) before any WIP page is found, the registers are left unchanged and a SKIP return is taken
        /// (P+2). Faithful to RASK microcode <c>CHRE1</c> (ND-110-RASK.LISTING.TXT lines 9540-9599), the WIP
        /// mask <c>2^12</c> being preloaded by the CHREE dispatch entry; validated against the microcode oracle.
        /// </remarks>
        void CHREENT_PAGES()
        {
            /*
			OPCODE 140303 : CHREENTPAGES

			1. READ ADDRESS D.X -> R1 ; D,X -> PREVIOUS (SCRATCH REG)
			2. IF R1 = 0; SKIP RETURN (FINISHED)
			3. READ ADDRESS T,R1+2
			4. IF NOT WIP; T.R1 —> PREVIOUS; READ ADDR T.R1 -> R1; GOTO 2
			5. READ ADDRESS T,R1  —> R2
			6. WRITE R2 -> ADDRESS PREVIOUS
			7. R1 -> X ; PREVIOUS -> D.A ; RETURN




			*/

            ushort progD = regs.currentRegisters.D;
            ushort progX = regs.currentRegisters.X;
            ushort progT = regs.currentRegisters.T;

            const ushort WIP = 1 << 12;      // WIP mask = R4 = BMG(14 octal) = 2^12 (CHREE dispatch, 11343)

            // PREVIOUS slot, initially the chain head at D:X (R6/R7 = progD/progX, LISTING 9540-9543).
            ushort prevSeg = progD;
            ushort prevOff = progX;

            ushort seg = progD;              // loaded segment register
            ushort off = progX;              // MAR offset

            while (true)
            {
                // CHRE2 004161: read the link word at segment:offset.
                ushort link = (ushort)cpu.ReadPhysicalMemory(SegPhys(seg, off), true);

                // 004162-004163 / CHRE4 004200: a zero link ends the chain -> SKIP return (extra P+1),
                //                                registers unchanged.
                if (link == 0)
                {
                    regs.currentRegisters.P++;
                    return;
                }

                seg = progT;                 // 004163: the status/link reads use the descriptor segment T

                // 004164-004166: read the status word at T:(link+2) and test WIP (bit 12).
                ushort status = (ushort)cpu.ReadPhysicalMemory(SegPhys(progT, (ushort)(link + 2)), true);

                if ((status & WIP) != 0)
                {
                    // WIP set: unlink this page. 004170: read successor at T:link;
                    // 004174: DEPOSIT it into the previous slot; 004172-004175: set D/A/X, normal return.
                    ushort successor = (ushort)cpu.ReadPhysicalMemory(SegPhys(progT, link), true);
                    cpu.WritePhysicalMemory(SegPhys(prevSeg, prevOff), successor, true);
                    regs.currentRegisters.D = prevSeg;
                    regs.currentRegisters.A = prevOff;
                    regs.currentRegisters.X = link;
                    return;
                }

                // NOT WIP (CHRE3 004176-004177): advance PREVIOUS to T:link, then follow the chain link.
                prevSeg = progT;
                prevOff = link;
                off = link;                  // next CHRE2 reads T:link = the successor link
            }
        }

        /// <summary>
        /// Computes a physical word address from a segment and an offset.
        /// </summary>
        /// <remarks>
        /// A loaded segment (<c>LDSEG</c>) selects a physical 64K bank; the address is
        /// <c>(seg &amp; 0xFF) &lt;&lt; 16 | (offset &amp; 0xFFFF)</c>. Used by the physical
        /// segment-relative EXAMINE/DEPOSIT accesses of <see cref="CHREENT_PAGES"/>.
        /// </remarks>
        /// <param name="seg">
        /// The segment number (physical bank).
        /// </param>
        /// <param name="offset">
        /// The 16-bit offset within the bank.
        /// </param>
        /// <returns>
        /// The 24-bit physical word address.
        /// </returns>
        private uint SegPhys(ushort seg, ushort offset)
        {
            return ((uint)(seg & 0xFF) << 16) | (uint)(offset & 0xFFFF);
        }

        /// <summary>
        /// Clear page tables and collect PGU information.
        /// Code: 140 304
        /// Format: CLEPU
        ///
        /// Affected: (?)
        /// </summary>
        void CLEPU()
        {
            /*
			 OPCODE 140304 : CLEPU

			AS 'CLEPT" BUT INCLUDING WORKING SET INFORMATION
				FOR ALL PAGE-TABLE ENTRIES HANDLED
					IF PGU OF ENTRY IS 1
						D /ø 300
						B /ø 776 SHR 1 - D
						B-REG BITS 0—3 IS NOW BIT NUMBER
						B-REG BITS 4-6 IS NOW WORD NUMBER
						SET BIT IN 8—WORD TABLE IN PAGE-MAP BANK
						POINTED TO BY L-REGISTER

					LAYOUT 0F 8-WORD TABLE

								BIT 15									BIT O
								________________________________________________
			L-REG -> WORD	0	# PAGE 17								PAGE 0 #
			WORD			1	# PAGE 37									20 #
			WORD			2	# PAGE 57									40 #
			WORD			3	# PAGE 177								   160 #

			*/

            // Faithful to CLPU1/CLPT1 with R7 = the PGU-bit mask (LISTING 9340-9418; the CLEPU dispatch
            // 005764 preloads R7 = BMG(013 octal) = 04000 octal = bit 11). CLEPU is CLEPT plus: for every
            // entry whose PGU (page-used) bit is set, BEFORE clearing it, set that page's bit in an 8-word
            // working-set table in the page-map bank pointed to by L (PGU block LISTING 9370-9408). Per the
            // header table layout, page = the entry index at [X+1]; word number = page >> 4 (0..7), bit
            // number = page & 0xF; the table word lives at L + word (physical). The save/PGU/clear order
            // matches the microcode: save [X+2] (004077), collect (004101-114), then clear (004116).
            const ushort PGU = 1 << 11;   // 04000 octal - the page-used bit

            while (true)
            {
                // 004122 (PATA2): next-node pointer at [X], read first (physical, bank T).
                ushort nextX = (ushort)ReadEL(calcEL(0));

                // 004123: X == 0 terminates; load X from [X] on the final pass.
                if (regs.currentRegisters.X == 0)
                {
                    regs.currentRegisters.X = nextX;
                    break;
                }

                // 004124-004130: page index at [X+1] -> entry address B = 0177000 | (2*index).
                uint idx = ReadEL(calcEL(1));
                regs.currentRegisters.B = (ushort)(((idx + idx) & 0xFFFF) | 0xFE00);

                // 004074 / PATA4: read the page-table entry via the alternative page table.
                regs.currentRegisters.A = (ushort)cpu.ReadVirtualMemory(regs.currentRegisters.B, PageTable.AlternativePageTable);

                // 004075 (JAZ *3): skip unused (zero) entries.
                if (regs.currentRegisters.A != 0)
                {
                    // 004077 (STATX 20): save the entry to [X+2] (physical, bank T).
                    WriteEL(calcEL(2), (ushort)regs.currentRegisters.A);

                    // 004100-004114 (PGU block): if the entry's PGU bit is set, mark the page in the
                    // 8-word working-set table at L (page-map bank). word = page>>4, bit = page&0xF.
                    if ((regs.currentRegisters.A & PGU) != 0)
                    {
                        uint page = idx & 0x7F;                       // 8 words * 16 bits = 128 pages
                        uint word = page >> 4;                        // word number (0..7)
                        int bit = (int)(page & 0x0F);                 // bit within the word
                        // The table word is read with EXRQ and written with DERQ (004107, 004114) in the
                        // segment PATA1 loaded from T at the start - the same bank the chain lives in, NOT
                        // bank 0. Measured on the micro code 2026-10-28 (vector CLEPU/two_nodes_pgu_then_
                        // unused_bank1: T = 1, L = 010000 -> the micro code wrote 0210000, this code wrote
                        // 010000). ReadEL/WriteEL carry the bank for the chain words; do the same here.
                        uint tableAddr = ((uint)(regs.currentRegisters.T & 0xFF) << 16) | (uint)((regs.currentRegisters.L + word) & 0xFFFF);
                        ushort tw = (ushort)cpu.ReadPhysicalMemory(tableAddr, true);   // 004107 EXRQ
                        tw |= (ushort)(1 << bit);                                       // 004112 set bit
                        cpu.WritePhysicalMemory(tableAddr, tw, true);                   // 004114 DERQ
                    }

                    // 004116 (STZ ,B): clear the page-table entry via the alternative page table.
                    cpu.WriteVirtualMemory(regs.currentRegisters.B, 0, PageTable.AlternativePageTable);
                }

                // Advance to the next node.
                regs.currentRegisters.X = nextX;
            }
        }

        /// <summary>
        /// 
        /// Code: 140 505
        /// Format: CLPT 
        /// 
        /// Affected: (?)
        /// </summary>
        /// ND110/CX

        /// <summary>
        /// Clears (or re-links) a segment's entries from the page tables (SINTRAN III support).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140505</c> (ND-06.029.1 EN, CLPT). Available on ND-110/CX and ND-120/CX. Privileged.
        /// Walks a forward-linked chain of core-map nodes in the core-map bank (<c>CMBUK</c>) from <c>X</c>
        /// (a null next-pointer at <c>[X]</c> terminates). For each node it reads the descriptor at
        /// <c>[X+3]</c> and forms the alternative-page-table entry address <c>B = (descriptor | 0176000)
        /// &lt;&lt; 1</c>. Bit 15 of <c>A</c> selects the mode for the whole instruction: set = clear the entry
        /// (<c>APT[B] := 0</c>) WITHOUT saving it; clear = read <c>APT[B]</c> and, if non-zero, deposit it
        /// physically to <c>[X+2]</c> and THEN clear it as well. It then advances <c>X := [X]</c>. Faithful
        /// to RASK microcode CLPK1/CLPK4/CLPK3 (ND-110-RASK.LISTING.TXT 10585-10704). The save-then-clear
        /// fall-through (004553 -&gt; CLPK4 004554 -&gt; 004555) is what the SINTRAN III ND-110 boot depends on -
        /// see the inline comment on that write for what the listing does and does not settle (ledger B26).
        /// </remarks>
        void CLPT()
        {
            uint cmbnk = (uint)(regs.CMBUK & 0xFF) << 16;   // segment = core-map bank (LDSEG from CMBNK)
            bool clearMode = (regs.currentRegisters.A & 0x8000) != 0;   // 004545/004546: bit 15 of A (constant)

            // 004543-004544: X == 0 terminates (normal P+1, no writes).
            while (regs.currentRegisters.X != 0)
            {
                ushort X = regs.currentRegisters.X;

                // 004545: examine the segment descriptor at (CMBUK : X+3). 004546: B := (entry | 0176000) << 1.
                ushort entry = (ushort)cpu.ReadPhysicalMemory(cmbnk | (uint)((X + 3) & 0xFFFF), true);
                ushort B = (ushort)(((entry | 0xFC00) << 1) & 0xFFFF);
                regs.currentRegisters.B = B;

                // Opt-in B26 diagnostic (inert unless ND100_PT_TRACE is set).
                if (Nd100PageTableTrace.Enabled)
                    Nd100PageTableTrace.Target(clearMode ? "CLPT/clr" : "CLPT/sav", (uint)(entry & 0x3FF), B, regs.currentRegisters.A, (ushort)regs.PC, regs.PIL);

                if (clearMode)
                {
                    // CLPK4 004554-004555 (bit 15 of A set): clear the page-table entry to 0.
                    cpu.WriteVirtualMemory(B, 0, PageTable.AlternativePageTable);
                }
                else
                {
                    // 004550-004553 (bit 15 clear): read APT[B]; if non-zero, deposit it physically to [X+2].
                    ushort r3 = (ushort)cpu.ReadVirtualMemory(B, PageTable.AlternativePageTable);
                    if (r3 != 0)
                    {
                        cpu.WritePhysicalMemory(cmbnk | (uint)((X + 2) & 0xFFFF), r3, true);

                        // 004553 `A,R3 B,A ALUF,PASSB ... COND,F=0` writes the save and latches F = the A
                        // REGISTER (PASSB with B,A). CLPK4 (004554) CONDENABL then routes F = 0 to 004555,
                        // the same `ALUF,ZERO / COMM,WRRQ,APT` clear the bit-15 path uses. So a saved entry
                        // is cleared as well ONLY when A == 0; with any other A (bit 15 still clear) the
                        // entry is saved and left in place. The 004552 CONDENABL has already jumped to CLPK3
                        // when the entry read back as zero, so a zero entry is neither saved nor cleared -
                        // hence this sits inside `r3 != 0`.
                        //
                        // Pinned against the micro code 2026-10-28 (vectors CLPT/save_mode_used_then_unused,
                        // A = 0: 2 writes per used node; CLPT/save_mode_three_nodes, A = 077777: 1 write per
                        // node, no clears). The earlier reading "always clear after a save" was wrong for
                        // A != 0; the SINTRAN III ND-110 boot only ever runs CLPT with A = 0 (91 of 91,
                        // measured), which is why it never showed.
                        //
                        // Without the A = 0 clear the ND-110 SINTRAN boot never releases a page-table entry:
                        // measured on the B26 harness, the ND100CX control run performs 91 clearing writes
                        // into page table 9 while the ND110CX run performed ZERO, and the guest live-locks
                        // re-entering the same pages forever (ledger B26). With it, ND110CX reaches
                        // "SINTRAN III RUNNING -" in 23 s.
                        if (regs.currentRegisters.A == 0)
                            cpu.WriteVirtualMemory(B, 0, PageTable.AlternativePageTable);
                    }
                }

                // 004577-004600: advance X := [X] (forward link, physical CMBUK segment).
                regs.currentRegisters.X = (ushort)cpu.ReadPhysicalMemory(cmbnk | X, true);
            }
        }

        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        void CNREK()
        {
            // Faithful to RASK CNRE1 (ND-110-RASK.LISTING.TXT 10545-10581) + the shared CLNR4 clear loop
            // (9498-9537, the SAME loop validated in CLNREENT). CNREK reads the segment descriptor at
            // STBNK[A+2] (the segment's logical address, LOGAD), then walks 8 RT-description bitmap words at
            // T[X..X+8) (examined physically in segment T, not APT) and, for every set bit, clears (writes 0)
            // the corresponding page-table entry via the alternative page table, base
            // ((LOGAD AND 1700) << 1) + 0174000, stride 2, 16 entries per word LSB-first (R1 advances
            // continuously). Early-out (clean no-op) if A+2==0 or X==0.
            // Only differs from CLNREENT in: clear base (0174000 vs 0177000), first word ([X] vs [X+025]),
            // bound (X+8 vs X+T+1), and the bitmap read path (physical segment T vs APT).
            ushort A = regs.currentRegisters.A;
            ushort X = regs.currentRegisters.X;
            ushort T = regs.currentRegisters.T;
            uint stbnk = (uint)(regs.STBNK & 0xFF) << 16;
            uint tseg = (uint)(T & 0xFF) << 16;

            // 004530-004532: examine the segment's logical address word at STBNK[A+2] into Q.
            // It is NOT unused: 004533 makes R7 := (Q AND 1700) shifted left one (ALUD,SLB) and 004534
            // adds it to 0174000, so the walk starts at the page-table slot of the segment's first page -
            // the PTBLE that SINTRAN's software version computes (SP06L in IP-P2-SEGADM.NPL,
            // "A/\1700 SH 1+174000") and the "((Q AND 1700)*2) + 174000" of ND-06.029.1 Appendix B.
            // Measured on the micro code (ND100MicroCpu vector CNREK/bit_0_logad_100, LOGAD 000100): the
            // write goes to 174200. With the base fixed at 174000, SINTRAN L cleared the wrong page-table
            // entries for a reentrant segment not starting at page 0 (the ND-500 monitor's, LOGAD 100);
            // its first page then faulted forever and each fault took another physical page.
            ushort logad = (ushort)cpu.ReadPhysicalMemory(stbnk | (uint)((A + 2) & 0xFFFF), true);
            // 004532: A+2 == 0 -> no-op. 004536/004540: X == 0 -> no-op.
            if ((ushort)(A + 2) == 0) return;
            if (X == 0) return;

            // 004533-004534: R1 := ((Q AND 1700) << 1) + 0174000 - page-table slot of the segment's first page (APT)
            ushort R1 = (ushort)(((logad & 0x03C0) << 1) + 0xF800);
            ushort R2 = X;                  // first bitmap word
            ushort R3 = (ushort)(X + 8);    // bound = X + 010 octal (8 words)

            while (R3 != R2)
            {
                // 004541: examine the bitmap word physically in segment T.
                ushort word = (ushort)cpu.ReadPhysicalMemory(tseg | R2, true);
                R2 = (ushort)(R2 + 1);

                if (word == 0)
                {
                    R1 = (ushort)(R1 + 0x20);   // all-zero word clears nothing; skip its 16 entries
                    continue;
                }

                for (int bit = 0; bit < 16; bit++)
                {
                    if ((word & (1 << bit)) != 0)
                        cpu.WriteVirtualMemory(R1, 0, PageTable.AlternativePageTable);  // 004155 clear via APT
                    R1 = (ushort)(R1 + 2);
                }
            }
        }


        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        /// <summary>
        /// Enters a segment's pages into the page tables (SINTRAN III support).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140506</c> (ND-06.029.1 EN, ENPT). Available on ND-110/CX and ND-120/CX.
        /// Privileged. Walks a forward-linked list of core-map nodes in the core-map bank (<c>CMBUK</c>)
        /// starting at <c>X</c> (terminates when a link is 0) and, for each node, writes a 2-word page-table
        /// entry into the alternative page table. See <see cref="EnterPageTable"/>; ENPT masks bit 11 out of
        /// the descriptor word (mask <c>0173777</c>). Faithful to RASK microcode ENPK1/REPK2
        /// (ND-110-RASK.LISTING.TXT 10634-10704); validated against the microcode oracle.
        /// </remarks>
        void ENPT()
        {
            EnterPageTable(0xF7FF);   // R4 = 0173777 octal - clears bit 11
        }

        /// <summary>
        /// Enters a segment's pages into the page tables, walking the core-map linked list.
        /// </summary>
        /// <remarks>
        /// Shared body of <see cref="ENPT"/> and <see cref="REPT"/> (RASK REPK2, LISTING 10644-10704). The
        /// segment register is the core-map bank <c>CMBUK</c>. For each node at <c>X</c> (a null forward link
        /// at <c>[X]</c> terminates the walk): read descriptor word0 at <c>[X+2]</c>, mask it with
        /// <paramref name="r4Mask"/> into <c>A</c>; read word1 at <c>[X+3]</c>; the page-table entry address is
        /// <c>B = (word1 | 0176000) &lt;&lt; 1</c>; write <c>A</c> to <c>APT[B]</c> and the physical page frame
        /// <c>X &gt;&gt; 2</c> to <c>APT[B+1]</c>; then advance <c>X := [X]</c>. Page-table writes use the
        /// alternative page table; the descriptor/link reads are physical in the <c>CMBUK</c> segment.
        /// </remarks>
        /// <param name="r4Mask">
        /// The AND mask applied to descriptor word0 - <c>0173777</c> for ENPT (clears bit 11),
        /// <c>073777</c> for REPT (clears bits 15 and 11).
        /// </param>
        void EnterPageTable(ushort r4Mask)
        {
            uint cmbnk = (uint)(regs.CMBUK & 0xFF) << 16;   // segment = core-map bank (LDSEG from CMBNK)

            // 004561-004562: X == 0 terminates (nothing entered).
            while (regs.currentRegisters.X != 0)
            {
                ushort X = regs.currentRegisters.X;

                // 004563-004564: descriptor word0 at [X+2] (physical, CMBUK segment); A := word0 & mask.
                ushort word0 = (ushort)cpu.ReadPhysicalMemory(cmbnk | (uint)((X + 2) & 0xFFFF), true);
                regs.currentRegisters.A = (ushort)(word0 & r4Mask);

                // 004566: descriptor word1 at [X+3]. 004571: B register := (word1 | 0176000) << 1.
                ushort word1 = (ushort)cpu.ReadPhysicalMemory(cmbnk | (uint)((X + 3) & 0xFFFF), true);
                ushort B = (ushort)(((word1 | 0xFC00) << 1) & 0xFFFF);
                regs.currentRegisters.B = B;

                // Opt-in B26 diagnostic: record the key this node carried and the shadow address it
                // produced (inert unless ND100_PT_TRACE is set - see Nd100PageTableTrace.cs).
                if (Nd100PageTableTrace.Enabled)
                    Nd100PageTableTrace.Target(r4Mask == 0xF7FF ? "ENPT" : "REPT", (uint)(word1 & 0x3FF), B, regs.currentRegisters.A, (ushort)regs.PC, regs.PIL);

                // 004573: APT[B] := A (masked word0). 004575: APT[B+1] := X >> 2 (physical page frame).
                cpu.WriteVirtualMemory(B, regs.currentRegisters.A, PageTable.AlternativePageTable);
                cpu.WriteVirtualMemory((ushort)((B + 1) & 0xFFFF), (ushort)(X >> 2), PageTable.AlternativePageTable);

                // 004577-004600: advance X := [X] (forward link, physical CMBUK segment).
                regs.currentRegisters.X = (ushort)cpu.ReadPhysicalMemory(cmbnk | X, true);
            }
        }
        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        /// <summary>
        /// Inserts a page's core-map entry at the head of a segment's page list.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140502</c> (ND-06.029.1 EN, INSPL). Available on ND-110/CX and ND-120/CX.
        /// Privileged; atomic (no loop, normal P+1 return). Operand registers: <c>B</c> = base word of the
        /// segment descriptor (in the segment-table bank <c>STBNK</c>; the page-list head is at <c>B+7</c>);
        /// <c>X</c> = base word of the page's core-map entry (in the core-map bank <c>CMBUK</c>); <c>T</c> =
        /// the tag word stored at <c>X+3</c>. The page is linked at the head: the old head becomes <c>X</c>'s
        /// forward link at <c>X</c>, and <c>X</c>'s back link at <c>X+1</c> is either the old head's back link
        /// (non-empty list) or the anchor marker <c>segIndex | 3</c> where <c>segIndex = (B - STSRT) &gt;&gt; 1</c>
        /// (empty list). Faithful to RASK microcode INSP1 (ND-110-RASK.LISTING.TXT 10386-10501); validated
        /// against the microcode oracle.
        /// </remarks>
        void INSPL()
        {
            uint stbnk = (uint)(regs.STBNK & 0xFF) << 16;
            uint cmbnk = (uint)(regs.CMBUK & 0xFF) << 16;
            ushort B = regs.currentRegisters.B;
            ushort X = regs.currentRegisters.X;
            ushort T = regs.currentRegisters.T;

            // 004454-004457: R1 := old page-list head at STBNK[B+7].
            ushort oldHead = (ushort)cpu.ReadPhysicalMemory(stbnk | (uint)((B + 7) & 0xFFFF), true);
            // 004460-004461: new head := X.
            cpu.WritePhysicalMemory(stbnk | (uint)((B + 7) & 0xFFFF), X, true);
            // 004462-004464: X's forward link (CMBUK[X]) := old head.
            cpu.WritePhysicalMemory(cmbnk | X, oldHead, true);

            ushort marker;
            if (oldHead == 0)
            {
                // 004473-004474 (INSP2, empty list): back link := anchor marker segIndex | 3.
                ushort segIndex = (ushort)(((B - regs.STSRT) & 0xFFFF) >> 1);
                marker = (ushort)(segIndex | 3);
            }
            else
            {
                // 004466-004472 (non-empty): X inherits the old head's back link; old head.prev := X.
                marker = (ushort)cpu.ReadPhysicalMemory(cmbnk | (uint)((oldHead + 1) & 0xFFFF), true);
                cpu.WritePhysicalMemory(cmbnk | (uint)((oldHead + 1) & 0xFFFF), X, true);
            }

            // 004475-004476 (INSP3): X's back link (CMBUK[X+1]) := marker.
            cpu.WritePhysicalMemory(cmbnk | (uint)((X + 1) & 0xFFFF), marker, true);
            // 004477-004501: X's tag word (CMBUK[X+3]) := T.
            cpu.WritePhysicalMemory(cmbnk | (uint)((X + 3) & 0xFFFF), T, true);
        }
        /// <summary>
        /// Loads the <c>A</c> register from the core-map bank (CMBUK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140702</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, LACB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The core map is indexed by <c>X</c> (the physical page number), NOT B: the
        /// effective address is <c>X + &#916;</c> and the physical word is <c>CMBUK &lt;&lt; 16 | ((X + &#916;) &amp;
        /// 0xFFFF)</c>, where &#916; is the 3-bit displacement (verified against the RASK microcode oracle).
        /// </remarks>
        void LACB()
        {
            regs.currentRegisters.A = (ushort)cpu.ReadPhysicalMemory(BankGroupPhysAddr(regs.CMBUK, regs.currentRegisters.X), true);
        }
        /// <summary>
        /// Computes the physical word address for a bank-group instruction.
        /// </summary>
        /// <remarks>
        /// The address is <c>bank &lt;&lt; 16 | ((index + &#916;) &amp; 0xFFFF)</c>, where &#916; is the
        /// instruction's 3-bit displacement (bits 3-5 of the opcode). The index register differs by
        /// group: segment-bank instructions use <c>B</c>, core-map instructions use <c>X</c> (the
        /// physical page number) - verified against the RASK microcode oracle.
        /// </remarks>
        /// <param name="bank">
        /// The bank number - <c>STBNK</c> for segment-bank instructions, <c>CMBUK</c> for core-map ones.
        /// </param>
        /// <param name="index">
        /// The index register - <c>B</c> for segment-bank instructions, <c>X</c> for core-map ones.
        /// </param>
        /// <returns>
        /// The 24-bit physical word address.
        /// </returns>
        private uint BankGroupPhysAddr(ushort bank, ushort index)
        {
            uint ea = (uint)((index + regs.fetched.mriDisplacement) & 0xFFFF);
            return ((uint)(bank & 0xFF) << 16) | ea;
        }

        /// <summary>
        /// Loads the <c>A</c> register from the segment-table bank (STBNK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140700</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, LASB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The effective address is <c>B + &#916;</c>, where &#916; is the instruction's
        /// 3-bit displacement; the operation reads the physical word at <c>STBNK &lt;&lt; 16 | ((B + &#916;) &amp; 0xFFFF)</c> into <c>A</c>.
        /// </remarks>
        void LASB()
        {
            regs.currentRegisters.A = (ushort)cpu.ReadPhysicalMemory(BankGroupPhysAddr(regs.STBNK, regs.currentRegisters.B), true);
        }
        /// <summary>
        /// Loads the single-bit accumulator <c>K</c> with a bit from logical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140510</c> (ND-06.029.1 EN, LBIT). Available on ND-110/CX and ND-120/CX.
        /// Operand registers:
        ///  - <c>X</c> points to the start of the bit array (word address).
        ///  - <c>A</c> is the bit index within the array.
        /// The word read is <c>X + (A &gt;&gt; 4)</c> and the selected bit is <c>A &amp; 0xF</c>
        /// (bit 0 = LSB). Logical access uses the alternative page table, like the rest of the
        /// S3SEG group.
        /// </remarks>
        void LBIT()
        {
            uint bitIndex = regs.currentRegisters.A;
            uint wordAddr = (uint)((regs.currentRegisters.X + (bitIndex >> 4)) & 0xFFFF);
            int bitInWord = (int)(bitIndex & 0x0F);
            ushort word = (ushort)cpu.ReadVirtualMemory(wordAddr, PageTable.AlternativePageTable);
            regs.currentRegisters.STS.K = ((word >> bitInWord) & 1) != 0;
        }
        /// <summary>
        /// Loads the single-bit accumulator <c>K</c> with a bit from physical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140511</c> (ND-06.029.1 EN, LBITP). Available on ND-110/CX and ND-120/CX.
        /// Privileged; the physical variant of <see cref="LBIT"/>. Operand registers:
        ///  - <c>T</c> is the bank number.
        ///  - <c>X</c> is the bit-array start word (offset within the bank).
        ///  - <c>A</c> is the bit index.
        /// The physical word is <c>(T &amp; 0xFF) &lt;&lt; 16 | ((X + (A &gt;&gt; 4)) &amp; 0xFFFF)</c>
        /// and the selected bit is <c>A &amp; 0xF</c>.
        /// </remarks>
        void LBITP()
        {
            uint bitIndex = regs.currentRegisters.A;
            uint bank = (uint)(regs.currentRegisters.T & 0xFF);
            uint wordOffset = (uint)((regs.currentRegisters.X + (bitIndex >> 4)) & 0xFFFF);
            uint physAddr = (bank << 16) | wordOffset;
            int bitInWord = (int)(bitIndex & 0x0F);
            ushort word = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
            regs.currentRegisters.STS.K = ((word >> bitInWord) & 1) != 0;
        }
        /// <summary>
        /// Loads the <c>A</c> register with a byte from physical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140514</c> (ND-06.029.1 EN, LBYTP). Available on ND-110/CX and ND-120/CX.
        /// Privileged; the physical variant of <see cref="LBYT"/>. Operand registers:
        ///  - <c>D</c> is the bank number.
        ///  - <c>T</c> is the byte-array start word.
        ///  - <c>X</c> is the byte index within the array.
        /// The physical word is <c>(D &amp; 0xFF) &lt;&lt; 16 | ((T + (X &gt;&gt; 1)) &amp; 0xFFFF)</c>;
        /// an even <c>X</c> selects the high (MSB) byte, an odd <c>X</c> the low (LSB) byte (ND
        /// big-endian order, as in <see cref="LBYT"/>).
        /// </remarks>
        void LBYTP()
        {
            uint bank = (uint)(regs.currentRegisters.D & 0xFF);
            uint wordOffset = (uint)((regs.currentRegisters.T + (regs.currentRegisters.X >> 1)) & 0xFFFF);
            uint physAddr = (bank << 16) | wordOffset;
            ushort memval = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
            if ((regs.currentRegisters.X & 1) != 0)
                regs.currentRegisters.A = (ushort)(memval & 0xFF);         // odd byte -> low
            else
                regs.currentRegisters.A = (ushort)((memval >> 8) & 0xFF);  // even byte -> high
        }
        /// <summary>
        /// Loads the <c>X</c> register from the core-map bank (CMBUK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140705</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, LXCB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The core map is indexed by <c>X</c> (the physical page number), NOT B: the
        /// effective address is <c>X + &#916;</c> and the physical word is <c>CMBUK &lt;&lt; 16 | ((X + &#916;) &amp;
        /// 0xFFFF)</c>, where &#916; is the 3-bit displacement (verified against the RASK microcode oracle).
        /// </remarks>
        void LXCB()
        {
            regs.currentRegisters.X = (ushort)cpu.ReadPhysicalMemory(BankGroupPhysAddr(regs.CMBUK, regs.currentRegisters.X), true);
        }
        /// <summary>
        /// Loads the <c>X</c> register from the segment-table bank (STBNK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140704</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, LXSB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The effective address is <c>B + &#916;</c>, where &#916; is the instruction's
        /// 3-bit displacement; the operation reads the physical word at <c>STBNK &lt;&lt; 16 | ((B + &#916;) &amp; 0xFFFF)</c> into <c>X</c>.
        /// </remarks>
        void LXSB()
        {
            regs.currentRegisters.X = (ushort)cpu.ReadPhysicalMemory(BankGroupPhysAddr(regs.STBNK, regs.currentRegisters.B), true);
        }
        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        /// <summary>
        /// Loads the <c>A</c> register with a physical memory word, bypassing cache.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140517</c> (ND-06.029.1 EN, RDUSP). Available on ND-110/CX and ND-120/CX.
        /// Privileged; the physical variant of <see cref="RDUS"/>. Operand registers:
        ///  - <c>T</c> is the bank number.
        ///  - <c>X</c> is the address within the bank.
        /// Reads the word at <c>(T &amp; 0xFF) &lt;&lt; 16 | (X &amp; 0xFFFF)</c> into <c>A</c>, always
        /// from memory (never cache; cache is not modelled).
        /// </remarks>
        void RDUSP()
        {
            uint bank = (uint)(regs.currentRegisters.T & 0xFF);
            uint offset = (uint)(regs.currentRegisters.X & 0xFFFF);
            uint physAddr = (bank << 16) | offset;
            regs.currentRegisters.A = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
        }
        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        /// <summary>
        /// Removes a page's core-map entry from its segment's page list.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140503</c> (ND-06.029.1 EN, REMPL). Available on ND-110/CX and ND-120/CX.
        /// Privileged; atomic (no loop, normal P+1 return). The only operand register is <c>X</c> = base
        /// word of the page's core-map entry (in the core-map bank <c>CMBUK</c>); the segment and links are
        /// recovered from the entry's own words plus the <c>STBNK</c>/<c>STSRT</c> globals. The forward link
        /// is at <c>X</c> and the back link (or anchor marker) at <c>X+1</c>. A marker (low 2 bits set) means
        /// this is the segment's tail, so the segment head at <c>STBNK[(STSRT + 2*marker) | 7]</c> (= B+7) is
        /// set to the successor; otherwise the predecessor's forward link is set to the successor. The
        /// successor's back link inherits the predecessor/marker, and the removed entry's links are zeroed.
        /// Faithful to RASK microcode REMP1 (ND-110-RASK.LISTING.TXT 10463-10527); validated against the
        /// microcode oracle.
        /// </remarks>
        void REMPL()
        {
            uint stbnk = (uint)(regs.STBNK & 0xFF) << 16;
            uint cmbnk = (uint)(regs.CMBUK & 0xFF) << 16;
            ushort X = regs.currentRegisters.X;

            // 004502-004507: R1 := successor (CMBUK[X]); R2 := back link / anchor marker (CMBUK[X+1]).
            ushort R1 = (ushort)cpu.ReadPhysicalMemory(cmbnk | X, true);
            ushort R2 = (ushort)cpu.ReadPhysicalMemory(cmbnk | (uint)((X + 1) & 0xFFFF), true);

            bool tail = (R2 & 3) != 0;
            bool skipInherit;
            if (tail)
            {
                // 004514-004520 (REMP2, tail page): the back link is the anchor marker; the segment head
                // slot is STBNK[(STSRT + 2*marker) | 7] (== B+7). Set it to the successor.
                uint headOff = (uint)(((regs.STSRT + 2 * R2) | 7) & 0xFFFF);
                cpu.WritePhysicalMemory(stbnk | headOff, R1, true);
                skipInherit = (R1 == 0);
            }
            else
            {
                // 004512-004513 (middle page): predecessor.next := successor (executes even if R2==0).
                cpu.WritePhysicalMemory(cmbnk | R2, R1, true);
                // 004512 names COND,F=0 while the ALU carries R2, but the condition is latched one micro
                // cycle late (the documented condition-detection delay), so what REMP3's CONDENABL at
                // 004521 actually sees is the ALU output of 004513 - "A,R1 ALUF,PASSA" - the SUCCESSOR.
                // The skip therefore depends on R1 on this path too, exactly as on the tail path. Measured
                // on the micro code oracle 2026-10-28 (REMPL_RemoveFirstAndMiddlePage_MatchesMicrocode):
                // removing the last page of a two-page list (R1 = 0, R2 = 0x80) the oracle made NO inherit
                // write, while "R2 == 0" here wrote R2 into physical word 1 of the core-map bank - a stray
                // store into low memory on every removal of a list's last-but-not-only page.
                skipInherit = (R1 == 0);
            }

            // 004521-004523 (REMP3): unless the successor is nil, successor.prev := R2 (predecessor/marker).
            if (!skipInherit)
                cpu.WritePhysicalMemory(cmbnk | (uint)((R1 + 1) & 0xFFFF), R2, true);

            // 004524-004527 (REMP4): zero the removed entry's forward and back links.
            cpu.WritePhysicalMemory(cmbnk | X, 0, true);
            cpu.WritePhysicalMemory(cmbnk | (uint)((X + 1) & 0xFFFF), 0, true);
        }
        /// <summary>
        /// 
        /// Code: nnn nnn
        /// Format: 
        ///
        /// Affected: (?)
        /// </summary>

        /// <summary>
        /// Enters a reentrant segment's pages into the page tables (SINTRAN III support).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140507</c> (ND-06.029.1 EN, REPT). Available on ND-110/CX and ND-120/CX.
        /// Privileged. Identical to <see cref="ENPT"/> except it masks BOTH bit 15 and bit 11 out of the
        /// descriptor word (mask <c>073777</c>) - marking the entered pages reentrant. See
        /// <see cref="EnterPageTable"/>. Faithful to RASK microcode REPK1/REPK2 (ND-110-RASK.LISTING.TXT
        /// 10640-10704); validated against the microcode oracle.
        /// </remarks>
        void REPT()
        {
            EnterPageTable(0x77FF);   // R4 = 073777 octal - clears bits 15 and 11
        }
        /// <summary>
        /// Stores the <c>A</c> register into the core-map bank (CMBUK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140703</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, SACB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The core map is indexed by <c>X</c> (the physical page number), NOT B: the
        /// effective address is <c>X + &#916;</c> and the physical word is <c>CMBUK &lt;&lt; 16 | ((X + &#916;) &amp;
        /// 0xFFFF)</c>, where &#916; is the 3-bit displacement (verified against the RASK microcode oracle).
        /// </remarks>
        void SACB()
        {
            cpu.WritePhysicalMemory(BankGroupPhysAddr(regs.CMBUK, regs.currentRegisters.X), (ushort)regs.currentRegisters.A, true);
        }
        /// <summary>
        /// Stores the <c>A</c> register into the segment-table bank (STBNK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140701</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, SASB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The effective address is <c>B + &#916;</c>, where &#916; is the instruction's
        /// 3-bit displacement; the operation writes <c>A</c> to the physical word at <c>STBNK &lt;&lt; 16 | ((B + &#916;) &amp; 0xFFFF)</c>.
        /// </remarks>
        void SASB()
        {
            cpu.WritePhysicalMemory(BankGroupPhysAddr(regs.STBNK, regs.currentRegisters.B), (ushort)regs.currentRegisters.A, true);
        }
        /// <summary>
        /// Stores the single-bit accumulator <c>K</c> into a bit in logical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140512</c> (ND-06.029.1 EN, SBIT). Available on ND-110/CX and ND-120/CX.
        /// Operand registers <c>X</c> (bit-array start word) and <c>A</c> (bit index); the target
        /// word is <c>X + (A &gt;&gt; 4)</c> and the bit is <c>A &amp; 0xF</c>. Read-modify-write via
        /// the alternative page table.
        /// </remarks>
        void SBIT()
        {
            uint bitIndex = regs.currentRegisters.A;
            uint wordAddr = (uint)((regs.currentRegisters.X + (bitIndex >> 4)) & 0xFFFF);
            int bitInWord = (int)(bitIndex & 0x0F);
            ushort word = (ushort)cpu.ReadVirtualMemory(wordAddr, PageTable.AlternativePageTable);
            if (regs.currentRegisters.STS.K)
                word |= (ushort)(1 << bitInWord);
            else
                word &= (ushort)~(1 << bitInWord);
            cpu.WriteVirtualMemory(wordAddr, word, PageTable.AlternativePageTable);
        }
        /// <summary>
        /// Stores the single-bit accumulator <c>K</c> into a bit in physical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140513</c> (ND-06.029.1 EN, SBITP). Available on ND-110/CX and ND-120/CX.
        /// Privileged; the physical variant of <see cref="SBIT"/>. Operand registers <c>T</c> (bank),
        /// <c>X</c> (bit-array start word) and <c>A</c> (bit index); read-modify-write of the word at
        /// <c>(T &amp; 0xFF) &lt;&lt; 16 | ((X + (A &gt;&gt; 4)) &amp; 0xFFFF)</c>.
        /// </remarks>
        void SBITP()
        {
            uint bitIndex = regs.currentRegisters.A;
            uint bank = (uint)(regs.currentRegisters.T & 0xFF);
            uint wordOffset = (uint)((regs.currentRegisters.X + (bitIndex >> 4)) & 0xFFFF);
            uint physAddr = (bank << 16) | wordOffset;
            int bitInWord = (int)(bitIndex & 0x0F);
            ushort word = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
            if (regs.currentRegisters.STS.K)
                word |= (ushort)(1 << bitInWord);
            else
                word &= (ushort)~(1 << bitInWord);
            cpu.WritePhysicalMemory(physAddr, word, true);
        }
        /// <summary>
        /// Stores the low byte of <c>A</c> into physical memory.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140515</c> (ND-06.029.1 EN, SBYTP). Available on ND-110/CX and ND-120/CX.
        /// Privileged; the physical variant of <see cref="SBYT"/>. Operand registers <c>D</c> (bank),
        /// <c>T</c> (byte-array start word) and <c>X</c> (byte index). Read-modify-write of the word at
        /// <c>(D &amp; 0xFF) &lt;&lt; 16 | ((T + (X &gt;&gt; 1)) &amp; 0xFFFF)</c>; even <c>X</c> = high byte,
        /// odd <c>X</c> = low byte.
        /// </remarks>
        void SBYTP()
        {
            uint bank = (uint)(regs.currentRegisters.D & 0xFF);
            uint wordOffset = (uint)((regs.currentRegisters.T + (regs.currentRegisters.X >> 1)) & 0xFFFF);
            uint physAddr = (bank << 16) | wordOffset;
            ushort memval = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
            byte b = (byte)(regs.currentRegisters.A & 0xFF);
            if ((regs.currentRegisters.X & 1) != 0)
                memval = (ushort)((memval & 0xFF00) | b);          // odd byte -> low
            else
                memval = (ushort)((memval & 0x00FF) | (b << 8));   // even byte -> high
            cpu.WritePhysicalMemory(physAddr, memval, true);
        }

        /// <summary>
        /// SETPT
        /// 
        /// Code: 140 300
        /// Format: SETPT n
        ///
        /// Affected: (?)
        /// </summary>

        void SETPT()
        {

            /*
			OPCODE 140300 : SETPT

			SETPT: JXZ * 10			% FINISHED
			LDDTX 20 
			BSET ZRO 130 DA 		% PGU-BIT *
			LDBTX 10 
			177777					% OLD BUG IN LDBTX
			STD ,B					% ALWAYS INSIDE PAGE TABLE *
			LDXTX 00
			JMP *—7 

			*/

            // Faithful to the RASK SEPT1 body (ND-110-RASK.LISTING.TXT 9296-9330, SEPT1 004056-004070), which
            // is the same PATA2 chain walk CLEPT/CLEPU use: every pass reads the next-node pointer at [X]
            // FIRST (PATA2 004121-004123), and the X == 0 pass still performs that read and loads X from
            // it. For a node: [X+1] -> B = 0177000 | 2*index (004124-004130), A := [X+2] (004057-004060,
            // PATA4), D := [X+3] (004061-004063), A's PGU bit (bit 11, R7 = BMG 013) is cleared (004065
            // MASKAB) and the pair is written through the alternative page table (004065, 004067).
            //
            // The ND-100 macro version above read the words in the order 020, 010, 000 and reported the
            // loop COUNT in X. The micro code reads them 000, 010, 020, 030 and leaves X = the word at [X]
            // of the terminating pass - normally word 0 of bank T. Measured on the micro code 2026-10-28
            // (vectors SETPT/one_node: X = 0 after one node; SETPT/node_wraps_bank: X = 3 = word 0's
            // content). The count reading came from INSTRUCTION-VERIFY's SEGMENTS area, where word 0 of
            // the bank happened to hold that number.
            while (true)
            {
                // 004121-004122 (PATA2): the next-node pointer at [X] (physical, bank T).
                ushort nextX = (ushort)ReadEL(calcEL(0));
                // 004123: X == 0 ends the walk; X is loaded from [X] on this final pass too.
                if (regs.currentRegisters.X == 0)
                {
                    regs.currentRegisters.X = nextX;
                    break;
                }
                // 004124-004130 (LDBTX 10): page index at [X+1] -> entry address B = 0177000 | (2*index).
                uint idx = ReadEL(calcEL(1));
                regs.currentRegisters.B = (ushort)(((idx + idx) & 0xFFFF) | 0xFE00); // 177000
                // 004057-004063 (LDDTX 20): A := [X+2], D := [X+3].
                regs.currentRegisters.A = (ushort)ReadEL(calcEL(2));
                regs.currentRegisters.D = (ushort)ReadEL(calcEL(3));
                // 004065 (BSET ZRO 130 DA): clear the PGU bit, bit 11 (013 octal), in A.
                regs.currentRegisters.A = clearBit((ushort)regs.currentRegisters.A, 0x0b);
                // 004065 / 004067 (STD ,B): the pair goes into the page table through the alternative page table.
                uint entry = (uint)regs.currentRegisters.B & 0xFFFF;
                cpu.WriteVirtualMemory(entry, (ushort)regs.currentRegisters.A, PageTable.AlternativePageTable);
                cpu.WriteVirtualMemory((entry + 1) & 0xFFFF, (ushort)regs.currentRegisters.D, PageTable.AlternativePageTable);
                // Advance to the next node (X := [X], already read at the top of this pass).
                regs.currentRegisters.X = nextX;
            }
        }
        /// <summary>
        /// Stores zero into the core-map bank (CMBUK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140707</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, SZCB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The core map is indexed by <c>X</c> (the physical page number), NOT B: the
        /// effective address is <c>X + &#916;</c> and the physical word is <c>CMBUK &lt;&lt; 16 | ((X + &#916;) &amp;
        /// 0xFFFF)</c>, where &#916; is the 3-bit displacement (verified against the RASK microcode oracle).
        /// </remarks>
        void SZCB()
        {
            cpu.WritePhysicalMemory(BankGroupPhysAddr(regs.CMBUK, regs.currentRegisters.X), 0, true);
        }
        /// <summary>
        /// Stores zero into the segment-table bank (STBNK).
        /// </summary>
        /// <remarks>
        /// Octal code <c>140706</c> plus (&#916; &lt;&lt; 3) (ND-06.029.1 EN, SZSB). Available on ND-110/CX and
        /// ND-120/CX. Privileged. The effective address is <c>B + &#916;</c>, where &#916; is the instruction's
        /// 3-bit displacement; the operation writes <c>0</c> to the physical word at <c>STBNK &lt;&lt; 16 | ((B + &#916;) &amp; 0xFFFF)</c>.
        /// </remarks>
        void SZSB()
        {
            cpu.WritePhysicalMemory(BankGroupPhysAddr(regs.STBNK, regs.currentRegisters.B), 0, true);
        }

        /// <summary>
        /// Atomically reads a physical memory word into <c>A</c> and writes all-ones back.
        /// </summary>
        /// <remarks>
        /// Octal code <c>140516</c> (ND-06.029.1 EN, TSETP). Available on ND-110/CX and ND-120/CX.
        /// Privileged test-and-set for processor synchronisation. Operand registers:
        ///  - <c>T</c> is the bank number.
        ///  - <c>X</c> is the address within the bank.
        /// The word at <c>(T &amp; 0xFF) &lt;&lt; 16 | (X &amp; 0xFFFF)</c> is loaded into <c>A</c> and the
        /// location is simultaneously written with <c>0xFFFF</c> (all ones). The read is always from
        /// memory and the write never reaches cache. Unlike the logical TSET there is no page-table
        /// side-effect (physical access bypasses paging).
        /// </remarks>
        void TSETP()
        {
            uint bank = (uint)(regs.currentRegisters.T & 0xFF);
            uint offset = (uint)(regs.currentRegisters.X & 0xFFFF);
            uint physAddr = (bank << 16) | offset;
            // Under the test-and-set lock, for the reason given at TSET: SLOCK uses this
            // instruction on a Rask CPU (CC-P2-N500.NPL 023666).
            lock (RetroCore.SystemBus.Memory.RAM.AnyTestAndSetLock)
            {
                regs.currentRegisters.A = (ushort)cpu.ReadPhysicalMemory(physAddr, true);
                cpu.WritePhysicalMemory(physAddr, 0xFFFF, true);
            }
        }


        /// <summary>
        /// RGLOB
        /// Examine global pointers
        /// 
        /// Code: 140501
        /// 
        /// Initialize global pointers.
        /// (T) &lt;=  bank number of segment table (STBNK)
        /// (A) &lt;= start address within bank(STSRT) &lt;=  must be divisible by 8
        /// (D) &lt;= bank number of core map table(CMBUK)
        /// </summary>
        /// Reference ND-06.026.1 EN, Page 196 (ND-110 Functional Description)
        void RGLOB()
        {
            regs.currentRegisters.T = regs.STBNK;
            regs.currentRegisters.A = regs.STSRT;
            regs.currentRegisters.D = regs.CMBUK;
        }


        /// <summary>
        /// WGLOB
        ///
        /// Octal code: 140500
        /// 
        /// Initialize global pointers.
        /// (T) =&gt;  bank number of segment table (STBNK)
        /// (A) =&gt;  start address within bank(STSRT) &lt;=  must be divisible by 8
        /// (D) =&gt;  bank number of core map table(CMBUK)
        /// </summary>
        /// Reference ND-06.026.1 EN, Page 196 (ND-110 Functional Description)
        void WGLOB()
        {
            regs.STBNK = regs.currentRegisters.T;
            regs.STSRT = regs.currentRegisters.A;
            regs.CMBUK = regs.currentRegisters.D;

        }
        #endregion ND-110 Specific - INSTRUCTIONS TO SPEED UP SINTRAN III SEGMENT HANDLING *  THE INSTRUCTION GROUP 'S3SEG‘ OPCODE 1403XX
    }
}
