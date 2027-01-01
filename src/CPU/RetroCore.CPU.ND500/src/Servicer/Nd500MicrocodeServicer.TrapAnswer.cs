//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.CPU.ND500.Servicer
{
    // What is written into the message of a process that stopped for a trap: the head, and the details for each kind of trap.
    public sealed partial class Nd500MicrocodeServicer
    {
        /// <summary>Writes why the process stopped, where, and with which trap.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="trapNumber">Number of the trap.</param>
        /// <param name="trappingPc">Address of the instruction that trapped.</param>
        /// <param name="restartPc">Address where the process goes on.</param>
        /// <param name="trapAddress">The address it failed on.</param>
        private void WriteTrapRecordHead(uint msgBase, ushort trapNumber, uint trappingPc, uint restartPc, uint trapAddress)
        {
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.STOPR * 2), 2); // TRAPCODE

            // Trapping P -> HW 0o12-0o13, restart P -> HW 0o14-0o15. TRAP_GEN1C copies two different words (ND-5000 013514B and 013516B, saved by
            // 013237B and 013240B); the page fault, TRAP_GEN4B [V], width [D], writes one P twice, from where this was first taken.
            // ND-500: words 224B and 240B of the record (011274B, 011276B).
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.NUMPA * 2), (ushort)(trappingPc >> 16));
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MCNO * 2), (ushort)(trappingPc & 0xFFFF));
            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.MSWMC * 2), (ushort)(restartPc >> 16));
            host.WriteNd100Word(msgBase + (uint)((N5MessageOffsets.MSWMC + 1) * 2), (ushort)(restartPc & 0xFFFF));

            host.WriteNd100Word(msgBase + (uint)(N5MessageOffsets.TRAPN * 2), trapNumber);

            // DIAGNOSTIC: WE are the only thing that can tell SINTRAN the ND-500 trapped, so when
            // the console prints a trap report the first question is always "did we post one, and
            // with what number". Without this the answer has to be inferred from SINTRAN's own
            // decode, which is exactly how a phantom trap gets mistaken for a real one.
            TrapStopsPosted++;
            LastTrapNumber = trapNumber;
            LastTrapPc = trappingPc;
            LastTrapAddress = trapAddress;
        }

        /// <summary>ND-500: writes the details of a page fault.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="trappingPc">Address of the instruction that trapped.</param>
        /// <param name="trapAddress">The address it failed on.</param>
        /// <param name="mmsStatus">Status word of the memory management.</param>
        /// <param name="physicalSegment">The physical segment.</param>
        private void WriteNd500PageFault(uint msgBase, uint trappingPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
        {
            // ND500 46B page fault (011314-011316): fault LA @ 0o17-0o20,
            // phys segment @ 0o21 with the 12-bit mask 7777B (DCINHLL-based,
            // one bit narrower than B30's CAP mask), composed status ONE
            // halfword @ 0o22 = TRAPINF<<8 | subtype. HW 0o23 is NOT written.
            host.WriteNd100Word(msgBase + 0x0F * 2, (ushort)(trapAddress >> 16));
            host.WriteNd100Word(msgBase + 0x10 * 2, (ushort)(trapAddress & 0xFFFF));
            host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(physicalSegment & 0x0FFF));
            // Subtype byte only: the ND500 subtype enumeration (codes
            // 6/7/10B data-side, +100B = bit 6 = program side, built at
            // CS 011140-011145) is a DIFFERENT code set than the MMWHERE
            // nibble this emulator latches (0xD/0xE/0xF). Bit 6 (program)
            // aligns exactly; the low-code mapping is uncarved, so the
            // TRAPINF high byte stays 0 and the low byte carries the
            // latched MMWHERE+MMINST - partial value, correct slot [INFERRED].
            // TRANSLATE THE FAULT KIND INTO THE ND500 SUBTYPE ENUMERATION.
            //
            // This slot used to carry `mmsStatus & 0xFF` raw, i.e. THIS emulator's MMWHERE
            // nibble (0xD zero-PST, 0xE zero-1st-level-PTE, 0xF zero-2nd-level-PTE). Those
            // are not ND500 subtype codes, so SINTRAN was handed a value that names no
            // fault kind it knows.
            //
            // CARVED from the ND500 store (CONT-STORE-10611, 8192 x 18 bytes) at the
            // subtype builder 011140-011145 - last byte of each 144-bit word is the
            // constant OR'd into AM#27:
            //   011140: 06   011143: 46   (= 106B)
            //   011141: 07   011144: 47   (= 107B)
            //   011142: 08   011145: 48   (= 110B)
            // So: data-side 6/7/10B, instruction-side +100B, and the +100B IS bit 6
            // (0x06 | 0x40 = 0x46). Matches CARVE-ANSWER-ND500-TRAPWRITER-S2-CONTROL-
            // 2026-08-11 section 2.4. [V - read out of the real image]
            //
            // Our MM_INST is already 0x40, so the side bit needs no translation - only the
            // low nibble does.
            //
            // WHICH NIBBLE MAPS TO WHICH CODE IS *NOT* CARVED. [D]
            // The three builder words are adjacent and our three fault kinds fall in the
            // same escalating order (PST -> 1st level -> 2nd level), which is suggestive
            // and nothing more - "adjacency is not dispatch" has produced a wrong answer on
            // this project before. Naming the branches that reach 011140/011141/011142
            // would settle it and needs the ND500 144-bit field definitions, which we do
            // not have (the field JSON we have is the 128-bit B30 word).
            //
            // It is an experiment because the outcome is informative either way: SINTRAN
            // either starts mapping the faulted page or it does not.
            // 2026-08-25: THE BRANCHES THAT REACH 011140/011141/011142 ARE NOW READ.
            // The "we do not have the ND500 field definitions" note above is stale -
            // CONT-STORE-10611.LISTING.TXT disassembles the ND500 144-bit word losslessly,
            // so the selector is directly readable. What it says:
            //
            //   011126/ AND DSTS0   BM#4   COND,MZRO NEXT SET ;
            //   011127/ AND DCINHLL BM#27  C,SEQ JMP  F,NEXT 11140  = code 6
            //   011130/ AND DCINHLL BM#6   C,SEQ NEXT F,JMP  11141  = code 7
            //   011131/                    C,SEQ JMP  F,NEXT 11142  = code 10B
            //   (011133-011137 mirror it for the instruction side: 106B/107B/110B)
            //
            // MIND THE ONE-WORD CONDITION DELAY - each branch tests the word BEFORE it.
            // ND-05.012.01 (Micro Program Guide) p.834 on C,SEQ: "Result of a condition set in
            // a PRECEDING micro instruction ... determines true or false sequence when C,SEQ is
            // used. When delayed sequence (C,SEQD) is used, the test condition may be set in
            // CURRENT or a preceding micro instruction." All three words here use plain C,SEQ,
            // so the condition is the preceding word's, never their own. Pairing each AND with
            // the branch in its own word is the naive reading and it is WRONG - it also leaves
            // 011126 and 011133 as dead words whose flags nobody consumes, which in a
            // hand-written 8K store is not credible. Shifted, every word is consumed once:
            //
            //   code 6   / 106B  <- DSTS0 / ISTS0 bit 4   (a STATUS register)
            //   code 7   / 107B  <- DCINHLL / ICINHLL bit 27
            //   code 10B / 110B  <- DCINHLL / ICINHLL bit 6
            //
            // Either way the load-bearing conclusion is the same and is not in doubt: the
            // subtype is a function of REGISTER BITS, NOT of which page-table level came back
            // zero. The old "escalating order is suggestive" guess mapped our MMWHERE nibble
            // onto codes the hardware derives from unrelated state; that it worked for three of
            // four cases was luck. (Name caution, still standing: ND-30.013.02 defines
            // DCINHLL/ICINHLL as 14-bit CACHE-INHIBIT PAGE LIMIT registers, so the label on the
            // 7-vs-10B selector is not trusted. Under the shifted reading code 6 comes from
            // DSTS0 bit 4, which IS a plausible fault-status register.)
            //
            // WHO SETS THESE BITS: NOBODY IN THE STORE. A sweep of all 8192 words, separating
            // the DEST field from the SOURCE field, finds ZERO writers for every one of them -
            // DSTS0 0/2 refs as dest, ISTS0 0/2, DCINHLL 0/9, ICINHLL 0/6, TRAPINF 0/14. The
            // microcode only ever READS them, so they are HARDWARE-SUPPLIED inputs composed by
            // the memory-management hardware and presented at fault time. (Anchor the pattern
            // to the field when checking this: a bare "D,DSTS0" also matches the tail of the
            // SOURCE spelling "A,XD,DSTS0" and reports two writers where there are none.) [V]
            //
            // WHY THE ARM MATTERS - IT IS NOT A REPORT FORMAT, IT IS WHICH ENGINE RUNS. [V]
            // 011170 (codes 6/7) and its mirror 011213 do exactly one thing: marshal a full
            // report, gathering DSTS0/DRADDR/LARG/DSTS1/DSTS2 into AL#30-34 for the ND-100.
            // 011146 (code 10B) is a different routine that pre-checks S2 bit 0, TE, S1 and
            // bit 31, tests the side bit at 011154, and can reach 011232 - whose DESTINATION is
            // TRAPCLR, the microcode CLEARING THE TRAP AND RESUMING with nothing sent to the
            // ND-100 at all. TRAPCLR is NOT reachable from 011170.
            // So sending a demand-page fault down the 6 arm asks for a status report to be
            // built for a condition that arm has no resolution path for: the fault gets
            // DESCRIBED and never FIXED. That is precisely the observed failure - same page
            // refaulting forever with the PC frozen. This change routes it to the arm that can
            // actually resolve it. ([D] for the precise semantics of 011146's local exits -
            // branch structure read, not simulated.)
            //
            // THE DURABLE FIX, NOT DONE HERE: because the subtype picks the ENGINE, a hardcoded
            // subtype is a standing guess about which engine should run for every future fault
            // kind. It is right for zero-PST now. Composing the hardware bits above and letting
            // the microcode's own selector choose is the version that keeps being right.
            //
            // ── 2026-09-28: THE NAME CAUTION ABOVE IS RESOLVED, AND TWO OF THE THREE SELECTOR
            // INPUTS ARE ALREADY MODELLED. That makes the durable fix a good deal closer than
            // this comment implies.
            //
            // DCINHLL/ICINHLL is an ALIAS for the MM STATUS word on this machine, not a
            // cache-inhibit limit register. Appendix A's own alias row reads "ICINHLL / IMM
            // STATUS", and CpuND500UC.ReadA implements 631B/651B by returning Imm.Sts / Dmm.Sts
            // (see AselXdIcInhLl / AselXdDcInhLl). So the selector bits resolve as:
            //
            //   code 6   <- DSTS0 bit 4   = MWTR, and MmsChannel.Sts0 already computes exactly
            //                               that: (Sts & StsMwtr) != 0 ? 1u << 4 : 0u
            //   code 10B <- DMSTS bit 6   = TSEF, "1 = TSB-fault" (NEC-01 §3.17.8.2) - modelled,
            //                               documented, and set by LatchFault on every TSB miss
            //   code 7   <- DMSTS bit 27  = the ONLY unknown. NEC-01's table stops at bit 26
            //                               (TSQ0-2), so bit 27 is undocumented in what we have.
            //
            // And the resolution semantics line up with that reading: the arm selected by TSEF
            // (10B) is the one that can reach TRAPCLR and RESUME - which is exactly the
            // resolvable demand-page case - while the arm selected by a plain locked MM trap (6)
            // is the one that only builds a report. The mapping is not arbitrary.
            //
            // NOT IMPLEMENTED HERE, deliberately: composing the selector changes which microcode
            // arm services a fault, on the env-gated boot path, and MWTR is set for every MM trap
            // (it is the OR of bits 6,7,9,10,23) - so whether TSEF should WIN over MWTR when both
            // stand is a priority question this note does not settle. Carve bit 27 and the
            // priority together; two of the three inputs are waiting.
            //
            // The continuations differ, and that is the actionable part:
            //   data 6 and 7  -> 011170  } gather DSTS0/DRADDR/LARG into AL#30-33
            //   inst 106/107/110 -> 011211 } = build a FULL fault report
            //   data 10B      -> 011146    = a different, shorter routine (S2 bit 0, SARG/TE/S1)
            //
            // AN EXPERIMENT WAS RUN HERE AND REVERTED - DO NOT RE-RUN IT. [2026-08-25]
            //
            // On the data side this mapping was changed D -> 10B, on the argument that
            // "data-side 6 is never serviced". BOTH the argument and the change are dead:
            //
            //  - THE ARGUMENT WAS FALSE. The full fault census of a PASSING cpu-stat run shows
            //    one data-side code-D fault on EACH of psn 12, 13 and 14, every one serviced
            //    and followed by code-F faults on that segment (which can only happen once the
            //    PST entry exists). Subtype 6 is serviced fine. The claim came from reading a
            //    truncated  in which those single-instance rows fell
            //    below the cut.
            //  - THE CHANGE WAS UNNECESSARY. The real defect was ONE INSTRUCTION RAISING MANY
            //    PAGE FAULTS (see the guard in CpuND500.MMU.cs TriggerPageFault). With that
            //    guard in place and this mapping back at 6, LED-FORTRAN-A01 produces an
            //    IDENTICAL fault census and reaches exactly the same point. Measured both ways.
            //
            // Why 6 looked guilty: LED's INIT raised 16 faults for one instruction and drowned
            // the swapper, while cpu-stat's instructions raised one each. The subtype was never
            // the discriminator - the fault COUNT was.
            uint where = mmsStatus & 0x0Fu;                 // MMWHERE nibble
            uint sideBit = mmsStatus & 0x40u;               // MM_INST - already ND500 bit 6
            bool isInstructionSide = sideBit != 0;
            // The MMWHERE -> subtype mapping lives in Nd500PageFaultSubtype, shared with
            // the DMEMRD/DMEMWR page-fault record (NoteDmemPageFault).
            ushort subtype = Nd500PageFaultSubtype(where);
            // THE WRITE BIT - bit 9 (0x0200) of this status halfword. [V - carved 2026-09-18
            // from the CONSUMER, SWAPPER-K01 page-fault handler idx 10, worker 1000042045]
            //
            // The swapper decides "was this fault a WRITE?" from this very halfword:
            //   1000044233  w test $1000436554        ; status-format select (0 = this, classic, format)
            //   1000044377  h2 getbi r.44,$11         ; request +0o44 = link.22, bit 0o11 = 9
            //   1000044411  w move ...,$1000246414    ; -> the swapper's global write-fault flag
            // (the other format takes bits 31-29 of the 32-bit word and accepts classes 1,2,5,7 -
            // the write classes - so the meaning of the flag is not in doubt.)
            // $1000246414 has ONE reader, 1000022114, directly in front of the MON 377B request
            // whose function cell is 4 = LALLOPAGE "allocate a new page to a file".
            //
            // This slot used to carry subtype|side only, high byte always 0, so EVERY fault was
            // reported as a read. A store into a fresh page of an empty indexed file (CONVERT-DOM's
            // 0-page :DOM output) was therefore handled as a read of a page that does not exist:
            // page-in, no disk block, NO SUCH PAGE - and LALLOPAGE was never requested (measured 0x).
            // mmsStatus bits 31-29 carry the access class composed by the CPU bridge
            // (100 read / 101 write, CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS section 0.4).
            bool isWriteFault = IsWriteAccessClass(mmsStatus);
            ushort writeBit = isWriteFault ? (ushort)0x0200 : (ushort)0;
            host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(subtype | sideBit | writeBit));

            // CENSUS THE RECORD WE JUST POSTED - see PageFaultCensusReport. Recorded here
            // rather than at the MMU fault site on purpose: this is the value SINTRAN
            // actually receives, after the nibble-to-ND500-code mapping. A census taken
            // before the mapping would describe our internal nibble and could not answer
            // the question it exists for.
            string censusKey = "subtype=" + System.Convert.ToString(subtype | sideBit, 8) + "B"
                + " side=" + (isInstructionSide ? "inst" : "data")
                + " where=0x" + where.ToString("X")
                + " psn=" + physicalSegment;
            _pageFaults.Note(censusKey, trapAddress, physicalSegment, (ushort)(subtype | sideBit),
                isInstructionSide, where, trappingPc, isWriteFault);
        }

        /// <summary>ND-500: writes the details of a protect violation.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="trapAddress">The address it failed on.</param>
        /// <param name="mmsStatus">Status word of the memory management.</param>
        private void WriteNd500ProtectViolation(uint msgBase, uint trapAddress, uint mmsStatus)
        {
            // 44B PROTECT VIOLATION. The comment that used to sit here said this
            // emulator's CPU "never posts 44B/51B". It does now - measured on cpu-stat:
            //
            //   TRAP 44B pc=0x08000010 addr=0x0000000C mms=0xA0000008 psn=0
            //
            // a WRITE to segment 0 offset 12 with MM_ZEROCAP (zero capability). That is
            // architecturally correct behaviour, not a phantom: segment 0 really is
            // segment 0 on this machine. The current-segment substitution the manual
            // describes is INERT here - CSEG is never read anywhere in the 8192-word
            // store, 012136B force-zeroes bits 0-4, and the walker takes the segment
            // from the logical address (012075B). [V, ND500-MECHANISM-MODEL.md
            // "SEGMENT 0 - two readings, and both are true"]
            //
            // With no fault parameters written, link.17+ kept whatever stale halfwords
            // the message last held, and SINTRAN printed them faithfully:
            //   "Logical address (failing reference):  0   2600103B"   <- garbage
            // The page-fault class hid this because there P and the failing address
            // happened to be equal; here they differ and the garbage is visible.
            //
            // THE ND500 44B/51B RECORD IS NOT THE B30 ONE. The first attempt here
            // used section 0.3 of CARVE-ANSWER-TRAP-RECORD-OFFSETS-AND-MMS-BITS, whose
            // microwords (013536...) are B30 addresses. CARVE-ANSWER-ND500-TRAPWRITER-
            // S2-CONTROL-2026-08-11 explicitly CORRECTS that: "the trap-dependent area
            // does NOT match B30 - the 'identical layout' inference is corrected".
            // The ND500 writer is at CS 011331 and lays out 7 slots:
            //
            //   17-20  real (physical) address
            //   21-22  LOGICAL address      <- LA lives here, NOT at 17-20
            //   23     DSTS1/2 composite    24  DSTS0
            //   25-26  loop state           27-30  DCINHLL
            //   31     composed status
            //
            // Measured proof of the correction: with the LA written at 17-20 and the
            // MMS word at 21-22, SINTRAN printed the failing reference as "24 10B" -
            // which is 0xA0000008 (the MMS word) decoded as an address, seg 0xA0000008
            // >> 27 = 24B, offset 8 = 10B. It was reading 21-22 as the LA all along.
            //
            // Only the LA and the composed status can be filled: the physical address,
            // DSTS0/1/2, loop state and DCINHLL are hardware registers this emulator
            // does not model. Those slots are written ZERO rather than left holding a
            // previous message's halfwords - a zero reads as "not collected", stale
            // data reads as a measurement, which is exactly how "0 2600103B" appeared.
            host.WriteNd100Word(msgBase + 0x0F * 2, 0); // 17-20 real address
            host.WriteNd100Word(msgBase + 0x10 * 2, 0);
            host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(trapAddress >> 16)); // 21-22 LA
            host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(trapAddress & 0xFFFF));
            host.WriteNd100Word(msgBase + 0x13 * 2, 0); // 23 DSTS1/2
            host.WriteNd100Word(msgBase + 0x14 * 2, 0); // 24 DSTS0
            host.WriteNd100Word(msgBase + 0x15 * 2, 0); // 25-26 loop state
            host.WriteNd100Word(msgBase + 0x16 * 2, 0);
            host.WriteNd100Word(msgBase + 0x17 * 2, 0); // 27-30 DCINHLL
            host.WriteNd100Word(msgBase + 0x18 * 2, 0);
            // 31 composed status - same partial value the 46B path writes: high byte 0
            // (ND500 subtype enumeration uncarved), low byte the latched MMWHERE+MMINST.
            host.WriteNd100Word(msgBase + 0x19 * 2, (ushort)(mmsStatus & 0xFF));
        }

        /// <summary>ND-5000: writes the details of a page fault.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="trappingPc">Address of the instruction that trapped.</param>
        /// <param name="trapAddress">The address it failed on.</param>
        /// <param name="mmsStatus">Status word of the memory management.</param>
        /// <param name="physicalSegment">The physical segment.</param>
        private void WriteNd5000PageFault(uint msgBase, uint trappingPc, uint trapAddress, uint mmsStatus, ushort physicalSegment)
        {
            // Page fault 46B (TRAP_GEN4 layout): physical segment @ 0o21,
            // MMS status @ 0o22-0o23. (PHYS is collected but never written
            // by the real microcode; WR is not read on this path.)
            host.WriteNd100Word(msgBase + 0x11 * 2, physicalSegment);
            host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(mmsStatus >> 16));
            host.WriteNd100Word(msgBase + 0x13 * 2, (ushort)(mmsStatus & 0xFFFF));

            // CENSUS THE ND-5000 RECORD TOO. Added 2026-09-04; before that the census and
            // the ring were incremented ONLY inside the `Generation == ND500` arm above, so
            // on the octobus/ND-5000 lane both read ZERO no matter how many page faults were
            // posted - and the report said "page-fault records posted: 0 - NO 46B records
            // posted at all", which reads as a measurement and is a category error.
            //
            // That zero was quoted as evidence for weeks (BUGS.md B16). A confident 0 from an
            // instrument that cannot see the mechanism is worse than no instrument, because
            // nothing about it looks broken.
            //
            // THE KEY IS DELIBERATELY DIFFERENT FROM THE ND-500 ONE. The ND-500 arm maps the
            // MMWHERE nibble to an ND-500 subtype (D->6, E->7, F->10B) and keys on that. This
            // path writes the RAW MMS status instead - there is no subtype in the B30 record -
            // so keying it as "subtype=" would label a raw nibble with a mapped name and
            // invite exactly the wrong comparison between the two lanes. It says `raw where=`
            // because that is what the ND-5000 report carries.
            uint where5000 = mmsStatus & 0x0Fu;                 // MMWHERE nibble
            uint sideBit5000 = mmsStatus & 0x40u;               // MM_INST
            bool isInstructionSide5000 = sideBit5000 != 0;
            string censusKey5000 = "ND5000 raw where=0x" + where5000.ToString("X")
                + " side=" + (isInstructionSide5000 ? "inst" : "data")
                + " psn=" + physicalSegment;
            // The raw MMS word carries the access class in bits 31-29 (100 read / 101 write);
            // the write classes are 1,2,5,7 - same rule as the ND-500 arm.
            uint accessClass5000 = (mmsStatus >> 29) & 7u;
            bool isWriteFault5000 =
                accessClass5000 == 1 || accessClass5000 == 2 || accessClass5000 == 5 || accessClass5000 == 7;
            // No subtype exists on this path - store the raw nibble with the side bit so the
            // ring cannot be misread as carrying a mapped ND-500 subtype.
            _pageFaults.Note(censusKey5000, trapAddress, physicalSegment, (ushort)(where5000 | sideBit5000),
                isInstructionSide5000, where5000, trappingPc, isWriteFault5000);
        }

        /// <summary>ND-5000: writes the details of every other trap.</summary>
        /// <param name="msgBase">Byte address of the message.</param>
        /// <param name="mmsStatus">Status word of the memory management.</param>
        /// <param name="physicalSegment">The physical segment.</param>
        private void WriteNd5000TrapDetails(uint msgBase, uint mmsStatus, ushort physicalSegment)
        {
            // All other stop traps (TRAP_GEN3+3B/3C layout): MMS status @
            // 0o21-0o22; phys addr @ 0o23-0o24, phys seg @ 0o25, WR @ 0o26,
            // ASTS @ 0o27, BADAP @ 0o30 stay 0 = "not collected" until the
            // CPU exposes them (identities pinned by the SRF record order
            // {STS,LA,PHYS,CAP,WR} + the ND-05.017.01 decoded dump).
            host.WriteNd100Word(msgBase + 0x11 * 2, (ushort)(mmsStatus >> 16));
            host.WriteNd100Word(msgBase + 0x12 * 2, (ushort)(mmsStatus & 0xFFFF));
            host.WriteNd100Word(msgBase + 0x15 * 2, physicalSegment);
        }
    }
}
