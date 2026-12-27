//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Text;

namespace RetroCore.CPU.ND500
{
    /// <summary>
    /// Thrown to STOP a macro-instruction whose memory access faulted, so nothing downstream in
    /// the handler can act on a value that was never read (or believe a store landed).
    /// </summary>
    /// <remarks>
    /// <para><b>This is control flow, not an error.</b> It is caught at the instruction boundary
    /// in <c>TickCpuUnsafe</c> and never escapes the CPU.</para>
    /// <para><b>Why it exists.</b> The engine already sets <c>InstructionAborted</c> at the fault
    /// and documents that "instruction implementations MUST check this flag ... and ABORT before
    /// committing" - mirroring nd500x's <c>cpu-&gt;instr_aborted</c>. Measured 2026-08-29:
    /// <b>27 of 244 instruction files check it.</b> <c>DIV</c> is not one, so a divisor read that
    /// page-faulted returned zero, DIV divided by it, and the machine raised a DZ.</para>
    /// <para><b>And that DZ cannot happen on real hardware.</b> Asked of CONT-STORE-10611
    /// (<c>DivideOnFaultedOperandTests</c>) with the divisor on an unmapped page, the microcode
    /// answers <c>TRAPN 46B</c>, writes no quotient, and points BOTH P slots at the DIV itself so
    /// it re-runs once the page arrives. The real machine stops the instruction at the failed
    /// fetch; that is precisely what makes a page fault retryable.</para>
    /// <para><b>Why unwinding rather than 217 more guards.</b> A guard that must be remembered in
    /// every new handler will eventually be forgotten, and its absence is silent - the instruction
    /// simply computes on a zero. Unwinding covers every handler by construction. The cost, stated
    /// plainly: ND-500 handlers no longer diff 1:1 against the nd500x C reference on this path.</para>
    /// </remarks>
    public sealed class Nd500InstructionAbortException : System.Exception
    {
        /// <summary>Virtual address whose access faulted.</summary>
        public uint VirtualAddress { get; }

        /// <summary>True when the faulting access was a store.</summary>
        public bool IsWrite { get; }

        public Nd500InstructionAbortException(uint virtualAddress, bool isWrite)
            : base($"instruction aborted: {(isWrite ? "write to" : "read from")} 0x{virtualAddress:X8} faulted")
        {
            VirtualAddress = virtualAddress;
            IsWrite = isWrite;
        }
    }

    public partial class CpuND500
    {
        // ── THE UNCAUGHT-PROTECTION-FAULT RING ───────────────────────────────────────────────
        //
        // WHAT AN UNCAUGHT PROTECTION FAULT IS. A data access asked the MMU to translate, the MMU
        // reported the translation FAILED, and no trap was dispatched - so the instruction was
        // never marked aborted and it carried on as though the access had worked. That is TWO
        // different failures depending on the direction, and the counter's name only names one:
        //
        //   READ  - returns zero, and the instruction consumes it as a value. Indistinguishable
        //           from "the cell holds zero" at the instruction level.
        //   WRITE - stores NOTHING, and the program believes the store landed. Nothing anywhere
        //           reads back as wrong; the data simply never arrived.
        //
        // MEASURED 2026-08-29 on the CPU-STAT lane: 135 faults, 134 of them WRITES. The read case
        // is the one this instrument was built for and it was 1 row out of 135.
        //
        // WHY A RING AND NOT THE COUNTER WE HAD. Until now the seven recording sites in
        // CpuND500.Memory.cs did exactly three things: bump a counter, and overwrite
        // LastUncaughtProtectionVirtual / LastUncaughtProtectionPc. That answers "did this
        // happen" and "where did the LAST one happen" - and nothing else.
        //
        // MEASURED 2026-08-29, and this is the whole reason the file exists: a run reported
        //     [SILENTZERO] uncaught protection faults=65 lastVirtual=0xBDD21319 lastPC=0xB0013E7E
        // and the open question was whether ONE PARTICULAR access - the divide at 0xB001C78D
        // reading its divisor - was among those 65. The counter cannot say. The last-wins pair
        // names a different PC entirely, and "the last one was elsewhere" is not evidence that
        // this one was not in the list; 64 others are simply unrecorded. The question was
        // structurally unanswerable with the instrument we had, which is a worse state than a
        // wrong answer because nothing in the output says so.
        //
        // THE GENERAL SHAPE, worth recognising elsewhere in this tree: a LAST-WINS field answers
        // a question about a POPULATION with a sample of one, and reads as authoritative because
        // it prints a real address that really did fault.
        //
        // SIZED SO IT CANNOT WRAP AT THE OBSERVED RATE. 65 faults were seen on the run that
        // raised the question; 256 slots hold four such runs. It is still a ring rather than a
        // first-N list because if the rate ever DOES climb, the tail is the half that matters -
        // the failure, not the boot. Either way the footer says which case happened, so no
        // reader has to assume.
        //
        // COST. This is already an error path that formats a Logger.Dbg string, so a handful of
        // array stores changes nothing measurable. The arrays are allocated on the FIRST fault,
        // so a clean run pays nothing at all.

        /// <summary>
        /// Whether a faulted access STOPS the instruction (default) instead of returning zero and
        /// letting the handler run on. Off restores the pre-2026-08-30 behaviour.
        /// </summary>
        /// <remarks>
        /// A switch rather than a hard change, because this alters control flow on every memory
        /// access in the CPU - the widest-reach change in the engine. Turning it off is how a
        /// later regression gets bisected without a rebuild or a revert.
        /// </remarks>
        public bool UnwindOnAbortedAccess { get; set; } = true;

        /// <summary>Ring capacity. See the note above on why 256 and why a ring.</summary>
        private const int UncaughtFaultRingCapacity = 256;

        /// <summary>Event-clock stamp per recorded fault. Null until the first fault.</summary>
        private long[]? _ufSeq;

        /// <summary>Virtual address the access asked for.</summary>
        private uint[]? _ufVirtual;

        /// <summary>P at the time of the fault - the instruction that got the silent zero.</summary>
        private uint[]? _ufPc;

        /// <summary>Access width in bytes (1, 2, 4, 8), so a reader can tell a byte read from a word read.</summary>
        private byte[]? _ufWidth;

        /// <summary>True when the faulting access was a WRITE. A faulted write loses data silently.</summary>
        private bool[]? _ufWrite;

        /// <summary>
        /// The MMU's own fault word for this access - WHY the translation failed, straight from
        /// the component rather than inferred. Values from CpuND500.MMU.cs (NDIX machine/icb.h):
        /// 0xD PFZPST zero PST entry, 0xE PFZ1 zero 1st-level, 0xF PFZ2 zero 2nd-level (ordinary
        /// demand paging), +0x40 MMINST = the fault was on the instruction channel.
        /// </summary>
        /// <remarks>
        /// WITHOUT THIS THE RING SAYS "it faulted" AND NOTHING MORE, and the next question is
        /// always why. The MMU already computes the answer and stores it; not carrying it here
        /// would mean deriving from table state what the component states directly.
        /// </remarks>
        private byte[]? _ufWhere;

        /// <summary>Physical segment number the MMU was walking when it faulted.</summary>
        private ushort[]? _ufPsn;

        /// <summary>
        /// True when this fault ABORTED its instruction (the unwind below threw), so the access
        /// was undone and the instruction restarts from P1 once the page arrives.
        /// </summary>
        /// <remarks>
        /// WHY THIS ROW EXISTS - C1, 2026-09-04. Before it, the report's headline said every
        /// faulted WRITE was "silently DISCARDED while the program believes the store landed".
        /// That was true before the 2026-08-30 unwind landed and is now the OPPOSITE of what
        /// happens on the aborting rows: the store is not lost, the whole instruction re-runs.
        /// The counter had no way to tell the two apart, so it described all of them as the
        /// worse case - which sends the next reader hunting for lost data that was never lost.
        /// Same defect the read trail already fixed for its own line (see CpuND500.ReadTrail.cs:
        /// "a diagnostic may only report what it is told"), reached here one file later.
        /// </remarks>
        private bool[]? _ufAborted;

        /// <summary>Next slot to fill. Wraps at <see cref="UncaughtFaultRingCapacity"/>.</summary>
        private int _ufNext;

        /// <summary>
        /// Records one uncaught protection fault. Called from every site in
        /// <c>CpuND500.Memory.cs</c> that used to bump the counter inline.
        /// </summary>
        /// <param name="virtualAddress">The address the access asked to translate.</param>
        /// <param name="width">Access width in bytes.</param>
        /// <param name="isWrite">True for a store, false for a load.</param>
        /// <remarks>
        /// ONE FUNCTION, SEVEN CALLERS, ON PURPOSE. The three lines this replaces were copied
        /// seven times; adding a field to the record meant editing seven places and the ring
        /// would have been added to whichever site the next investigation happened to look at.
        ///
        /// STAMPED WITH <see cref="Nd500EventClock.Peek"/>, NOT <c>Next()</c>, to match the read
        /// trail. Peek says "this many logged events had happened when this occurred", so two
        /// records sharing a stamp are unordered against EACH OTHER while both stay ordered
        /// against anything with a different stamp. Using Next() here would order these against
        /// each other but shift every other stream's numbering, which is the more expensive
        /// mistake.
        /// </remarks>
        /// <summary>
        /// True only while <c>ExecuteDecodedInstruction</c> is on the stack, which is the only
        /// place an abort has a frame to unwind to. Set and cleared in CpuND500.Execute.cs.
        /// </summary>
        private bool _insideInstructionExecution;

        private void NoteUncaughtProtectionFault(uint virtualAddress, byte width, bool isWrite)
        {
            UncaughtProtectionFaults++;
            LastUncaughtProtectionVirtual = virtualAddress;
            LastUncaughtProtectionPc = regs.P;

            if (_ufSeq == null)
            {
                _ufSeq = new long[UncaughtFaultRingCapacity];
                _ufVirtual = new uint[UncaughtFaultRingCapacity];
                _ufPc = new uint[UncaughtFaultRingCapacity];
                _ufWidth = new byte[UncaughtFaultRingCapacity];
                _ufWrite = new bool[UncaughtFaultRingCapacity];
                _ufWhere = new byte[UncaughtFaultRingCapacity];
                _ufPsn = new ushort[UncaughtFaultRingCapacity];
                _ufAborted = new bool[UncaughtFaultRingCapacity];
            }

            int slot = _ufNext % UncaughtFaultRingCapacity;
            _ufSeq[slot] = Nd500EventClock.Peek();
            _ufVirtual![slot] = virtualAddress;
            _ufPc![slot] = regs.P;
            _ufWidth![slot] = width;
            _ufWrite![slot] = isWrite;
            // Read the UNCLEARED shadow, gated on whether this access actually latched. Reading
            // MmuFaultWhere here gave "(unset)" on every row, because the dispatch had already
            // consumed it - a clean, uniform, entirely wrong answer.
            _ufWhere![slot] = LastTranslateLatchedFault ? (byte)(MmuFaultWhereLatched & 0xFFu) : (byte)0xFE;
            _ufPsn![slot] = LastTranslateLatchedFault ? MmuFaultPsnLatched : (ushort)0;
            _ufNext++;

            // AND PUT IT IN THE READ TRAIL. The trail records only accesses that MAPPED, because
            // its recording call sits after the successful translation - so a cell that faults on
            // one read out of many shows a trail of nothing but correct values, and reads as
            // "the memory is fine". MEASURED 2026-08-29: 0xB00127B8 returned 0x3B9ACA00 on every
            // read the trail held, and the ONE read the divide used had faulted and was absent
            // from it. An instrument that logs successes cannot report a failure, and its silence
            // is indistinguishable from evidence that there was none.
            // ONE decision, used twice: it drives the unwind AND the trail's description of it,
            // so the trail can never claim one behaviour while the engine performs the other.
            // That is not hypothetical - the line it replaced said "NO TRAP DISPATCHED" on a run
            // where the trap WAS dispatched and the instruction WAS aborted.
            bool abortsInstruction = UnwindOnAbortedAccess && _insideInstructionExecution
                                     && InstructionAborted && _trapDispatchDepth == 0;

            // STAMP IT INTO THE ROW WE JUST WROTE. The ring store above runs before this decision
            // exists, so the row is completed here rather than being written twice - one decision,
            // used three times (the unwind, the read trail's wording, and this report's wording),
            // which is what stops any two of them claiming different behaviour for one access.
            _ufAborted![slot] = abortsInstruction;

            NoteFaultedDataAccess(virtualAddress, width, isWrite, abortsInstruction);

            // UNWIND. Only when the trap machinery has already marked this instruction aborted -
            // so probe/inspection paths (which suppress faults and never set the flag) and the
            // ignorable Address-Zero case keep their existing behaviour exactly.
            //
            // AND NEVER FROM INSIDE TRAP DISPATCH. Fetching the handler vector is itself a
            // translated read (GetTrapHandlerAddress -> ReadVirtualMemory32 at THA + 4*trapNumber),
            // so it can fault while we are already dispatching a fault. That is a DOUBLE FAULT,
            // and RaiseTrap already models it: every vector fetch is bracketed by
            // _trapDispatchDepth++/-- and the re-entry is caught at Trap.cs:655, which records a
            // stop reason instead of recursing. Throwing here would unwind straight out through
            // RaiseTrap, past that record and past the trap writer, destroying the very
            // information the double-fault path exists to capture.
            // MEASURED 2026-08-30: without this term, TestND500_DoubleFaultReportsItsReason
            // .DoubleFault_RecordsAStopReasonAndTheFaultingPc threw the abort exception out of
            // RaiseTrap instead of recording the reason.
            if (abortsInstruction)
            {
                throw new Nd500InstructionAbortException(virtualAddress, isWrite);
            }
        }

        /// <summary>
        /// Names an MMU fault word. Values from CpuND500.MMU.cs; the 0x40 bit is MMINST, which
        /// states the SIDE directly and does not need inferring from the psn.
        /// </summary>
        private static string DescribeMmuWhere(byte where)
        {
            string side = (where & 0x40) != 0 ? "/inst" : "/data";
            switch (where & 0x3F)
            {
                case 0x0D: return "PFZPST" + side;   // zero PST entry
                case 0x0E: return "PFZ1" + side;     // zero 1st-level - deep
                case 0x0F: return "PFZ2" + side;     // zero 2nd-level - ordinary demand paging
                case 0x3E: return "NO-LATCH";        // 0xFE marker: the walk latched nothing at all
                // EVERY code in CpuND500.MMU.cs:179-188, not just the paging ones. The first
                // version listed only PFZPST/PFZ1/PFZ2, so a real INDEXERR printed as the raw
                // "0x03" and went into the plan as "an undocumented code" - a gap in this switch
                // reported as a gap in the manuals.
                case 0x02: return "PVWVIOL" + side;   // write to a write-protected page
                case 0x03: return "INDEXERR" + side;  // PSN out of range
                case 0x06: return "IND-OTHER" + side; // indirect capability, other machine
                case 0x07: return "IND-SAME" + side;  // indirect capability, this machine
                case 0x08: return "ZEROCAP" + side;   // zero capability
                case 0x00: return "(unset)" + side;  // never set: the dispatch defaults to PFZ2
                default: return "0x" + where.ToString("X2") + side;
            }
        }

        /// <summary>
        /// Every uncaught protection fault this run recorded, in order, with the PC that consumed
        /// the silent zero.
        /// </summary>
        /// <returns>
        /// A table of one line per fault, or a single line saying none happened. Ends with a
        /// <see cref="Nd500ReportFooter.Ring"/> footer stating whether anything was lost.
        /// </returns>
        /// <remarks>
        /// HOW TO READ IT. Find the PC you care about. If it is HERE, that instruction was handed
        /// a zero it could not distinguish from memory content, and any conclusion drawn from the
        /// value it computed is void. If it is NOT here, this run dispatched every fault that
        /// instruction hit - which is a real answer, unlike the counter's silence.
        ///
        /// WHAT IT STILL CANNOT SAY. It records faults, not successful reads: an address absent
        /// from this table may have been read correctly, or may never have been read at all. Pair
        /// it with <c>DumpReadTrail()</c>, which records what a read RETURNED, when the question
        /// is what a cell held.
        /// </remarks>
        public string UncaughtProtectionFaultReport()
        {
            if (UncaughtProtectionFaults == 0)
                return "no uncaught protection faults - every fault this run was dispatched as a trap";

            int held = _ufNext < UncaughtFaultRingCapacity ? _ufNext : UncaughtFaultRingCapacity;
            int first = _ufNext <= UncaughtFaultRingCapacity ? 0 : _ufNext % UncaughtFaultRingCapacity;

            // SPLIT READS FROM WRITES IN THE HEADLINE. They are two DIFFERENT failures and the
            // name of this counter only describes one of them:
            //   a faulted READ  returns zero, and the instruction consumes it as a value;
            //   a faulted WRITE stores nothing, and the program believes the store happened.
            // MEASURED 2026-08-29 on the CPU-STAT lane: 135 faults, of which 134 were WRITES.
            // The first version of this very report said "each handed its instruction a ZERO",
            // which was true of one row out of 135 and would have sent the next reader hunting
            // for a bad value when the actual damage was 134 lost stores.
            // THREE COUNTS, NOT TWO - C1, 2026-09-04. An ABORTED row is a THIRD outcome and it
            // is the harmless one: the access threw, the instruction was undone, and it re-runs
            // from P1 once the page arrives. Only the rows that did NOT abort actually damaged
            // anything. Folding them together is what made this report say the opposite of what
            // the engine does; see _ufAborted's remarks.
            int reads = 0;
            int writes = 0;
            int aborted = 0;
            int heldForCount = _ufNext < UncaughtFaultRingCapacity ? _ufNext : UncaughtFaultRingCapacity;
            for (int k = 0; k < heldForCount; k++)
            {
                if (_ufAborted != null && _ufAborted[k]) { aborted++; continue; }
                if (_ufWrite![k]) writes++;
                else reads++;
            }

            StringBuilder sb = new StringBuilder();
            sb.Append(UncaughtProtectionFaults)
              .Append(" uncaught protection fault(s) - ")
              .Append(aborted).Append(" ABORTED the instruction (undone, re-runs from P1 when the")
              .Append(" page arrives - no data lost); ")
              .Append(reads).Append(" READ(s) ran on, each returning a zero the instruction cannot")
              .Append(" tell apart from memory content; ")
              .Append(writes).Append(" WRITE(s) ran on, each losing its store while the program")
              .Append(" believes it landed")
              .Append(System.Environment.NewLine);
            sb.Append("  #    @[seq]     PC          virtual     w  dir    outcome   why           psn").Append(System.Environment.NewLine);

            for (int k = 0; k < held; k++)
            {
                int slot = (first + k) % UncaughtFaultRingCapacity;
                sb.Append(string.Format("  {0,-4} @[{1,-7}] 0x{2:X8}  0x{3:X8}  {4}  {5,-5}  {6,-8}  {7,-12}  {8}",
                        k,
                        _ufSeq![slot],
                        _ufPc![slot],
                        _ufVirtual![slot],
                        _ufWidth![slot],
                        _ufWrite![slot] ? "write" : "read",
                        // Per row, so a reader never has to work out which of the headline's
                        // three groups a given address belongs to.
                        (_ufAborted != null && _ufAborted[slot]) ? "aborted" : "RAN ON",
                        DescribeMmuWhere(_ufWhere![slot]),
                        _ufPsn![slot]))
                  .Append(System.Environment.NewLine);
            }

            sb.Append("  ").Append(Nd500ReportFooter.Ring(held, UncaughtProtectionFaults, UncaughtFaultRingCapacity));
            return sb.ToString();
        }
    }
}
