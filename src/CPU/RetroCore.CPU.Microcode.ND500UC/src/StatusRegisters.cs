using System;

namespace RetroCore.CPU.Microcode.ND500UC
{
    /// <summary>
    /// The bits of the trap information register (22G, 5109 sheet 6). A trap stops word W+1, the one after W.
    /// </summary>
    [System.Flags]
    public enum TrapInformation : uint
    {
        /// <summary>Nothing.</summary>
        None = 0,

        /// <summary>EOP: W had PRF,EOP.</summary>
        EndOfOperation = 1u << 0,

        /// <summary>SWR: the last request for data was a write.</summary>
        Write = 1u << 1,

        /// <summary>IGNTR, active low: the trace bits count. Off after the return from a trap routine, until the next instruction has ended.</summary>
        TraceCounts = 1u << 2,

        /// <summary>SALT: the last request for data was in the alternative domain.</summary>
        Alternative = 1u << 3,

        /// <summary>PEOP: W+1, the word that was stopped, has PRF,EOP.</summary>
        StoppedAtEndOfOperation = 1u << 4,

        /// <summary>LOOP: a loop where the prefetch has moved P and the index is not stored yet.</summary>
        Loop = 1u << 5,

        /// <summary>EXT, active low: there was no request from outside.</summary>
        NoOutsideRequest = 1u << 6,

        /// <summary>ATDLY: the prefetch asked for data in W, which had PRF,EOP. An address trap belongs to the next instruction.</summary>
        AddressTrapIsNext = 1u << 7,
    }

    // ─────────────────────────────────────────────────────────────────────────
    // ND-500 status, control and memory-management register bit layouts.
    //
    // EVERY bit description in this file is copied from the manual, not inferred:
    //
    //   $RETRO_REPOS\ND500UC\manuals\NEC-01 - ND-500 course.md
    //   section 3.17.x, "A short list of registers, IOX instructions etc."
    //
    // The section and the .md line number are given on each enum so the table can
    // be re-read rather than trusted. Where the manual's own text is ambiguous or
    // the Markdown conversion garbled it, that is called out in the comment - it
    // is NOT quietly cleaned up.
    //
    // Authority note: the control-store listing (CONT-STORE-10611.LISTING.TXT)
    // and the SINTRAN carve outrank these manuals for BEHAVIOUR. But for a
    // HARDWARE register layout the manual is usually the only source that exists,
    // and a bit table read here beats an inference every time.
    //
    // These enums are DOCUMENTATION of the bit positions the engine already uses
    // as bare numbers (Regs.S1, Regs.S2, MmsChannel.Sts, ...). Introducing them
    // changes no behaviour; they exist so the next person does not have to guess
    // what "S2 bit 4" or "STS bit 6" means, and so a wrong guess is refutable.
    // ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// S1, the 32-bit (trap) status register. NEC-01 section 3.17.2, line 2753.
    /// <para>The manual: "Only bits 9-31 can give a trap. If one of bits 9-29 is
    /// to give a trap, the corresponding bit must be set in the trap enable (TE)
    /// register."</para>
    /// <para>Also from 3.17.2, and it matters for the microcode: "If bits are
    /// going to be set in S1 by software, two mnemonics can be used. <c>D,XST1</c>
    /// must be used to set the bits 17-19, 21-24, or 30-31. <c>D,S1</c> must be
    /// used to set the other bits." That is why the store carries both
    /// destinations.</para>
    /// <para>Bits 5-8 are the ordinary condition flags, which is what makes
    /// <c>BM#10</c> (bit 8) the K flag the monitor-call answer path delivers.</para>
    /// </summary>
    [Flags]
    public enum S1Status : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        // Bit 0: "Not used" (manual's words).

        /// <summary>Bit 1 - Privileged instruction allowed.</summary>
        PrivilegedInstructionAllowed = 1u << 1,
        /// <summary>Bit 2 - Part done.</summary>
        PartDone = 1u << 2,
        /// <summary>Bit 3 - Instruction reference.</summary>
        InstructionReference = 1u << 3,
        /// <summary>Bit 4 - Process switch disable.</summary>
        ProcessSwitchDisable = 1u << 4,

        // ── Condition flags ──
        /// <summary>Bit 5 - Zero.</summary>
        Zero = 1u << 5,
        /// <summary>Bit 6 - Carry.</summary>
        Carry = 1u << 6,
        /// <summary>Bit 7 - Sign.</summary>
        Sign = 1u << 7,
        /// <summary>Bit 8 - Flag. (The "K" flag in monitor-call vocabulary; the
        /// answer path tests it as <c>BM#10</c> = bit 8.)</summary>
        Flag = 1u << 8,

        // ── Trappable from here down (bit 9 and above) ──
        /// <summary>Bit 9 - Overflow.</summary>
        Overflow = 1u << 9,

        // Bit 10: "Not used" (manual's words).

        /// <summary>Bit 11 - Invalid operation.</summary>
        InvalidOperation = 1u << 11,
        /// <summary>Bit 12 - Divide by zero.</summary>
        DivideByZero = 1u << 12,
        /// <summary>Bit 13 - Floating underflow.</summary>
        FloatingUnderflow = 1u << 13,
        /// <summary>Bit 14 - Floating overflow.</summary>
        FloatingOverflow = 1u << 14,
        /// <summary>Bit 15 - BCD overflow.</summary>
        BcdOverflow = 1u << 15,
        /// <summary>Bit 16 - Illegal operand value.</summary>
        IllegalOperandValue = 1u << 16,

        /// <summary>Bit 17 - Single instruction trap. (Set via <c>D,XST1</c>.)</summary>
        SingleInstructionTrap = 1u << 17,
        /// <summary>Bit 18 - Branch trap. (Set via <c>D,XST1</c>.)</summary>
        BranchTrap = 1u << 18,
        /// <summary>Bit 19 - Call trap. (Set via <c>D,XST1</c>.)</summary>
        CallTrap = 1u << 19,

        /// <summary>Bit 20 - Breakpoint instruction trap.</summary>
        BreakpointInstructionTrap = 1u << 20,

        /// <summary>Bit 21 - Address trap fetch. (Set via <c>D,XST1</c>.)</summary>
        AddressTrapFetch = 1u << 21,
        /// <summary>Bit 22 - Address trap read. (Set via <c>D,XST1</c>.)</summary>
        AddressTrapRead = 1u << 22,
        /// <summary>Bit 23 - Address trap write. (Set via <c>D,XST1</c>.)</summary>
        AddressTrapWrite = 1u << 23,
        /// <summary>Bit 24 - Address zero access. (Set via <c>D,XST1</c>.)</summary>
        AddressZeroAccess = 1u << 24,

        /// <summary>Bit 25 - Descriptor range.</summary>
        DescriptorRange = 1u << 25,
        /// <summary>Bit 26 - Illegal index.</summary>
        IllegalIndex = 1u << 26,
        /// <summary>Bit 27 - Stack overflow.</summary>
        StackOverflow = 1u << 27,
        /// <summary>Bit 28 - Stack underflow.</summary>
        StackUnderflow = 1u << 28,
        /// <summary>Bit 29 - Programmed trap.</summary>
        ProgrammedTrap = 1u << 29,

        /// <summary>Bit 30 - Disable process switch timeout. (Set via <c>D,XST1</c>.)</summary>
        DisableProcessSwitchTimeout = 1u << 30,
        /// <summary>Bit 31 - Disable process switch error. (Set via <c>D,XST1</c>.)</summary>
        DisableProcessSwitchError = 1u << 31
    }

    /// <summary>
    /// S2, the 12-bit (trap) status register. NEC-01 section 3.17.3, line 2802.
    /// <para>This is the register the trap system FORCES the microprogram counter
    /// on (see <c>S2ForcingMask</c> in CpuND500UC).</para>
    /// <para><b>Bits 4 and 7 are "Not used" - the manual's own words - and that is
    /// load-bearing, not trivia.</b> The microcode's fault sorter escalates a fault
    /// to the swapper on <b>bit 4</b> at <c>011375B</c>/<c>011376B</c>, and no
    /// microword anywhere ORs <c>BM#4</c> into S2 (the only S2 bit-set writes in
    /// CONT-STORE-10611 are <c>BM#1</c>, <c>BM#2</c>, <c>BM#3</c>, <c>BM#10</c>).
    /// Bit 4 is therefore a MICROCODE-PRIVATE marker riding in a reserved
    /// hardware bit: <c>011635B</c> loads the trap number into BMR, <c>011636B</c>
    /// stores the one-hot decode into <c>AL#16</c>, and <c>011374B</c> pushes
    /// <c>AL#16</c> into S2. So "S2 bit 4" means "trap number 4".</para>
    /// </summary>
    [Flags]
    public enum S2TrapStatus : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bit 0 - Index scaling error.</summary>
        IndexScalingError = 1u << 0,
        /// <summary>Bit 1 - Illegal instruction code. (Raised by the carved
        /// illegal-instruction entry <c>000453B</c>.)</summary>
        IllegalInstructionCode = 1u << 1,
        /// <summary>Bit 2 - Illegal operand specifier.</summary>
        IllegalOperandSpecifier = 1u << 2,
        /// <summary>Bit 3 - Instruction sequence error.</summary>
        InstructionSequenceError = 1u << 3,

        /// <summary>Bit 4 - manual says "Not used". Never set by hardware; the
        /// microcode uses it as its own escalate-to-swapper marker. See the class
        /// comment above.</summary>
        MicrocodePrivateBit4 = 1u << 4,

        /// <summary>Bit 5 - Activate from ND-100. (IDLE loop dispatches this to
        /// the ACTIVATE handler.)</summary>
        ActivateFromNd100 = 1u << 5,
        /// <summary>Bit 6 - Terminate from ND-100.</summary>
        TerminateFromNd100 = 1u << 6,

        /// <summary>Bit 7 - manual says "Not used".</summary>
        NotUsedBit7 = 1u << 7,

        /// <summary>Bit 8 - Instruction failure (PV, MOR, CPE, MME, MSE, PCE).</summary>
        InstructionFailure = 1u << 8,
        /// <summary>Bit 9 - Data failure.</summary>
        DataFailure = 1u << 9,
        /// <summary>Bit 10 - Power fail.</summary>
        PowerFail = 1u << 10,
        /// <summary>Bit 11 - Processor fault.</summary>
        ProcessorFault = 1u << 11
    }

    /// <summary>
    /// IMSTS / DMSTS - the memory management status registers, read by
    /// <c>A,XD,ICINHLL</c> (631B) and <c>A,XD,DCINHLL</c> (651B).
    /// NEC-01 section 3.17.8.2, line 2970.
    /// <para>The manual closes the section with: "Locked bits are unlocked when
    /// the memory management is turned off, or when the TSB is written into."
    /// That is about these bits. The blocking of the channel (status register 0, bit 7)
    /// ends with bit 3 of control register 1 only.</para>
    /// <para>The fault sorter reads TSEF (bit 6) and BUFFP (bit 23) here -
    /// <c>011127B</c>/<c>011130B</c> on the data side, <c>011134B</c>/<c>011135B</c>
    /// on the instruction side.</para>
    /// </summary>
    [Flags]
    public enum MmsStatus : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bit 0 PAMT - "0: ALT mode. Locked by TSB-fault."</summary>
        Pamt = 1u << 0,
        /// <summary>Bit 1 SMM0 - "0: SSEQ (same segm). Locked by TSB-fault. The
        /// segment register and bits 31-27 of the logical address are equal."</summary>
        Smm0 = 1u << 1,
        /// <summary>Bit 2 SMM1 - "0: SSEQ (zero segm). Locked by TSB fault. Bits
        /// 31-27 of the logical address are zero."</summary>
        Smm1 = 1u << 2,
        /// <summary>Bit 3 PUS - "1: Real-addressed page is used."</summary>
        Pus = 1u << 3,
        /// <summary>Bit 4 WIP - "1: Real-addressed page is written into."</summary>
        Wip = 1u << 4,
        /// <summary>Bit 5 USED - "0: Used. Dynamic USED-status of the hashed part
        /// of TSB. Only valid if bit 13=0."</summary>
        Used = 1u << 5,
        /// <summary>Bit 6 TSEF - "1: TSB-fault (PQNF=0; 0: PQNF=1: 1 if bit 5=1 or
        /// not match)." The manual's parenthetical is garbled in the conversion;
        /// the usable fact is TSEF = TSB fault, and the sorter tests exactly this
        /// bit at <c>011134B</c>.</summary>
        Tsef = 1u << 6,
        /// <summary>Bit 7 NEWS - "0: New segment (1 when DMSTS). Its 31-27 of the
        /// logical address are not all zero, and they are not equal to bits 4-0 of
        /// the segment register."</summary>
        News = 1u << 7,
        /// <summary>Bit 8 MWTR - "1: MM-trap (locked). Inclusive or of bits 6, 7,
        /// 9, 10, 23." This is the bit STS0 bit 4 mirrors.</summary>
        Mwtr = 1u << 8,
        /// <summary>Bit 9 ALTPV - "1: ALT protect violation."</summary>
        AltPv = 1u << 9,
        /// <summary>Bit 10 WRPV - "1: Write protect violation."</summary>
        WrPv = 1u << 10,
        /// <summary>Bit 11 PQN - "1: Paging on."</summary>
        Pqn = 1u << 11,
        /// <summary>Bit 12 TSBC - "1: MSB clear is active (not completed)."
        /// (Read "MSB" as TSB - the init poll waits on this.)</summary>
        Tsbc = 1u << 12,
        /// <summary>Bit 13 FAS2A - "1: Match not found in sequential TSB, if TSB
        /// fault. Sequential TSB is accessed only if TSEF = 1 and if FAS2 = 1 (in
        /// IPROCC/DPROCC) and if USED = 0 (in actual hashed TSB entry)."</summary>
        Fas2a = 1u << 13,

        // Bits 14, 15: "SPARE - Not defined."

        /// <summary>Bit 16 SP0 - "1: Parity error 0 (PROC0-2, DCM0-4)."</summary>
        ParityError0 = 1u << 16,
        /// <summary>Bit 17 SP1 - "1: Parity error 1 (DOMS-7, SEQ0-4, ADI9-26)."</summary>
        ParityError1 = 1u << 17,
        /// <summary>Bit 18 SP2 - "1: Parity error 2 (ADII-18)."</summary>
        ParityError2 = 1u << 18,
        /// <summary>Bit 19 SP3 - "1: Parity error 3 (BSG0-15)."
        /// <para>NOTE: the manual's table lists bit 19 TWICE - once as SP3 and
        /// once as "Page number + two dummy bits". That is a conversion/printing
        /// artifact in the source; it is recorded here rather than silently
        /// resolved, because which reading is right is NOT established.</para></summary>
        ParityError3 = 1u << 19,
        /// <summary>Bit 20 SP4 - "1: Parity error 4 (the three permit bits). See
        /// ICS2G/DCS2G, bits 5-7."</summary>
        ParityError4 = 1u << 20,

        // Bits 21, 22: "SPARE - 0".

        /// <summary>Bit 23 BUFFP - "1: OR-ed parity error (0 if PQN=0 or not
        /// used)." Tested by the sorter at <c>011135B</c>.</summary>
        Buffp = 1u << 23,
        /// <summary>Bit 24 TSQ0 - "0: Match on PROC and DOM bit 0-4."</summary>
        Tsq0 = 1u << 24,
        /// <summary>Bit 25 TSQ1 - "0: Match on SEGPM (or bits 27-31) and DOM bit 5-7."</summary>
        Tsq1 = 1u << 25,
        /// <summary>Bit 26 TSQ2 - "0: Match on log. addr. bits 11-18."</summary>
        Tsq2 = 1u << 26,
        /// <summary>Bit 27 TSQ3 - "0: Match on log. addr. bits 19-26."</summary>
        Tsq3 = 1u << 27,
        /// <summary>Bit 28 USD - "0: used. Static USD-status of the hashed part of
        /// TSB."</summary>
        Usd = 1u << 28

        // Bits 29, 30, 31: "SPARE - Not defined."
    }

    /// <summary>
    /// DSTS0 / ISTS0 - data and instruction memory status register 0.
    /// NEC-01 section 3.17.4.1, line 2833. Section 3.17.4.3 (line 2908) says the
    /// instruction registers "have the same format as the data memory status
    /// registers", so one enum serves both.
    /// <para>Bits 0-3 are FIELDS, not flags - use the masks below.</para>
    /// </summary>
    [Flags]
    public enum MemoryStatus0 : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bits 0-1 - Partition number.</summary>
        PartitionNumberMask = 0x3u,
        /// <summary>Bits 2-3 - Number of partitions ("0-3 means 1-4").</summary>
        PartitionCountMask = 0x3u << 2,

        /// <summary>Bit 4 - TSB-fault. (Mirrors MMS MWTR; the sorter's first
        /// instruction-side test at <c>011133B</c> reads this.)</summary>
        TsbFault = 1u << 4,
        /// <summary>Bit 5 - Memory parity error.</summary>
        MemoryParityError = 1u << 5,
        /// <summary>Bit 6 - Cache parity error + illegal use of cache.</summary>
        CacheParityErrorOrIllegalUse = 1u << 6,
        /// <summary>Bit 7 - Blocked. "If this bit is 1, then bits 8-15 in DSTS0 and
        /// bits 12-15 in DSTS1 will be blocked (they will not change)."</summary>
        Blocked = 1u << 7,

        /// <summary>Bit 8 - Cache parity error, cache module 0.</summary>
        CacheParityModule0 = 1u << 8,
        /// <summary>Bit 9 - Cache parity error, cache module 1.</summary>
        CacheParityModule1 = 1u << 9,
        /// <summary>Bit 10 - Cache parity error, cache module 2.</summary>
        CacheParityModule2 = 1u << 10,
        /// <summary>Bit 11 - Cache parity error, cache module 3.</summary>
        CacheParityModule3 = 1u << 11,

        /// <summary>Bit 12 - Memory parity error, module 0.</summary>
        MemoryParityModule0 = 1u << 12,
        /// <summary>Bit 13 - Memory parity error, module 1.</summary>
        MemoryParityModule1 = 1u << 13,
        /// <summary>Bit 14 - Memory parity error, module 2.</summary>
        MemoryParityModule2 = 1u << 14,
        /// <summary>Bit 15 - Memory parity error, module 3.</summary>
        MemoryParityModule3 = 1u << 15
    }

    /// <summary>
    /// DSTS1 / ISTS1 - data and instruction memory status register 1.
    /// NEC-01 section 3.17.4.1, line 2833.
    /// </summary>
    [Flags]
    public enum MemoryStatus1 : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bit 0 - Memory parity error, byte 0 (bits 7-0).</summary>
        MemoryParityByte0 = 1u << 0,
        /// <summary>Bit 1 - Memory parity error, byte 1 (bits 15-8).</summary>
        MemoryParityByte1 = 1u << 1,
        /// <summary>Bit 2 - Memory parity error, byte 2 (bits 23-16).</summary>
        MemoryParityByte2 = 1u << 2,
        /// <summary>Bit 3 - Memory parity error, byte 3 (bits 31-24).</summary>
        MemoryParityByte3 = 1u << 3,

        /// <summary>Bit 4 - Cache parity error, byte 0 (bits 7-0).</summary>
        CacheParityByte0 = 1u << 4,
        /// <summary>Bit 5 - Cache parity error, byte 1 (bits 15-8).</summary>
        CacheParityByte1 = 1u << 5,
        /// <summary>Bit 6 - Cache parity error, byte 2 (bits 23-16).</summary>
        CacheParityByte2 = 1u << 6,
        /// <summary>Bit 7 - Cache parity error, byte 3 (bits 31-24).</summary>
        CacheParityByte3 = 1u << 7,

        /// <summary>Bits 8-9 - Cache module number (0-3).</summary>
        CacheModuleNumberMask = 0x3u << 8,

        /// <summary>Bit 10 - Memory timeout. (If set, "some of the bits 0-7" of
        /// DSTS2 will also be 1.)</summary>
        MemoryTimeout = 1u << 10,
        /// <summary>Bit 11 - Illegal partition setting.</summary>
        IllegalPartitionSetting = 1u << 11,

        /// <summary>Bit 12 - Cache control parity error, byte 0.</summary>
        CacheControlParityByte0 = 1u << 12,
        /// <summary>Bit 13 - Cache control parity error, byte 1.</summary>
        CacheControlParityByte1 = 1u << 13,
        /// <summary>Bit 14 - Cache control parity error, byte 2.</summary>
        CacheControlParityByte2 = 1u << 14,

        /// <summary>Bit 15 - Cache clear is active.</summary>
        CacheClearActive = 1u << 15
    }

    /// <summary>
    /// D0CN0 / IC0N0 - memory control register 0. NEC-01 section 3.17.4.2, line
    /// 2886 (3.17.4.4 says the instruction twin has the same format).
    /// </summary>
    [Flags]
    public enum MemoryControl0 : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bits 0-1 - Select (the first) partition number.</summary>
        FirstPartitionMask = 0x3u,
        /// <summary>Bits 2-3 - Number of partitions ("0-3 means 1-4").</summary>
        PartitionCountMask = 0x3u << 2,
        /// <summary>Bit 4 - Cache disable. The manual adds: "(must be zero)".</summary>
        CacheDisable = 1u << 4
    }

    /// <summary>
    /// D0CN1 / IC0N1 - memory control register 1. NEC-01 section 3.17.4.2, line 2886.
    /// </summary>
    [Flags]
    public enum MemoryControl1 : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bits 0-1 - Select cache module no. for bits 0-7. (Manual also
        /// writes "DSWS1." here.)</summary>
        CacheModuleSelectMask = 0x3u,
        /// <summary>Bit 2 - HIC (hit in cache).</summary>
        HitInCache = 1u << 2,
        /// <summary>Bit 3 - Clear block.</summary>
        ClearBlock = 1u << 3,
        /// <summary>Bit 4 - ISB trap enable.</summary>
        IsbTrapEnable = 1u << 4,
        /// <summary>Bit 5 - Memory parity error trap enable.</summary>
        MemoryParityTrapEnable = 1u << 5,
        /// <summary>Bit 6 - Cache parity error trap enable.</summary>
        CacheParityTrapEnable = 1u << 6,
        /// <summary>Bit 7 - Memory out of range trap enable.</summary>
        MemoryOutOfRangeTrapEnable = 1u << 7
    }

    /// <summary>
    /// MMOD - the memory modus register. NEC-01 section 3.17.5, line 2916.
    /// <para>Bit 5 is the one the microcode drives constantly: it is what puts the
    /// memory management into the page-op presentation mode the PGU/WIP bodies
    /// and the I-walker's probe rely on.</para>
    /// </summary>
    [Flags]
    public enum MemoryModus : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bit 0 - Alternative address area (default).</summary>
        AlternativeAddressAreaDefault = 1u << 0,
        /// <summary>Bit 1 - Alternative address area selected by AIMMOD.</summary>
        AlternativeAddressAreaByAimmod = 1u << 1,
        /// <summary>Bit 2 - Lock until write. The manual adds: "(not used yet)".</summary>
        LockUntilWrite = 1u << 2,
        /// <summary>Bit 3 - Data do not use cache.</summary>
        DataDoNotUseCache = 1u << 3,
        /// <summary>Bit 4 - Instruction do not use cache.</summary>
        InstructionDoNotUseCache = 1u << 4,
        /// <summary>Bit 5 - Instruction memory reference from micro code.</summary>
        InstructionReferenceFromMicrocode = 1u << 5
    }

    /// <summary>
    /// IMCNTR / DMCNTR - memory management control registers.
    /// NEC-01 section 3.17.8.6, line 3032. The manual lists only two bits.
    /// </summary>
    [Flags]
    public enum MmsControl : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bit 4 - "Clear MFSB or DMSB." (Read as the TSB clear strobe;
        /// the engine's D,ICINHLU 1420B path uses exactly this bit.)</summary>
        ClearTsb = 1u << 4,
        /// <summary>Bit 9 - "Start to read IWIPGU or DWIPGU." (The broadside
        /// WIP/PGU buffer load strobe.)</summary>
        StartReadWipgu = 1u << 9
    }

    /// <summary>
    /// IPROCC / DPROCC - process control registers.
    /// NEC-01 section 3.17.8.8, line 3049.
    /// </summary>
    [Flags]
    public enum ProcessControl : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bits 0-2 - PROC0..PROC2, the process number.</summary>
        ProcessNumberMask = 0x7u,

        /// <summary>Bit 3 PON - Paging on.</summary>
        PagingOn = 1u << 3,
        /// <summary>Bit 4 TSB - "Disable TSB. 1: writing into TSB, 0: reading."</summary>
        DisableTsb = 1u << 4,
        /// <summary>Bit 5 HX8 - "Bit 8 of TSB address (TSB has two ident. parts)."</summary>
        TsbAddressBit8 = 1u << 5,
        /// <summary>Bit 6 FAS2 - "Enable use of sequential TSB (SNSB)." Gates the
        /// sequential-TSB walk together with MMS TSEF and USED (see FAS2A).</summary>
        EnableSequentialTsb = 1u << 6,
        /// <summary>Bit 7 SWP - "Select WIP-part of IWPFGU/DWPFGU (default 0)."</summary>
        SelectWipPart = 1u << 7
    }

    /// <summary>
    /// ICSEG / DCSEG - current segment registers, and IASEG / DASEG, their
    /// alternative twins. NEC-01 sections 3.17.8.11 (line 3072) and 3.17.8.12.
    /// <para>"Two 8-bit registers, containing the current segment number in bits
    /// 0-4, and the protect status in bits 5-7."</para>
    /// <para>Naming note from the manual, worth keeping because the two manuals
    /// disagree: "In the ND-500 Reference Manual, CSEG is called CES (Current
    /// Executing Segment)" and ASEG is called CAS. Likewise DOMR is CED (Current
    /// Executing Domain) and ADOM is CAD (3.17.8.9 / 3.17.8.10).</para>
    /// <para>All three protect bits are ACTIVE-HIGH FOR DENIAL - 0 permits.</para>
    /// </summary>
    [Flags]
    public enum SegmentRegister : uint
    {
        /// <summary>No bits set.</summary>
        None = 0,

        /// <summary>Bits 0-4 - segment number.</summary>
        SegmentNumberMask = 0x1Fu,

        /// <summary>Bit 5 - "0: Shared segment status. 1: Not shared".</summary>
        NotShared = 1u << 5,
        /// <summary>Bit 6 - "0: Parameter access permitted. 1: Not permitted".</summary>
        ParameterAccessNotPermitted = 1u << 6,
        /// <summary>Bit 7 - "0: Write permitted. 1: Not permitted".</summary>
        WriteNotPermitted = 1u << 7
    }
}
