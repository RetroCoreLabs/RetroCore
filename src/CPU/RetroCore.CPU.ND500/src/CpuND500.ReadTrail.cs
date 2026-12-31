using System;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// THE DATA-READ TRAIL (2026-08-23).
    ///
    /// WHY IT EXISTS. The instruction trace records P, opcode, B, R and W1 - what the
    /// CPU RETIRED. It does NOT record the effective address of any operand, nor what
    /// the memory system handed back, nor whether the address was translated through
    /// the segment tables or fell through to identity. Every question about the
    /// swapper's fill-pattern contamination has been a question about exactly those
    /// four things, and each one has so far cost a fresh 5-minute boot to answer,
    /// because the answer was never in the log.
    ///
    /// The lesson written up in `log-state-not-just-behaviour`: dump the state ONCE
    /// and later questions become greps instead of runs. This is that instrument for
    /// data reads.
    ///
    /// It records every read - byte, halfword and word - as
    ///     P, width, virtual address, physical address, translated?, value
    /// in a RING (never a first-N cap: on this boot the interesting failure is at tick
    /// ~4.2M while the swapper's own startup generates hits from ~165k, so a first-N
    /// cap fills long before the failure - see `diagnostic-rings-not-first-n-caps`).
    /// The ring FREEZES together with the instruction trace, so it ends ON the event
    /// rather than rolling past it while the trap handler prints.
    ///
    /// Cost when off (ReadTrailDepth = 0, the default): one null check per read.
    /// No LINQ, no foreach, no per-read allocation - flat arrays and a head index.
    /// </summary>
    public partial class CpuND500
    {
        private uint[] _rtPc;          // P at the moment of the read
        private uint[] _rtVirtual;     // effective virtual address asked for
        private uint[] _rtPhysical;    // what it resolved to
        private uint[] _rtValue;       // what memory handed back
        private byte[] _rtWidth;       // 1, 2 or 4 bytes
        private bool[] _rtTranslated;  // true = the data MMU was on for this access
        private bool[] _rtWrite;      // true = a store, false = a load

        /// <summary>
        /// Position on the SHARED <see cref="Nd500EventClock"/> for each access.
        /// </summary>
        /// <remarks>
        /// The ring freezes with the instruction trace, so it ends ON the event - but it carries
        /// no absolute position, and without one you cannot tell WHICH events it covers.
        /// MEASURED 2026-08-29: a trail frozen at one investigation's address was read as evidence
        /// about a fault 40 events earlier, and the only honest answer was "this window never
        /// reached that point". A stamp makes that answerable instead of arguable.
        /// </remarks>
        private long[] _rtSeq;         // shared-event-clock position of each access

        /// <summary>
        /// True when this access NEVER HAPPENED: its translation faulted and no trap was
        /// dispatched, so a read returned zero and a write stored nothing.
        /// </summary>
        /// <remarks>
        /// WHY THE TRAIL HAS TO CARRY THESE. Until 2026-08-29 the trail recorded only accesses
        /// that MAPPED - the recording call sits after the successful translation, and the fault
        /// branch returns before reaching it. So a trail of a cell that faulted intermittently
        /// showed nothing but the reads that worked, all correct, and it was read as "every read
        /// returns the right value, so the memory is fine". The one read that mattered was
        /// STRUCTURALLY ABSENT: an instrument that logs successes cannot report a failure, and
        /// its silence about the failure looks exactly like evidence there was none.
        /// </remarks>
        private bool[] _rtFaulted;     // the translation failed for this access
        private bool[] _rtAborted;     // ...AND that failure unwound the instruction
        private int _rtNext;           // next slot to write
        private int _rtCount;          // entries written, saturating at capacity

        /// <summary>
        /// Number of data reads to keep, or 0 to disable the trail (the default).
        /// Setting a positive value allocates the ring once and clears any previous
        /// contents. Keep it modest - a very large instruction ring destabilised this
        /// harness once (see TraceFreezeAtAddress), so treat depth as a budget, not a
        /// free parameter.
        /// </summary>
        public int ReadTrailDepth
        {
            get => _rtPc == null ? 0 : _rtPc.Length;
            set
            {
                if (value <= 0)
                {
                    _rtPc = null; _rtVirtual = null; _rtPhysical = null;
                    _rtValue = null; _rtWidth = null; _rtTranslated = null; _rtWrite = null;
                    _rtFaulted = null;
                    _rtAborted = null;
                    _rtNext = 0; _rtCount = 0;
                    return;
                }
                _rtPc = new uint[value];
                _rtVirtual = new uint[value];
                _rtPhysical = new uint[value];
                _rtValue = new uint[value];
                _rtWidth = new byte[value];
                _rtTranslated = new bool[value];
                _rtWrite = new bool[value];
                _rtSeq = new long[value];
                _rtFaulted = new bool[value];
                _rtAborted = new bool[value];
                _rtNext = 0; _rtCount = 0;
            }
        }

        /// <summary>
        /// When set, only reads whose VIRTUAL address is at or above this value are
        /// recorded. Default 0 = record everything. Use it to keep the ring on the
        /// region under investigation instead of letting ordinary stack traffic
        /// flush it.
        /// </summary>
        public uint ReadTrailMinVirtual { get; set; }

        /// <summary>
        /// When non-zero, only reads whose virtual address is at or below this value
        /// are recorded. Default 0 = no upper bound.
        /// </summary>
        public uint ReadTrailMaxVirtual { get; set; }

        /// <summary>
        /// Record one completed data read. Called from the three read paths in
        /// CpuND500.Memory.cs AFTER translation and AFTER the value is in hand, so
        /// every field is the real one rather than a prediction.
        /// </summary>
        /// <param name="virtualAddress">Effective address the instruction asked for.</param>
        /// <param name="physicalAddress">What the MMU resolved it to.</param>
        /// <param name="width">Access width in bytes: 1, 2 or 4.</param>
        /// <param name="value">The value memory handed back.</param>
        /// <param name="dataMmuOn">
        /// The state of dataMMUEnabled at the moment of the read. When it is FALSE
        /// TranslateVirtualAddress returns the virtual address unchanged (see its first
        /// branch), so the access is a raw physical one - which on this machine reads
        /// the MPM fill pattern and looks exactly like corruption. This single flag is
        /// what separates "the mapping is wrong" from "the CONTENT is wrong", and it
        /// cannot be recovered after the fact.
        /// </param>
        internal void NoteDataRead(uint virtualAddress, uint physicalAddress, int width, uint value, bool dataMmuOn)
        {
            NoteDataAccess(virtualAddress, physicalAddress, width, value, dataMmuOn, false);
        }

        /// <summary>
        /// Record one completed data WRITE. Same ring, same freeze, marked so the two
        /// directions can be told apart. Writes matter as much as reads here: a
        /// parameter that reads back zero is answered by whether anybody ever STORED
        /// to that cell, and a read-only trail cannot say.
        /// </summary>
        internal void NoteDataWrite(uint virtualAddress, uint physicalAddress, int width, uint value, bool dataMmuOn)
        {
            NoteDataAccess(virtualAddress, physicalAddress, width, value, dataMmuOn, true);
        }

        /// <summary>
        /// Record an access that FAILED to translate while no trap was dispatched, so the
        /// instruction carried on with a zero it never actually read (or a store that never
        /// landed). Called from NoteUncaughtProtectionFault.
        /// </summary>
        /// <remarks>
        /// It goes in the SAME ring as the successful accesses, deliberately. The question these
        /// trails get asked is "what did this cell give the program", and the answer is only
        /// legible when the good reads and the failed one sit in one list in order - measured
        /// 2026-08-29, where 0xB00127B8 returned the correct 0x3B9ACA00 on most reads and faulted
        /// on exactly one, which was the one the divide used.
        /// </remarks>
        /// <param name="virtualAddress">The address the access asked for.</param>
        /// <param name="width">Access width in bytes.</param>
        /// <param name="isWrite">True for a store, false for a load.</param>
        /// <param name="abortedInstruction">
        /// Whether this failure UNWOUND the instruction rather than handing it a substitute
        /// value. Passed in from the same condition that decides the throw, so the trail cannot
        /// describe one behaviour while the engine performs the other.
        /// </param>
        internal void NoteFaultedDataAccess(uint virtualAddress, int width, bool isWrite, bool abortedInstruction)
        {
            NoteDataAccess(virtualAddress, 0, width, 0, dataMMUEnabled, isWrite, faulted: true,
                           abortedInstruction: abortedInstruction);
        }

        private void NoteDataAccess(uint virtualAddress, uint physicalAddress, int width, uint value, bool dataMmuOn, bool isWrite, bool faulted = false, bool abortedInstruction = false)
        {
            if (_steps != null && !faulted) NoteStepAccess(virtualAddress, width, value, isWrite);
            if (_rtPc == null || TraceFrozen) return;
            if (virtualAddress < ReadTrailMinVirtual) return;
            if (ReadTrailMaxVirtual != 0 && virtualAddress > ReadTrailMaxVirtual) return;

            int k = _rtNext;
            _rtPc[k] = regs.P;
            _rtVirtual[k] = virtualAddress;
            _rtPhysical[k] = physicalAddress;
            _rtValue[k] = value;
            _rtWidth[k] = (byte)width;
            _rtTranslated[k] = dataMmuOn;
            _rtWrite[k] = isWrite;
            _rtSeq[k] = Nd500EventClock.Peek();
            _rtFaulted[k] = faulted;
            _rtAborted[k] = abortedInstruction;

            _rtNext = k + 1 == _rtPc.Length ? 0 : k + 1;
            if (_rtCount < _rtPc.Length) _rtCount++;
        }

        /// <summary>
        /// Renders the read trail oldest-first, or a note when it is off or empty.
        /// The MMU-OFF marker on a line means the data MMU was disabled for that read,
        /// so the virtual address was used as a physical address unchanged. That is the
        /// difference between a wrong mapping and wrong content, and it is the first
        /// thing to check when a read hands back the MPM fill pattern.
        /// </summary>
        public string DumpReadTrail()
        {
            if (_rtPc == null)
                return "(data-read trail is off - set ReadTrailDepth)";
            if (_rtCount == 0)
                return "(data-read trail is empty - no read matched the window)";

            int cap = _rtPc.Length;
            int start = _rtCount < cap ? 0 : _rtNext;   // oldest surviving entry
            var sb = new System.Text.StringBuilder();
            sb.Append($"last {_rtCount} data accesses (oldest first)"
                    + (TraceFrozen ? ", FROZEN with the instruction trace" : "")
                    + ":\n");
            for (int i = 0; i < _rtCount; i++)
            {
                int k = (start + i) % cap;
                sb.Append($"  a#{i,-4} P=0x{_rtPc[k]:X8} {(_rtWrite[k] ? "WR" : "rd")} {_rtWidth[k]}B "
                        + $"VA=0x{_rtVirtual[k]:X8} ");
                if (_rtFaulted[k])
                {
                    // Say what the PROGRAM GOT, not what memory holds - they differ here, and
                    // that difference is the whole finding.
                    //
                    // THIS LINE USED TO READ "FAULTED, NO TRAP DISPATCHED" for every faulted
                    // access. It asserted two things the trail cannot observe - whether a trap
                    // was dispatched, and that a substitute value reached the instruction - and
                    // once the abort unwind landed it was simply wrong: the 2026-08-30 linkage-
                    // loader capture still printed "NO TRAP DISPATCHED" against the DIV at
                    // 0xB001C78D on a run where the fault WAS raised (PGF x80) and the
                    // instruction WAS aborted. A diagnostic may only report what it is told;
                    // _rtAborted is now told, from the same condition that decides the throw.
                    sb.Append(_rtAborted[k]
                            ? "!! FAULTED - the instruction was ABORTED at this access"
                            : "!! FAULTED, not raised - "
                              + (_rtWrite[k] ? "the store was DISCARDED" : "the read returned 0x00000000"));
                    sb.Append($" @[{_rtSeq[k]}]\n");
                    continue;
                }
                sb.Append($"-> PHYS=0x{_rtPhysical[k]:X8} "
                        + (_rtTranslated[k] ? "mapped " : "MMU-OFF")
                        + $" = 0x{_rtValue[k]:X8} @[{_rtSeq[k]}]\n");
            }
            return sb.ToString();
        }
    }
}
