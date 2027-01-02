//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// One memory-management channel of the 5012/5013 boards (milestone 6): the
    /// IMM (instruction side) or DMM (data side). Holds the PROCC/DOMR/ADOM/CSEG
    /// registers, the 16-slot scratch file, the MM status word (IMSTS/DMSTS),
    /// the fault latches (LADDR/RADDR) and the translation speed-up buffer, and
    /// performs the logical-to-physical translation of milestone 6.
    /// </summary>
    /// <remarks>
    /// <para>The register-level authority is NEC-01 §3.17.4-3.17.8 (register and
    /// bit tables); the BEHAVIOR is pinned by the microcode's own TSB-miss
    /// walkers (CONT-STORE-10611: data 012067-012207, instruction 012207-012324)
    /// - the hardware only translates and latches; on a TSB miss it raises the
    /// micro trap and the MICROCODE walks the capability/PST/index tables with
    /// paging turned OFF (007606 DPROCC := 0) and writes the TSB entry itself
    /// (D,DTSB / D,ITSB). See docs\TICK-MODEL.md milestone-6 section for the
    /// full pinned model with citations.</para>
    /// <para>The classic table formats (16-bit PST/index entries, 14-bit page
    /// numbers, 12-bit PSN, 6+10+11 address split) are read off the microcode
    /// and DIFFER from ND-05.009.4's general 32-bit layout - the tables in
    /// memory are the MICROCODE's business; this class never reads them.</para>
    /// </remarks>
    public sealed class MmsChannel
    {
        // ----- IMSTS/DMSTS bits (NEC-01 §3.17.8.2) -----
        //
        // ── ONE SOURCE OF TRUTH (2026-09-28). These used to be independent
        // `1u << n` literals, so this file and StatusRegisters.MmsStatus were two tables of the
        // same register's bits, free to drift. They are now DERIVED from that enum, which is the
        // one with the full NEC-01 §3.17.8.2 coverage and a manual citation per bit.
        //
        // They agreed on all ten shared bits when this was checked, so nothing changes today; the
        // point is that nothing CAN diverge tomorrow. The enum additionally defines Pus (3), Wip
        // (4), Used (5) and Tsbc (12), which this file never needed - see the LatchFault note on
        // which of those any microword actually reads.
        //
        // The names stay because they are what the engine reads; only their VALUES now come from
        // one place.

        /// <summary>STS bit 0 PAMT: 1 = normal mode, 0 = ALT mode (locked by TSB fault).</summary>
        public const uint StsPamt = (uint)MmsStatus.Pamt;

        /// <summary>STS bit 1 SMM0: 0 = segment register equals LA bits 31-27.</summary>
        public const uint StsSmm0 = (uint)MmsStatus.Smm0;

        /// <summary>STS bit 2 SMM1: 0 = LA bits 31-27 are zero.</summary>
        public const uint StsSmm1 = (uint)MmsStatus.Smm1;

        /// <summary>STS bit 6 TSEF: 1 = TSB fault (the sorter's 011130/011134 test).</summary>
        public const uint StsTsef = (uint)MmsStatus.Tsef;

        /// <summary>STS bit 7 NEWS: 0 = new segment (LA seg nonzero and != segment register).</summary>
        public const uint StsNews = (uint)MmsStatus.News;

        /// <summary>STS bit 8 MWTR: 1 = MM trap, LOCKED (OR of bits 6,7,9,10,23).</summary>
        public const uint StsMwtr = (uint)MmsStatus.Mwtr;

        /// <summary>STS bit 9 ALTPV: ALT protect violation - an ALT-mode access
        /// through a segment whose capability denies parameter access (milestone
        /// 6b; NEC-01 §3.17.8.2 + §3.17.8.11 CSEG bit 6 "0: Parameter access
        /// permitted").</summary>
        public const uint StsAltPv = (uint)MmsStatus.AltPv;

        /// <summary>STS bit 10 WRPV: write protect violation - a WRITE through a
        /// TSB entry whose write-permit is off (milestone 6b). The permit comes
        /// from the segment CAPABILITY: "The microprogram moves the capability
        /// WPM bit into the TSB WPM-bit" (ND-05.020.01 Table 12, the PRESENT
        /// ND-500/1+2 solution) - the visible vehicle is the walker's DCSEG
        /// write (012135-012137: CSEG bits 7-5 := COMPLEMENT of capability bits
        /// 15-13) right before D,DTSB.</summary>
        public const uint StsWrPv = (uint)MmsStatus.WrPv;

        /// <summary>STS bit 11 PQN: 1 = paging on.</summary>
        public const uint StsPqn = (uint)MmsStatus.Pqn;

        /// <summary>STS bit 13 FAS2A: "Match not found in sequential TSB, if TSB
        /// fault" (NEC-01 §3.17.8.2). REAL since milestone B3 - set on a fault
        /// that consulted the sequential section; it is what steers the real
        /// data walker onto its FAS2 arm (012152B -> 012164B).</summary>
        public const uint StsFas2A = (uint)MmsStatus.Fas2a;

        // ----- IPROCC/DPROCC bits (NEC-01 §3.17.8.8) -----

        /// <summary>PROCC bit 3 PON: paging on.</summary>
        public const uint ProccPon = 1u << 3;

        /// <summary>PROCC bit 4: TSB write mode ("Disable TSB. 1: writing into TSB").</summary>
        public const uint ProccTsbWrite = 1u << 4;

        /// <summary>PROCC bit 5 HX8: TSB part select (the buffer has two identical parts).</summary>
        public const uint ProccHx8 = 1u << 5;

        /// <summary>PROCC bit 6 FAS2: "Enable use of sequential TSB (SNSB)"
        /// (NEC-01 §3.17.8.8). REAL since milestone B3. No SINTRAN-driven
        /// scenario has ever been seen turning it on - the context PROCC image
        /// is the only source - so the FAS2 paths are exercised by injecting the
        /// bit into that image.</summary>
        public const uint ProccFas2 = 1u << 6;

        /// <summary>
        /// One TSB entry: the tag (process/domain/segment/logical page), the
        /// 14-bit physical page and the CAPABILITY-derived permits (milestone
        /// 6b). The permits are composed at D,xTSB time from the CSEG protect
        /// bits the walker just wrote (012135-012137: CSEG bits 7-5 = complement
        /// of capability bits 15-13) - "the microprogram moves the capability
        /// WPM bit into the TSB WPM-bit" (ND-05.020.01 Table 12). Bits 15-14 of
        /// the raw D,xTSB VALUE (the index entry's mode bits riding along,
        /// 012231-012232 -> 012154) are stored for diagnostics but are NOT the
        /// enforcement home - the classic TSB holds "14-bit page addresses"
        /// (NEC-01 §3.17.8.13); INFERRED item 36 revised as item 40.
        /// </summary>
        public struct TsbEntry
        {
            /// <summary>
            /// Entry holds a valid mapping: written since the last clear (USED).
            /// </summary>
            public bool Valid;

            /// <summary>Packed tag: proc(3) | dom(8)&lt;&lt;3 | seg(5)&lt;&lt;11 | laPage(16)&lt;&lt;16.</summary>
            public uint Tag;

            /// <summary>14-bit physical page number.</summary>
            public ushort Page;

            /// <summary>Raw bits 15-14 of the D,xTSB value (the last-level index
            /// entry's top bits riding along - diagnostics only, NOT enforced).</summary>
            public byte Permit;

            /// <summary>Write permitted - capability bit 15 (WPM), via NOT CSEG
            /// bit 7 at TSB-write time ("0: Write permitted", NEC-01 §3.17.8.11).
            /// A write through an entry with this off raises WRPV.</summary>
            public bool WritePermit;

            /// <summary>Parameter (ALT) access permitted - capability bit 14,
            /// via NOT CSEG bit 6 ("0: Parameter access permitted"). An ALT-mode
            /// access with this off raises ALTPV.</summary>
            public bool ParamPermit;
        }

        /// <summary>True for the IMM (instruction) side - selects the S2 failure
        /// bit (8 vs 9) and the TRAPINF bit (4 vs 0).</summary>
        public readonly bool IsInstructionSide;

        /// <summary>Process control register (IPROCC/DPROCC, 8 bits).</summary>
        public uint Procc;

        /// <summary>Main domain register (IDOMR/DDOMR, 8 bits).</summary>
        public uint Domr;

        /// <summary>Alternative domain register (IADOM/DADOM, 8 bits).</summary>
        public uint Adom;

        /// <summary>Current segment register (ICSEG/DCSEG: segment bits 0-4 +
        /// protect bits 5-7). Its bits 4-0 substitute for the logical segment in
        /// the TSB tag when LA bits 31-27 are zero (NEC-01 §3.17.8.13).</summary>
        public uint Cseg;

        /// <summary>
        /// Alternative segment register (IASEG/DASEG) - DEAD STATE.
        /// </summary>
        /// <remarks>
        /// <para>Checked 2026-09-28: this is never written and never read. It is
        /// cleared by <c>Reset</c> and otherwise untouched, and <b>there is no DSEL decode for
        /// <c>D,IASEG</c> or <c>D,DASEG</c> at all</b>, so no microword can even reach it. The old
        /// comment "latch only (ALT unmodeled)" overstated it - it is not a latch, because nothing
        /// can latch into it.</para>
        /// <para>Kept rather than deleted so the register's absence is visible where its siblings
        /// (<see cref="Cseg"/>, <see cref="Domr"/>, <see cref="Adom"/>) are declared. ALT-mode
        /// accesses currently take their segment from <see cref="Cseg"/> and their domain from
        /// <see cref="Adom"/>; if a path is ever found that needs a separate alternative SEGMENT,
        /// this is where it goes and a DSEL decode has to come with it.</para>
        /// </remarks>
        public uint Aseg;

        /// <summary>Scratch file address register (ISCFA/DSCFA, 4 bits) -
        /// post-incremented mod 16 by every scratch access (NEC-01 §3.17.8.1).</summary>
        public uint Scfa;

        /// <summary>The 16 x 16-bit scratch file (ISCRF/DSCRF write, the
        /// A,XD,ICINHLU/DCINHLU alias row reads). Slot 0 holds the PROCC restore
        /// image the start path parks there (011511-011517); slot 5 holds the
        /// walker's capability copy (012114-012115).</summary>
        public readonly ushort[] Scrf = new ushort[16];

        /// <summary>The MM status word (IMSTS/DMSTS), read through the
        /// A,XD,ICINHLL (631B) / A,XD,DCINHLL (651B) alias rows.</summary>
        public uint Sts;

        /// <summary>Fault logical address latch (ILADDR/DLADDR, 632B/652B).</summary>
        public uint LAddr;

        /// <summary>Real (physical halfword) address of the last successful
        /// translation - 24 bits (IRADDR/DRADDR, 634B/654B).</summary>
        public uint RAddr;

        /// <summary>
        /// Sequential-TSB top pointer (ISTSB/DSTSB destinations, NEC-01
        /// §3.17.8.14 "Top of sequential buffer. 0 means that the sequential
        /// buffer is empty, 0377 means that it is full (255 entries).
        /// ISNSB/DSNSB must be set and updated by software (micro program)").
        /// REAL since milestone B3: it bounds the sequential search.
        /// </summary>
        public uint Stsb;

        /// <summary>
        /// The TSB. NEC-01 §3.17.8.13: "Two buffers, each contains 1024 14-bit
        /// page addresses ... Each buffer has two parts. Bit 5 (HX8) of
        /// IPROCC/DPROCC selects which part to use. Each part is divided into
        /// two sections. The lower section is addressed by a hashing algorithm,
        /// and the upper is addressed sequentially."
        /// Layout here: part p (0/1) occupies [p*512, p*512+512); inside a part
        /// slots 0-255 are the HASHED section (8-bit hash) and slots 256-511 the
        /// SEQUENTIAL section (indexed 0..STSB-1). The sequential section became
        /// real in milestone B3 (FAS2).
        /// </summary>
        public readonly TsbEntry[] Tsb = new TsbEntry[1024];

        /// <summary>Slots per TSB part (256 hashed + 256 sequential).</summary>
        private const int PartSize = 512;

        /// <summary>First sequential slot inside a part.</summary>
        private const int SequentialBase = 256;

        /// <summary>Sequential-TSB lookups that HIT (diagnostics).</summary>
        public long SequentialHits;

        /// <summary>Faults where the sequential TSB was consulted and missed -
        /// i.e. the faults that set DMSTS bit 13 FAS2A.</summary>
        public long SequentialMisses;

        // ----- Milestone 12: the WIP/PGU (PUWP) tables and the broadside port
        // (ND-30.013.02 §3.17.8.4 "WIP/PGU Broadside (IWIPGU, DWIPGU)"). Each
        // buffer is 16 Kbit = one bit per 2KB physical page over 32 MB - which
        // is exactly the CPGU/CWIP microcode loop bound (010651-010653: step
        // 100000B halfword-addresses, stop when bit 25 of the BYTE cursor sets
        // = 32 MB). A broadside is a 16-bit group of 16 pages, "addressed by
        // means of the 10 most significant bits of the real address" (the
        // 24-bit HALFWORD address - §3.17.8.5), "Bit 0 represents the page
        // with the lowest page number". Separate program/data tables per the
        // hardware (ND-05.009.4 §16.18/16.21 notes) - this channel holds ITS
        // pair; the read instructions OR the two channels' values in
        // microcode (010602 IMSTS|DMSTS, 010623 IWIPGU OR AM#22). -----

        /// <summary>The Page-Used table of this channel: 1024 groups x 16
        /// pages (16 Kbit). Group g bit k = physical page g*16+k.</summary>
        public readonly ushort[] PguTable = new ushort[1024];

        /// <summary>The Written-In-Page table (same geometry).</summary>
        public readonly ushort[] WipTable = new ushort[1024];

        /// <summary>The 16-bit WIP/PGU broadside read buffer (A,XD,IWIPGU 633B /
        /// A,XD,DWIPGU 653B), loaded by the MCNTR bit-9 strobe.</summary>
        public uint WipguBuffer;

        /// <summary>
        /// The presented HALFWORD address the broadside port and the STS
        /// PUS/WIP bits operate on. Hardware home is RADDR itself (the manual
        /// addresses the group "by means of the 10 most significant bits of
        /// the real address" and the STS bits describe the "real-addressed
        /// page") - modeled as a SEPARATE latch so the presentation idiom of
        /// the page-op bodies (sub 010562: DP := address, MMOD bit 5, AD,ILC
        /// PASSAA) cannot disturb the RADDR diagnostics the fault walkers and
        /// trap writer report. INFERRED split (TICK-MODEL item 76).
        /// </summary>
        public uint BroadsideHalfAddr;

        /// <summary>
        /// Marks a physical access in the PUWP tables: PGU (page used) on any
        /// access, WIP additionally on writes - "The bit is automatically set
        /// by hardware" (ND-05.009.4 §16.16/16.20; ND-05.020.01: "WIP and PGU
        /// handling are performed by the MMS"). Pages beyond the 16 Kbit
        /// window (32 MB) are silently ignored - "reading bits representing
        /// non-existing memory will give a zero result".
        /// </summary>
        public void MarkAccess(uint physicalByteAddress, bool isWrite)
        {
            uint page = physicalByteAddress >> 11;
            if (page >= 16384)
            {
                return;
            }
            ushort bit = (ushort)(1 << (int)(page & 15));
            PguTable[page >> 4] |= bit;
            if (isWrite)
            {
                WipTable[page >> 4] |= bit;
            }
        }

        /// <summary>
        /// The dynamic PUS/WIP status bits (IMSTS/DMSTS bits 3 "PUS: 1:
        /// Real-addressed page is used" and 4 "WIP: 1: Real-addressed page is
        /// written into" - ND-30.013.02 §3.17.8.2) for the page at the
        /// broadside presentation latch. The RPGU/RWIP BIT forms read these:
        /// bodies 010601-010605 OR the two channels' STS words and extract
        /// BM#3 (PGU arm 010604) or BM#4 (WIP arm 010603).
        /// </summary>
        public uint PuwpStatusBits
        {
            get
            {
                uint page = (BroadsideHalfAddr << 1) >> 11;
                if (page >= 16384)
                {
                    return 0;
                }
                int bit = 1 << (int)(page & 15);
                uint sts = 0;
                if ((PguTable[page >> 4] & bit) != 0)
                {
                    sts |= 1u << 3;                         // PUS
                }
                if ((WipTable[page >> 4] & bit) != 0)
                {
                    sts |= 1u << 4;                         // WIP
                }
                return sts;
            }
        }

        /// <summary>The broadside GROUP index for the presented address: "the
        /// 10 most significant bits of the real address" (24-bit halfword
        /// address >> 14; ND-30.013.02 §3.17.8.4).</summary>
        private int BroadsideGroup => (int)((BroadsideHalfAddr >> 14) & 0x3FF);

        /// <summary>The broadside table selected by PROCC bit 7 SWIP ("If 1,
        /// WIP is selected, and if 0, PGU" - §3.17.8.8). The page-op entries
        /// pass the selector as their SARG literal (0 = PGU words 010572/
        /// 010614/010631/010644, 200B = WIP twins) into IPROCC/DPROCC via
        /// sub 010570.</summary>
        private ushort[] BroadsideTable => (Procc & 0x80) != 0 ? WipTable : PguTable;

        /// <summary>D,IWIPGU (1436B) / D,DWIPGU (1456B): write the 16-bit
        /// group back through the broadside - ZPGU/ZWIP's read-modify-write
        /// (010642/010643 `ANDCB AM#2x, BMR`) and CPGU/CWIP's zero fill
        /// (010655/010656 `ALU,FZRO`).</summary>
        public void WipguWrite(uint value)
        {
            BroadsideTable[BroadsideGroup] = (ushort)value;
        }

        /// <summary>TSB index of the last PRESENTED request (fault or
        /// locked-probe) - the HASHED slot. It is the slot D,xTSB writes only
        /// when FAS2A is clear; see <see cref="TsbWrite"/> and NEC-01
        /// §3.17.8.15 (INFERRED item 34).</summary>
        public int PresentedIndex;

        /// <summary>The slot the last <see cref="TsbWrite"/> actually landed on -
        /// the hashed index, or the sequential top when FAS2A routed it there.</summary>
        public int LastWriteSlot;

        /// <summary>Tag of the last presented request - the tag D,xTSB stores.</summary>
        public uint PresentedTag;

        /// <summary>Diagnostic counters: TSB hits / misses (fault edges) /
        /// locked re-presentations.</summary>
        public long TsbHits, TsbMisses, TsbPresents;

        /// <summary>Protect-violation fault edges (WRPV or ALTPV latched on a
        /// TSB hit whose permits deny the access - milestone 6b).</summary>
        public long ProtectFaults;

        /// <summary>Address-only presentations (see <see cref="Present"/>):
        /// the LADDR/RLADDR/BLADDR family latches the logical address without
        /// ever requesting the operand. Diagnostic counter only.</summary>
        public long AddressOnlyPresents;

        /// <summary>Paging on (PROCC bit 3).</summary>
        public bool PagingOn => (Procc & ProccPon) != 0;

        /// <summary>
        /// The channel is blocked: a fault trapped, and the address registers hold the address that missed until bit 3 of control register 1 is written.
        /// </summary>
        /// <remarks>
        /// Flip-flop 17F of the cache control board (5017 sheet 6) takes the trap TRP, and its output CLE stops the clock of the address register on the memory
        /// management board (5005 sheet 6, LACL). Only OCLE sets it back, made from data bit 3 with the write clock of control register 1. The microprogram
        /// shows that a translation fault sets it: 012107B gives the channel another address, and 012110B still reads the one that missed.
        /// </remarks>
        public bool Locked { get; private set; }

        /// <summary>
        /// Status register 0 (ISTS0, DSTS0): bit 4 is a fault of the memory management, and bit 7 tells that the channel is blocked.
        /// </summary>
        /// <remarks>
        /// NEC-01 3.17.4.1 calls bit 4 "TSB-fault". On the boards it is the line ILA, the OR of all the faults (5005 sheet 6, gate 3A; 5017 sheets 5 and 6),
        /// and the protect arm of the sorter needs it so: DSTS0 bit 4 on with TSEF off (011126B, 011130B, 011131B, 011142B). Bit 7 is CLE (5017 sheet 6,
        /// buffer 6B). The bits of the cache and the partition are 0, as there is no cache here.
        /// </remarks>
        public uint Sts0 => ((Sts & StsMwtr) != 0 ? 1u << 4 : 0u) | (Locked ? 1u << 7 : 0u);

        /// <summary>
        /// The memory did not answer: sets the timeout bit, bit 10 of status register 1 (5017 sheet 4, flip-flop 2H; sheet 6, buffer 19B).
        /// </summary>
        /// <remarks>
        /// The channel bits of status register 2 are not set here. Latch 3H keeps the waiting requests REQ0 to REQ7 at the timeout, and which of
        /// them wait comes from three PROMs (29F, 29G, 29H on sheet 4, from the low address bits and the byte count) whose contents we do not have.
        /// The microprogram puts those eight bits in the trap record (011177B, 011220B), so they are missing there after a timeout.
        /// </remarks>
        /// <returns>
        /// True when the timeout trap is on: bit 7 of control register 1 (TIMOE, register 4B).
        /// </returns>
        public bool MemoryTimeout()
        {
            Sts1Upper |= 1u << 10;
            return (Con1 & (1u << 7)) != 0;
        }

        // ── ISTS1/DSTS1 + ISTS2/DSTS2 - the cache/memory MODULE error detail
        // (milestone B3). NEC-01 §3.17.4.1:
        //   STS1 bits 0-3  = memory parity error, byte 0-3
        //        bits 4-7  = cache  parity error, byte 0-3
        //        bits 8-9  = cache module number (0-3)
        //        bit  10   = memory timeout
        //        bit  11   = illegal partition setting
        //        bits 12-14= cache control parity error, byte 0-2
        //        bit  15   = cache clear is active
        //   STS2 bits 0-7  = memory channel 0-7 (some set when STS1 bit 10 is)
        // The LOW BYTE of STS1 belongs to ONE cache module: xCON1 bits 0-1
        // "Select cache module no. for bits 0-7" (§3.17.4.2). Modeled as four
        // per-module bytes behind the CON1 selector so the 44B/51B collector's
        // module scan (011202B-011206B / 011223B-011227B) drives the real
        // hardware shape. There is no cache/parity model, so every one of these
        // stays 0 unless a TEST injects a value - which is exactly what makes
        // the collector's output provable.
        /// <summary>Per-cache-module low byte of ISTS1/DSTS1 (bits 7-0), selected
        /// by ICON1/DCON1 bits 0-1 (NEC-01 §3.17.4.2).</summary>
        public readonly byte[] Sts1Module = new byte[4];

        /// <summary>ISTS1/DSTS1 bits 15-8 - the module-INDEPENDENT part (module
        /// number, memory timeout, illegal partition, cache-control parity,
        /// cache-clear-active).</summary>
        public uint Sts1Upper;

        /// <summary>ISTS2/DSTS2 (bits 7-0 = memory channel 0-7).</summary>
        public uint Sts2;

        /// <summary>Last value written to ICON1/DCON1 - bits 0-1 select which
        /// cache module drives <see cref="Sts1"/> bits 7-0.</summary>
        public uint Con1;

        /// <summary>The composed ISTS1/DSTS1 read value: the CON1-selected
        /// module byte in bits 7-0, the common part in bits 15-8.</summary>
        public uint Sts1 => (Sts1Upper & 0xFF00u) | Sts1Module[Con1 & 3];

        // ══════════════════════════════════════════════════════════════════════
        // WRITE-vs-LOOKUP TRAIL (2026-08-22 measurement).
        //
        // The boot ends in `ND-500(0) timeout` because ONE macro instruction
        // re-executes ~45580 times: the prefetch faults, the microcode walker
        // runs, and the restart faults again on the same address. The walker
        // execution counts settled what it is NOT:
        //   * it does NOT escape - the nine escape exits (012375B-012405B) fire
        //     66 times in total, while the TSB write 012154B fires 44673 times;
        //   * it does NOT use the sequential buffer - 012170B never executes at
        //     all (the microcode CLEARS FAS2 at 012166B on 43528 of the walks and
        //     falls back to the hashed write), so our missing sequential-write
        //     path is not this bug;
        //   * the two faulting addresses do NOT collide - with PROCC=0x4F the
        //     hash inputs give slot 7 for 0x00000030 and slot 6 for 0x0800164C.
        //
        // So the walk WRITES a valid entry every time and the very next lookup
        // still misses. That can only be a mismatch between the slot/tag the
        // write lands on and the slot/tag the restart computes. Both are small
        // integers, so this ring records them side by side and the comparison is
        // direct - no inference.
        //
        // A RING, deliberately, not a prefix: the interesting events are the LAST
        // ones before the run is cut off. A prefix would fill up with the
        // swapper's own healthy walks 3.4M ticks earlier and never show the loop.
        // (A diagnostic that misses the window it was built for has burned a boot
        // for nothing - that has happened here before.)

        /// <summary>Capacity of <see cref="Trail"/>.</summary>
        private const int TrailSize = 48;

        /// <summary>The ring itself; <see cref="TrailNext"/> is the write cursor.</summary>
        private readonly TraceRing<TranslationRow> _trail = new TraceRing<TranslationRow>(TrailSize);

        /// <summary>Number of entries ever recorded (the cursor, unwrapped).</summary>
        public long TrailNext;

        /// <summary>
        /// The write-vs-lookup ring in chronological order, oldest first.
        /// Each line is either a `WRITE` (a D,xTSB landing) or a `FAULT` (a
        /// lookup that missed), carrying the slot, the packed tag and every
        /// register that feeds the slot/tag computation.
        /// </summary>
        public System.Collections.Generic.List<string> Trail
        {
            get
            {
                var list = new System.Collections.Generic.List<string>(_trail.Count);
                for (int i = 0; i < _trail.Count; i++)
                {
                    list.Add(_trail[i]);
                }

                return list;
            }
        }

        // The place for one more row, with the registers that give the entry and its tag filled in.
        private ref TranslationRow NextRow(TranslationEvent what)
        {
            TrailNext++;
            ref TranslationRow row = ref _trail.Next();
            row = default;
            row.Event = what;
            row.Procc = Procc;
            row.Domr = Domr;
            row.Adom = Adom;
            row.Cseg = Cseg;
            row.Stsb = Stsb;
            return ref row;
        }

        /// <summary>Creates a channel.</summary>
        /// <param name="isInstructionSide">True for the IMM.</param>
        public MmsChannel(bool isInstructionSide)
        {
            IsInstructionSide = isInstructionSide;
        }

        /// <summary>Resets the channel (power-on/master clear).</summary>
        public void Reset()
        {
            Procc = 0;
            Domr = 0;
            Adom = 0;
            Cseg = 0;
            Aseg = 0;
            Scfa = 0;
            Sts = 0;
            Locked = false;
            LAddr = 0;
            RAddr = 0;
            Stsb = 0;
            PresentedIndex = 0;
            PresentedTag = 0;
            TsbHits = 0;
            TsbMisses = 0;
            TsbPresents = 0;
            ProtectFaults = 0;
            SequentialHits = 0;
            SequentialMisses = 0;
            Array.Clear(Scrf, 0, Scrf.Length);
            Array.Clear(Tsb, 0, Tsb.Length);
            Array.Clear(PguTable, 0, PguTable.Length);
            Array.Clear(WipTable, 0, WipTable.Length);
            WipguBuffer = 0;
            BroadsideHalfAddr = 0;
            Array.Clear(Sts1Module, 0, Sts1Module.Length);
            Sts1Upper = 0;
            Sts2 = 0;
            Con1 = 0;
        }

        /// <summary>Scratch file read (the A,XD,ICINHLU/DCINHLU alias): returns
        /// the addressed slot, then post-increments SCFA mod 16.</summary>
        public uint ScratchRead()
        {
            uint v = Scrf[Scfa & 15];
            Scfa = (Scfa + 1) & 15;
            return v;
        }

        /// <summary>Scratch file write (D,ISCRF/DSCRF): stores at the addressed
        /// slot, then post-increments SCFA mod 16.</summary>
        public void ScratchWrite(uint value)
        {
            Scrf[Scfa & 15] = (ushort)value;
            Scfa = (Scfa + 1) & 15;
        }

        /// <summary>
        /// The effective segment tag for a logical address: LA bits 31-27, or
        /// CSEG bits 4-0 when they are zero (NEC-01 §3.17.8.13 SEG4-0 - which is
        /// why the walker writes DCSEG before the TSB write).
        /// </summary>
        private uint EffectiveSegment(uint la)
        {
            uint seg = la >> 27;
            return seg != 0 ? seg : Cseg & 0x1F;
        }

        /// <summary>
        /// The address with the segment register in bits 31-27 when they are zero, as the limit check compares it (TST18, ND-30.013.02).
        /// </summary>
        /// <param name="la">
        /// The logical address.
        /// </param>
        /// <returns>
        /// The whole address.
        /// </returns>
        internal uint WholeAddress(uint la)
        {
            return la >> 27 != 0 ? la : la | (Cseg & 0x1F) << 27;
        }

        /// <summary>Packs the TSB tag for a logical address under the CURRENT
        /// process registers. The domain is DOMR for normal requests and ADOM
        /// for ALT-mode requests (milestone 6b) - which is exactly WHY the
        /// walker re-points DDOMR := AM#14 during an ALT walk (012103): its
        /// probe/TSB-write present in NORMAL mode and must land on the slot the
        /// ALT request faulted at; the tail restores DDOMR := AM#15 (012160).</summary>
        private uint MakeTag(uint la, bool alt)
        {
            uint laPage = (la >> 11) & 0xFFFF;              // LA bits 26-11
            uint dom = (alt ? Adom : Domr) & 0xFF;
            return (Procc & 7) | (dom << 3) | (EffectiveSegment(la) << 11) | (laPage << 16);
        }

        /// <summary>Extracts bit <paramref name="n"/> of a logical address.</summary>
        private static uint Ad(uint la, int n) => (la >> n) & 1u;

        /// <summary>
        /// The hashed-TSB index for a logical address: HX8 selects the part, the
        /// 8-bit hash the slot.
        /// </summary>
        /// <remarks>
        /// <para>NEC-01 §3.17.8.13: "The hashing algorithm computes an 8-bit index
        /// by EXCLUSIVE OR-ing four numbers A, B, C, D. ... if AD31-27 are all
        /// zero, SEG4-0 came from the segment register, bits 4-0. If AD31-27 are
        /// not all zero, SEG4-0 came from AD31-27". The printed table, bit 7 on
        /// the left down to bit 0 on the right:</para>
        /// <code>
        /// A | AD22 AD11 AD16 AD15 AD14 AD13 AD12 AD11
        /// B | AD20 AD21 SEG4 SEG3 SEG2 SEG1 SEG0 AD17
        /// C | AD23 AD14 AD20 AD19 AD18 PRCC2 PRCC1 PRCC0
        /// D | AD15 AD16 DOM0 DOM1 DOM2 DOM3 DOM4 DOM5
        /// </code>
        /// <para>CORRECTED 2026-08-22. The previous implementation used tidy
        /// contiguous slices (AD18-11, AD26-25, AD23-19, DOM5-0) and its comment
        /// claimed the printed table was "OCR-garbled" so the spread was INFERRED,
        /// and that this was "behaviorally invisible because the same function
        /// fills and looks up". BOTH claims were wrong. The table is perfectly
        /// legible in the manual, and a wrong hash is invisible only for a single
        /// lookup - it decides COLLISION behaviour, which is exactly what strands
        /// a machine: two colliding addresses evict each other from the hashed
        /// section forever.</para>
        /// <para>The oddities are REAL and must not be tidied away: A uses AD11
        /// TWICE (bit 6 and bit 0), B lists AD20 before AD21, C repeats AD20 and
        /// AD14 from the other groups, and D holds the DOM bits in REVERSE order
        /// (DOM0 at bit 5 down to DOM5 at bit 0) with its two address bits at the
        /// TOP. Pinned by <c>MmsHashTests</c>, one assertion per group.</para>
        /// </remarks>
        private int TsbIndex(uint la, bool alt)
        {
            uint seg = EffectiveSegment(la) & 0x1F;
            uint dom = (alt ? Adom : Domr) & 0xFF;          // ALT requests hash with ADOM (milestone 6b)
            uint prcc = Procc & 7;

            uint a = (Ad(la, 22) << 7) | (Ad(la, 11) << 6) | (Ad(la, 16) << 5) | (Ad(la, 15) << 4)
                   | (Ad(la, 14) << 3) | (Ad(la, 13) << 2) | (Ad(la, 12) << 1) | Ad(la, 11);

            uint b = (Ad(la, 20) << 7) | (Ad(la, 21) << 6)
                   | (((seg >> 4) & 1) << 5) | (((seg >> 3) & 1) << 4) | (((seg >> 2) & 1) << 3)
                   | (((seg >> 1) & 1) << 2) | ((seg & 1) << 1) | Ad(la, 17);

            uint c = (Ad(la, 23) << 7) | (Ad(la, 14) << 6) | (Ad(la, 20) << 5) | (Ad(la, 19) << 4)
                   | (Ad(la, 18) << 3)
                   | (((prcc >> 2) & 1) << 2) | (((prcc >> 1) & 1) << 1) | (prcc & 1);

            uint d = (Ad(la, 15) << 7) | (Ad(la, 16) << 6)
                   | ((dom & 1) << 5) | (((dom >> 1) & 1) << 4) | (((dom >> 2) & 1) << 3)
                   | (((dom >> 3) & 1) << 2) | (((dom >> 4) & 1) << 1) | ((dom >> 5) & 1);

            uint hash = (a ^ b ^ c ^ d) & 0xFF;
            return PartBase + (int)hash;
        }

        /// <summary>First slot of the HX8-selected TSB part.</summary>
        private int PartBase => (Procc & ProccHx8) != 0 ? PartSize : 0;

        /// <summary>
        /// ADDRESS-ONLY presentation: drives a logical address onto the channel
        /// so it latches in LADDR (ILADDR/DLADDR, NEC-01 §3.17.8.3 "These two
        /// 32-bit registers hold the instruction and data logical addresses"),
        /// WITHOUT asking for a translation - no TSB lookup, no hit, no miss, no
        /// fault, no lock, no memory access.
        /// </summary>
        /// <remarks>
        /// <para>WHY this exists (measured 2026-08-18, real SINTRAN boot). The
        /// LADDR / RLADDR / BLADDR family - carved entries 000442B-000450B -
        /// takes the ADDRESS of its operand and never reads it:
        /// <c>000442/ ALU,ADIR A,XD,DLADDR D,AM#20 COND,DATOP JMP SET SLOW2 ...</c>
        /// is the whole body, and it issues NO memory request. ND-05.009.4 §15.4
        /// defines the operation as <c>addr(&lt;operand&gt;) -&gt; Rn</c> and names
        /// registers and constants as the ONLY illegal operands.</para>
        /// <para>Until this method existed the prefetch probed EVERY memory
        /// operand through <see cref="Translate"/> at decode time, so a LADDR of
        /// a non-resident page raised a page fault the real machine cannot
        /// raise. It bit for real: the SINTRAN swapper's cold-start work order
        /// (fn 5, MSWIN) executes
        /// <c>08007B0E: W1 := 0003E79C</c> then
        /// <c>08007B14: BY1 LADDR 08038000(I1)</c> - both operands are INLINE
        /// CONSTANTS in the swapper's own code - and the engine faulted 46B on
        /// data segment 1 : 0x7679C, which SINTRAN's TRAPDECODER turns into
        /// "FATAL ERROR, PAGE FAULT IN SWAPPER" -&gt; "The Swapper stopped".
        /// A machine that faulted there could never have booted.</para>
        /// <para>The presentation still respects the lock rule the walker
        /// depends on: while a fault is latched (MWTR) the fault LA must survive
        /// the walker's own table reads, so a locked channel does not re-latch
        /// (the same rule the paging-off bypass in <see cref="Translate"/>
        /// follows).</para>
        /// </remarks>
        /// <param name="la">The operand's effective logical address.</param>
        public void Present(uint la)
        {
            AddressOnlyPresents++;
            if (!Locked)
            {
                LAddr = la;
            }
        }

        /// <summary>
        /// Keeps the address of an access that is not translated: the logical address, and as real address the same divided by two (NEC-01 3.17.8.5).
        /// </summary>
        /// <remarks>
        /// Drawing 5005: the clock LACL of the logical address register (25B to 25E, sheet 1) comes from the address strobe and CLE (sheet 6), PON is not in it.
        /// With PON off the drivers 14C and 14D put the logical address on the RA lines that the real address register reads (sheets 1 and 5).
        /// </remarks>
        /// <param name="la">
        /// The logical byte address.
        /// </param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void KeepUntranslated(uint la)
        {
            LAddr = la;
            RAddr = (la >> 1) & 0xFFFFFF;
        }

        /// <summary>
        /// Translates a logical byte address on this channel.
        /// </summary>
        /// <param name="la">The 32-bit logical byte address.</param>
        /// <param name="isWrite">Write access. A write through a TSB entry whose
        /// write-permit is off raises WRPV (milestone 6b) - the permit is the
        /// segment capability's WPM bit, moved into the TSB via the walker's
        /// DCSEG write (ND-05.020.01 Table 12; listing 012135-012137).</param>
        /// <param name="alt">ALT-mode request: the alternative domain (ADOM) is
        /// used for the TSB tag and the fault status records PAMT = 0, steering
        /// the walker onto its ALT arm (012100 -> 012102-012104). Selected by
        /// MMOD bit 0 (default) or bit 1 (ALTMOD microwords) - see the MEMRQ
        /// path in CpuND500UC (milestone 6b, INFERRED item 42).</param>
        /// <param name="physical">The physical byte address on a hit/bypass.
        /// The engine raises the S2 failure bit itself on a Fault result (the
        /// channel does not hold the S2 register).</param>
        /// <returns>How the request resolved.</returns>
        public MmsResult Translate(uint la, bool isWrite, bool alt, out uint physical)
        {
            _translateIsWrite = isWrite;    // recorded into FaultWasWrite if this call faults
            if (!PagingOn)
            {
                physical = la;                              // paging off: physical = logical
                // Milestone 8: the presented logical address latches into
                // LADDR on every UNLOCKED presentation, not only on faults -
                // the LADDR instruction family (entries 000442B-000450B) reads
                // the operand's effective address back through A,XD,DLADDR
                // after the prefetch's decode-time operand presentation.
                // LOCKED presentations must NOT latch: the TSB walker turns
                // paging off (DPROCC := 0) and reads its tables physically
                // through this bypass while the fault is still latched - the
                // fault LA (which the walker reloads at 012074/012110 via
                // A,XD,DLADDR) has to survive those reads.
                if (!Locked)
                {
                    KeepUntranslated(la);
                }
                return MmsResult.Bypass;
            }

            if (Locked)
            {
                // A request after the one that missed. While the status is locked it changes nothing there, and the address registers keep the missed
                // address: 012110B reads it back after table reads.
                PresentedIndex = TsbIndex(la, alt);
                PresentedTag = MakeTag(la, alt);
                if ((Sts & StsMwtr) == 0 && FindTsbSlot(PresentedIndex, PresentedTag, false, out bool collision) < 0)
                {
                    Sts |= StsMwtr | (collision ? StsTsef | StsFas2A : StsTsef);
                }
                TsbPresents++;
                // The walker's probe (012144B-012145B) is what decides where the
                // coming D,DTSB lands - so it is recorded, not just the write.
                ref TranslationRow probe = ref NextRow(TranslationEvent.Probe);
                probe.LogicalAddress = la;
                probe.Slot = PresentedIndex;
                probe.Tag = PresentedTag;
                probe.Alternative = alt;
                physical = 0;
                return MmsResult.Presented;
            }

            int index = TsbIndex(la, alt);
            uint tag = MakeTag(la, alt);
            // Milestone 8: every unlocked presentation latches LADDR (see the
            // paging-off comment above) - a subsequent FAULT re-latches it
            // together with the detail registers (LatchFault), so the fault
            // consumers are unchanged.
            LAddr = la;

            // The place and the tag of a coming D,ITSB or D,DTSB are those of the address on the channel, found or not (5005 sheet 6: gates on the AD lines).
            PresentedIndex = index;
            PresentedTag = tag;
            if ((Sts & StsFaults) != 0)
            {
                // The strobe of a new address sets the fault flip-flops back (5005 sheets 3 and 5, LADDL).
                Sts &= ~StsFaults;
            }

            // ── The lookup (milestone B3 adds the SEQUENTIAL section). The
            // hashed slot is tried first. NEC-01 §3.17.8.2 bit 13 FAS2A:
            // "Sequential TSB is accessed only if TSEF = 1 and if FAS2 = 1 (in
            // IPROCC/DPROCC) and if USED = 0 (in actual hashed TSB entry)" -
            // bit 5 USED is inverted ("0: Used"), so "USED = 0" means the hashed
            // slot is OCCUPIED, i.e. this is a hash COLLISION. Only then is the
            // sequential section walked, and only slots below the STSB top
            // pointer exist (§3.17.8.14). A sequential miss latches FAS2A on top
            // of TSEF, which is exactly what steers the real data walker onto
            // its FAS2 arm (012152B tests DMSTS bit 13 -> 012164B). ──
            int hitIndex = FindTsbSlot(index, tag, true, out bool sequentialConsulted);

            if (hitIndex >= 0)
            {
                ref TsbEntry e = ref Tsb[hitIndex];
                // ── PROTECT CHECKS on the hit path (milestone 6b). A store to
                // an unmapped read-only page is covered too: the miss walks
                // first, the walker fills the entry with the capability permits
                // (via DCSEG), the restart hits HERE and faults WRPV. ──
                // ALT access to a segment without parameter access (NEC-01
                // §3.17.8.2 bit 9; CSEG bit 6 "1: Not permitted").
                uint violation = alt && !e.ParamPermit ? StsAltPv : 0;
                if (isWrite && !e.WritePermit)
                {
                    // Write to a write-protected segment (NEC-01 §3.17.8.2 bit
                    // 10 WRPV; ND-05.020.01: "WPM-trap always signifies
                    // write-permit protect-violation trap" on the ND-500/1+2).
                    violation |= StsWrPv;
                }

                if (violation != 0)
                {
                    // One access can give both: they come from two gates (4G) and are latched by the same clock pulse (3G), 5112 sheet 3.
                    // NO TSEF - the sorter routes this to the 011142 subtype-10B
                    // word and the 011146 protect-class arm -> TRAPN 44B (PV,
                    // architectural trap 36, ND-05.009.4 trap list).
                    ProtectFaults++;
                    physical = 0;
                    return LatchFault(la, index, tag, alt, violation, hitIndex);
                }
                TsbHits++;
                physical = ((uint)e.Page << 11) | (la & 0x7FF);
                RAddr = (physical >> 1) & 0xFFFFFF;         // 24-bit halfword address (NEC-01 §3.17.8.5)
                return MmsResult.Hit;
            }

            int compared = sequentialConsulted ? PartBase + SequentialBase + (int)(Stsb & 0xFF) : index;
            uint missed = sequentialConsulted ? StsTsef | StsFas2A : StsTsef;
            physical = 0;
            if (!FaultTraps)
            {
                // The microprogram gives the missed address once more itself, with the trap off (012141B to 012145B, 012273B to 012275B). It reads the new
                // status in the next word, and needs TSEF (012147B, else the error arm 012402B) and FAS2A (012152B). Its place is where the coming
                // D,DTSB writes, so it is recorded.
                TsbPresents++;
                ref TranslationRow probe = ref NextRow(TranslationEvent.Probe);
                probe.LogicalAddress = la;
                probe.Slot = index;
                probe.Tag = tag;
                probe.Alternative = alt;
                return LatchFault(la, index, tag, alt, missed, compared);
            }

            // TSB miss: latch the fault (TSEF), lock the channel. The caller
            // raises the S2 failure bit (bit 9 data / bit 8 instruction) so the
            // armed trap system forces the sorter, which dispatches the
            // microcode walker. Milestone B3: a miss that ALSO searched the
            // sequential section adds FAS2A (DMSTS bit 13, "Match not found in
            // sequential TSB, if TSB fault").
            TsbMisses++;
            if (sequentialConsulted)
            {
                SequentialMisses++;
            }
            // The search in the sequential part ends at the place the pointer names (5112 sheet 3, 32G).
            return LatchFault(la, index, tag, alt, missed, compared);
        }

        /// <summary>
        /// Finds the TSB slot holding a tag: the hashed slot, then the sequential section when
        /// FAS2 is on.
        /// </summary>
        /// <remarks>
        /// <para>THE SINGLE COPY OF THE LOOKUP RULE. The live
        /// <see cref="Translate"/> and the read-only <see cref="TranslateForInspection"/> both come
        /// here, so a dumper can never disagree with the machine about WHERE a page lives. They
        /// still differ in what they do with the answer, and deliberately so: the live path applies
        /// the protect checks and the inspection path does not.</para>
        /// <para>The sequential section is consulted only when the hashed slot is VALID and holds a
        /// different tag - a collision. An invalid hashed slot is a plain miss, which is what steers
        /// the real walker onto its FAS2 arm.</para>
        /// </remarks>
        /// <param name="index">
        /// The hashed slot index.
        /// </param>
        /// <param name="tag">
        /// The tag being looked for.
        /// </param>
        /// <param name="live">
        /// True for the live path, which counts a sequential hit; false for inspection, which must
        /// have no side effects at all.
        /// </param>
        /// <param name="sequentialConsulted">
        /// True when the sequential section was searched - the live path turns this into the FAS2A
        /// status bit on a miss.
        /// </param>
        /// <returns>
        /// The index of the holding slot, or -1 when the tag is not resident.
        /// </returns>
        private int FindTsbSlot(int index, uint tag, bool live, out bool sequentialConsulted)
        {
            sequentialConsulted = false;
            if (Tsb[index].Valid && Tsb[index].Tag == tag)
            {
                return index;
            }
            if ((Procc & ProccFas2) == 0 || !Tsb[index].Valid)
            {
                return -1;
            }
            sequentialConsulted = true;
            int seqBase = PartBase + SequentialBase;
            int top = (int)(Stsb & 0xFF);
            for (int i = 0; i < top; i++)
            {
                if (Tsb[seqBase + i].Valid && Tsb[seqBase + i].Tag == tag)
                {
                    if (live)
                    {
                        SequentialHits++;
                    }
                    return seqBase + i;
                }
            }
            return -1;
        }

        /// <summary>
        /// Resolves a logical address to a physical one for INSPECTION ONLY,
        /// mutating nothing.
        /// </summary>
        /// <param name="la">The logical address to resolve.</param>
        /// <param name="alt">Alternative-mode access (ALT prefix).</param>
        /// <param name="physical">On a hit or bypass, the physical address; otherwise 0.</param>
        /// <returns>
        /// <see cref="MmsResult.Bypass"/> when paging is off, <see cref="MmsResult.Hit"/>
        /// when the page is resident, or <see cref="MmsResult.Fault"/> when it is not.
        /// </returns>
        /// <remarks>
        /// A read-only mirror of <see cref="Translate"/>'s resident lookup for
        /// diagnostics: it does NOT bump any counter (TsbHits/TsbMisses/
        /// SequentialHits/SequentialMisses/ProtectFaults/TsbPresents), does NOT
        /// call LatchFault, and does NOT latch LADDR or the PRESENTED slot/tag.
        /// The ordinary <see cref="Translate"/> increments the miss counter and
        /// latches a fault on a miss, so a dumper that used it would perturb the
        /// very MMU statistics it is reporting on - which is exactly the bug this
        /// method removes from the illegal-instruction byte dumps.
        /// <para>Locked state is ignored on purpose: an inspection wants whatever
        /// is resident RIGHT NOW, even while a fault is latched, not the walker's
        /// re-presentation.</para>
        /// <para><b>IT DOES NOT APPLY THE PROTECT CHECKS, AND THEREFORE CANNOT ANSWER "WOULD THIS
        /// ACCESS SUCCEED"</b>. <see cref="Translate"/> faults a hit with
        /// <c>StsAltPv</c> when an ALT access lacks parameter permission and with <c>StsWrPv</c> when a
        /// write lacks write permission; this returns <see cref="MmsResult.Hit"/> either way. That is
        /// right for its purpose - reading bytes out of a page for a dump, which neither permit blocks -
        /// and it is why there is no <c>isWrite</c> parameter: a write query is not expressible here, by
        /// construction rather than by oversight. If one is ever needed, add a separate query that
        /// returns the permits rather than widening this, because a caller holding
        /// <see cref="MmsResult.Hit"/> cannot tell a writable page from a write-protected one.</para>
        /// </remarks>
        public MmsResult TranslateForInspection(uint la, bool alt, out uint physical)
        {
            if (!PagingOn)
            {
                physical = la;                              // paging off: physical = logical
                return MmsResult.Bypass;
            }

            int index = TsbIndex(la, alt);
            uint tag = MakeTag(la, alt);

            // ONE copy of the lookup rule, shared with the live Translate.
            // It used to be duplicated here verbatim, which is a rule that drifts: any change
            // to the hashed-then-sequential order had to be made twice or the dumper would
            // silently disagree with the machine about where a page lives.
            int hitIndex = FindTsbSlot(index, tag, false, out bool _);

            if (hitIndex >= 0)
            {
                ref TsbEntry e = ref Tsb[hitIndex];
                physical = ((uint)e.Page << 11) | (la & 0x7FF);
                return MmsResult.Hit;
            }

            physical = 0;
            return MmsResult.Fault;
        }

        /// <summary>
        /// Latches a fault: the composed IMSTS/DMSTS status word - PAMT records the
        /// mode (0 = ALT, NEC-01 §3.17.8.2 bit 0; the walker reads it at 012077
        /// to choose the main/ALT arm), MWTR locks, the cause bit is
        /// <paramref name="cause"/> (TSEF, WRPV or ALTPV).
        /// </summary>
        /// <param name="la">
        /// The logical address.
        /// </param>
        /// <param name="index">
        /// The hashed place.
        /// </param>
        /// <param name="tag">
        /// The tag that was looked for.
        /// </param>
        /// <param name="alt">
        /// True for an access in the alternative domain.
        /// </param>
        /// <param name="cause">
        /// The bits that tell why.
        /// </param>
        /// <param name="compared">
        /// The place that was compared last.
        /// </param>
        /// <returns>
        /// Fault when it traps, and Presented when the trap is off.
        /// </returns>
        private MmsResult LatchFault(uint la, int index, uint tag, bool alt, uint cause, int compared)
        {
            if (FaultTraps)
            {
                // The lookup side of the write-vs-lookup comparison: the slot and tag
                // the RESTART computed, plus whether the slot was occupied by someone
                // else's tag (which is what sets FAS2A and steers the walker's arm).
                ref TranslationRow row = ref NextRow(TranslationEvent.Fault);
                row.LogicalAddress = la;
                row.Slot = index;
                row.Tag = tag;
                row.HeldValid = Tsb[index].Valid;
                row.HeldTag = Tsb[index].Tag;
                row.Cause = cause;
                row.Alternative = alt;
            }

            uint seg = la >> 27;
            uint sts = cause | StsMwtr | StsPqn | CompareStatus(index, tag, compared);     // locked, paging on
            if (!alt)
            {
                sts |= StsPamt;                             // 1 = normal mode, 0 = ALT
            }
            if (seg != (Cseg & 0x1F))
            {
                sts |= StsSmm0;                             // 0 = same segment (NEC-01: "are equal")
            }
            if (seg != 0)
            {
                sts |= StsSmm1;                             // 0 = zero segment
            }
            if (!(seg != 0 && seg != (Cseg & 0x1F)))
            {
                sts |= StsNews;                             // 0 = NEW segment (nonzero and != seg reg)
            }
            // ── WHY THIS IS AN ASSIGNMENT AND NOT AN OR (checked 2026-09-28).
            // It composes bits 0,1,2,5,6,7,8,9,10,11,24-28 here plus 13 through `cause`, and WIPES every
            // other bit NEC-01 §3.17.8.2 defines: 3 PUS, 4 WIP, 12 TSBC, 16-20 and 23 the
            // parity bits.
            //
            // Only TWO of the wiped bits are read by any microword in this store, and both are
            // CORRECT at zero given what is not modelled:
            //   bit 12 TSBC  "MSB clear is active (not completed)" - tested against BM#14 on both
            //     channels at the init clear poll (-> 010355). Zero means the clear has COMPLETED,
            //     which is what lets the poll fall through; there is no cache model to be mid-clear.
            //   bit 23 BUFFP "OR-ed parity error" - tested against BM#27 on both channels in the
            //     trap sorter (-> 011140 / 012207). Zero means no parity error, which is true:
            //     there is no parity model.
            // Everything else wiped (PUS, WIP, the parity detail bits) is never tested by a microword, but
            // 011210B and 011231B copy the whole word for the trap record.
            //
            // SO THIS IS NOT A LIVE DEFECT - it is latent, and here is the trigger: bit 8 MWTR is
            // DEFINED as "inclusive or of bits 6, 7, 9, 10, 23". It is set unconditionally above,
            // which is equivalent only while bit 23 is always zero. The moment parity is modelled,
            // MWTR must become a real OR that includes bit 23, and these bits must survive a latch
            // instead of being overwritten.
            Sts = sts;
            if (!FaultTraps)
            {
                return MmsResult.Presented;
            }

            Locked = true;
            FaultWasWrite = _translateIsWrite;
            return MmsResult.Fault;
        }

        /// <summary>
        /// Bit 4 of control register 1 (TSBFE): a fault of the memory management traps (5017 sheet 6, register 4B and gate 3A).
        /// </summary>
        internal bool FaultTraps => (Con1 & (1u << 4)) != 0;

        /// <summary>
        /// The status bits that tell how the last comparison went: 5 and 28, is the hashed place in use, and 24 to 27, which parts of the tag match. All are 0
        /// for yes (NEC-01, 3.17.8.2).
        /// </summary>
        /// <param name="index">
        /// The hashed place.
        /// </param>
        /// <param name="tag">
        /// The tag that was looked for.
        /// </param>
        /// <param name="compared">
        /// The place that was compared last.
        /// </param>
        /// <returns>
        /// The bits.
        /// </returns>
        private uint CompareStatus(int index, uint tag, int compared)
        {
            // Each match bit is for one byte of the tag: process and domain 0-4, domain 5-7 and segment, address 11-18, address 19-26.
            uint differs = Tsb[compared].Tag ^ tag;
            return (Tsb[index].Valid ? 0 : (uint)(MmsStatus.Used | MmsStatus.Usd))
                | ((differs & 0x000000FF) != 0 ? (uint)MmsStatus.Tsq0 : 0)
                | ((differs & 0x0000FF00) != 0 ? (uint)MmsStatus.Tsq1 : 0)
                | ((differs & 0x00FF0000) != 0 ? (uint)MmsStatus.Tsq2 : 0)
                | ((differs & 0xFF000000) != 0 ? (uint)MmsStatus.Tsq3 : 0);
        }

        // The access kind of the Translate call in progress, kept for LatchFault.
        private bool _translateIsWrite;

        /// <summary>
        /// True when the fault that locked this channel came from a WRITE access. Feeds
        /// TRAPINF bit 1 (see <see cref="Registers.TrapInf"/>).
        /// </summary>
        /// <remarks>
        /// T2.1, 2026-09-19. The swapper reads message bit 9 of the classic 46B record
        /// (link.22) as "write fault" and only then asks SINTRAN to allocate a page
        /// (LALLOPAGE); the composed status is TRAPINF&lt;&lt;8 | subtype, so bit 9 is TRAPINF
        /// bit 1. Without it every page fault on this lane reached the swapper as a read.
        /// </remarks>
        public bool FaultWasWrite;

        /// <summary>
        /// D,IPROCC / D,DPROCC: writes the process control register.
        /// </summary>
        /// <remarks>
        /// "Locked bits are unlocked when the memory management is turned off, or when the TSB is written into" (NEC-01 3.17.8.2). 5112 sheet 3 shows it for
        /// two flip-flops (9H): that of the TSB fault is held clear while PON is off, and FAS2A while FAS2 is off. FAS2A also selects the sequential part
        /// for the next access (SELF2), so one word with FAS2 off is enough to send the coming write to the hashed part; 012166B is such a word.
        /// </remarks>
        /// <param name="value">
        /// The value on the bus, 8 bits.
        /// </param>
        public void WriteProcc(uint value)
        {
            Procc = value & 0xFF;
            if (!PagingOn)
            {
                Sts &= ~StsFaults;
            }
            if ((Procc & ProccFas2) == 0)
            {
                Sts &= ~StsFas2A;
            }
        }

        /// <summary>
        /// D,ITSB / D,DTSB: writes the TSB entry at the last PRESENTED slot -
        /// page = value bits 13-0, tag = the presented tag, permits composed
        /// from the CSEG protect bits the walker wrote just before (milestone
        /// 6b: CSEG bit 7 "0: Write permitted" / bit 6 "0: Parameter access
        /// permitted", NEC-01 §3.17.8.11; the walker composed them at
        /// 012135-012137 as the COMPLEMENT of capability bits 15-14 - the
        /// "microprogram moves the capability WPM bit into the TSB WPM-bit"
        /// mechanism of ND-05.020.01 Table 12) - and sets the fault bits back
        /// ("Locked bits are unlocked when ... the TSB is written into",
        /// NEC-01 §3.17.8.2). It does not end the blocking of the channel: only
        /// bit 3 of control register 1 does that (5017 sheet 6, 17F).
        /// </summary>
        public void TsbWrite(uint value)
        {
            // ── WHICH SLOT (milestone 2026-08-22, NEC-01 §3.17.8.15). The buffer
            // index is NOT always the computed hash. "The 8-bit index may be read
            // and checked. ... Either the computed index for the hashed part of
            // TSB is read, or ISTSB/DSTSB. This depends upon the value of bit 13
            // (FAS2A) of the status register. If this bit is 1, ISNSB/DTSNB is
            // read. If it is 0, the computed index for the hashed part is read."
            //
            // FAS2A means "searched the sequential section and did not find it"
            // (§3.17.8.2 bit 13), which only happens on a HASHED COLLISION - the
            // sequential search runs only when TSEF=1, FAS2=1 and the hashed slot
            // is occupied. So the hardware routes the refill of a collision into
            // the sequential section automatically, and the microcode never has
            // to say where the entry goes.
            //
            // Until this existed, EVERY write went to the hashed slot, so two
            // colliding addresses evicted each other forever and the machine
            // livelocked - measured in boot gate 5 as 45580 walks stuck on one
            // instruction. Our Translate already SEARCHED the sequential section,
            // so the model contradicted itself: nothing could ever populate what
            // it searched (pinned by MmsHashTests).
            //
            // Two arms of the microprogram write after such a collision. 012170B adds the entry to the sequential part and raises DSTSB past
            // it (012171B, 012175B). 012166B switches FAS2 off, which clears FAS2A (see WriteProcc), 012167B switches it on again, and 012154B
            // then writes the hashed place and empties the sequential part (012157B).
            bool sequential = (Sts & StsFas2A) != 0;
            int slot = sequential
                ? PartBase + SequentialBase + (int)(Stsb & 0xFF)
                : PresentedIndex;
            // The top of the sequential part is a register of 8 bits (NEC-01 3.17.8.14), so the place is always one of the 256 of this part and
            // the hardware has no case of its own for a full part. The microprogram keeps it from filling: 012171B adds one to the top,
            // 012172B tests bit 8 of the sum, and on a carry 012173B goes to 012176B and not on to 012174B and 012175B, which store the new top.
            LastWriteSlot = slot;
            ref TsbEntry e = ref Tsb[slot];
            e.Valid = true;
            e.Tag = PresentedTag;
            e.Page = (ushort)(value & 0x3FFF);
            e.Permit = (byte)((value >> 14) & 3);           // raw D,xTSB top bits - diagnostics only (item 40)
            e.WritePermit = (Cseg & 0x80) == 0;             // CSEG bit 7: 0 = write permitted
            e.ParamPermit = (Cseg & 0x40) == 0;             // CSEG bit 6: 0 = parameter access permitted
            // The write side of the comparison: where the entry actually landed.
            ref TranslationRow row = ref NextRow(TranslationEvent.Write);
            row.Slot = slot;
            row.HashedSlot = PresentedIndex;
            row.Sequential = sequential;
            row.Tag = PresentedTag;
            row.Page = e.Page;
            row.Value = value;
            row.WritePermit = e.WritePermit;
            row.ParameterPermit = e.ParamPermit;
            Sts &= ~(StsFaults & ~StsFas2A);
        }

        /// <summary>
        /// IMCNTR/DMCNTR strobe (the D,ICINHLU/DCINHLU destination): bit 4 =
        /// clear the whole TSB (the init loop's 20B value and the walker reset
        /// arm 012200), which also sets the faults back. The clear completes instantly -
        /// STS bit 12 (TSBC) never reads 1, which is exactly what lets the
        /// init polls fall through. Milestone 12: bit 9 = "Start to read
        /// IWIPGU or DWIPGU" (ND-30.013.02 §3.17.8.6): loads the broadside
        /// buffer with the 16-page group at the presented address from the
        /// PROCC-bit-7-selected table - the RPGU/RWIP group read (010622/
        /// 010627) and the ZPGU/ZWIP read-modify-write head (010640/010627).
        /// Synchronous here (real hardware "starts" the read; the microcode's
        /// own delay call 010625->010624 is the settle time).
        /// </summary>
        public void McntrWrite(uint value)
        {
            if ((value & (1u << 4)) != 0)
            {
                for (int i = 0; i < Tsb.Length; i++)
                {
                    Tsb[i].Valid = false;
                }
                Sts &= ~(StsFaults & ~StsFas2A);
            }
            if ((value & (1u << 9)) != 0)
            {
                WipguBuffer = BroadsideTable[BroadsideGroup];
            }
        }

        /// <summary>
        /// D,ICON1 / D,DCON1: writes control register 1 (register 4B of the cache control board, 5017 sheet 6; bits in NEC-01 3.17.4.2).
        /// </summary>
        /// <remarks>
        /// Bits 0 and 1 choose the cache module that <see cref="Sts1"/> shows. Bit 3, "clear block", is not kept: with the write clock it gives OCLE, which ends the
        /// blocking (flip-flop 17F) and clears the timeout (2H, sheet 4). Bit 4 lets a fault of the memory management trap and bit 7 a timeout. The
        /// faults themselves are on the other board and stay until the next address or until paging is off.
        /// </remarks>
        /// <param name="value">
        /// The value on the bus, 8 bits.
        /// </param>
        public void Con1Write(uint value)
        {
            Con1 = value;
            if ((value & (1u << 3)) != 0)
            {
                Sts1Upper &= ~(1u << 10);
                Locked = false;
            }
        }

        // The bits that stay until the next address, until paging is off, or until the TSB is written (NEC-01 3.17.8.2).
        private const uint StsFaults = StsTsef | StsFas2A | StsMwtr | StsAltPv | StsWrPv;
    }

    /// <summary>How an <see cref="MmsChannel.Translate"/> request resolved.</summary>
    public enum MmsResult
    {
        /// <summary>Paging off - physical = logical.</summary>
        Bypass = 0,

        /// <summary>TSB hit - physical address produced.</summary>
        Hit = 1,

        /// <summary>A fault that traps - latched, channel blocked, NO memory access;
        /// the caller raises the S2 failure bit.</summary>
        Fault = 2,

        /// <summary>The channel is blocked, or the access has a fault and the trap is off
        /// (the walker's probe) - NO memory access, no new S2 edge.</summary>
        Presented = 3,
    }
}
