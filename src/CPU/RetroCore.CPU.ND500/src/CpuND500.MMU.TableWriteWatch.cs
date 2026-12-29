//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Diagnostics;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    // Stops at a write to one page table, for finding faults.
    public partial class CpuND500
    {
        // ── THE L1-TABLE WRITE WATCH (2026-08-28) ────────────────────────────
        // "The L1 entry is never filled" is an ASSUMPTION until something has
        // actually looked. Four different states produce the identical fault:
        // the entry is never written; it is written somewhere the walk does not
        // read; it is written and then invalidated; or it is written correctly
        // and this walk is reading a different table than the one being filled.
        // Only a record of the writes to that exact page separates them.
        //
        // THE INSTRUMENT AIMS ITSELF. The watch window is taken from the SAME
        // L1_tableAddress the failing walk just computed, so it cannot drift
        // from the subject. That is the fix for the failure this replaces:
        // PSTWATCH was aimed by hand at 0x00455000..0x00455100 while the walk
        // was reading a completely different table, so it reported true and
        // irrelevant things forever and could never have contradicted the
        // conclusion it was cited to support (measured 2026-08-28).
        //
        // READS ARE CAPTURED ON PURPOSE - they are the instrument's DENOMINATOR.
        // The walk itself reads the entry on every fault, so those reads MUST
        // appear in the dump. If they do not, the watch is not covering the cell
        // and any "no writes" reading of it is void. A watch that can only ever
        // report one number can be believed but never checked; this one carries
        // a second count that has to agree.
        //
        // The trace lives in the shared MPM RAM object (TracingRam), which BOTH
        // sides go through - ND-100/SINTRAN via ND100Memory.FindMemoryBank and
        // the ND-500 via Port B - so it is blind to neither writer. The CPU's
        // own MpmActivityTrace would have seen only the ND-500 side, i.e. not
        // the side SINTRAN fills page tables from.

        /// <summary>
        /// When true, the first PS_ADI L1 page-table fault opens a write/read watch
        /// over the L1 table page it derived. Off by default - one bool test per fault.
        /// </summary>
        public bool ArmL1FaultWatch { get; set; }

        /// <summary>
        /// What the L1-table watch actually covers, in its own words. Print this next to
        /// any conclusion drawn from the watch: an unarmed or mis-aimed watch reports
        /// silence that reads exactly like "nothing was written".
        /// </summary>
        public string L1FaultWatchReport { get; private set; } = "not armed";

        private bool _l1WatchArmed;

        private void ArmL1TableWatchIfRequested(uint l1TableAddress, uint l1EntryAddress)
        {
            if (!ArmL1FaultWatch || _l1WatchArmed) return;

            // The trace is owned by the RAM object, not by this CPU. A plain RAM means the
            // harness attached shared memory that carries no tracer - say so rather than
            // arming nothing and leaving the report claiming coverage.
            RetroCore.CPU.ND500.SharedMemory.TracingRam tracing = _mpmMemory as RetroCore.CPU.ND500.SharedMemory.TracingRam;
            if (tracing == null || tracing.Trace == null)
            {
                _l1WatchArmed = true;   // do not retry on every one of ~88 identical faults
                L1FaultWatchReport = "NOT ARMED - the attached MPM is not a TracingRam, so no "
                    + "write to the L1 table can be observed. Any 'never written' conclusion is VOID.";
                return;
            }

            // Whole PAGE, not just the one entry: "written at another index" and "not written
            // at all" are different answers and both matter. NBPG bytes from the table base.
            uint lo = _mpmStartAddress + l1TableAddress;
            // BIG ENOUGH TO HOLD THE WHOLE RUN. At 4096 the first measurement dropped 13940
            // of 18036 events - and because the walk's own reads flood the ring, what it
            // dropped was exactly the early part where a write would have been. A saturated
            // ring reports its oldest survivor as though it were the first event, so "no
            // write seen" meant nothing. 65536 covers the measured volume with room to spare.
            // DO NOT TAKE THE RING AWAY FROM AN EARLIER WATCH. This used to call
            // SetCapacity(65536) then Clear() then EnableWindow(), which destroyed whatever the
            // harness's PST watch had recorded in TWO separate ways - SetCapacity allocates a
            // fresh ring and zeroes the counter, and Clear() drops the rest. The reasoning was
            // sound (two subjects in one dump under one heading is how a transcript comes to say
            // something nobody measured) but the cost was worse: the PST watch then printed
            // NOTHING, and "no PST writes were seen" cannot be told apart from "the ring was
            // emptied under it".
            // MEASURED 2026-08-30: in a capture with both armed, [PSTWATCH] printed only its
            // ARMED line, and that silence was one step from being published as "SINTRAN never
            // fills PST entry 14".
            // Entries carry their addresses, so a second WINDOW keeps both subjects separable
            // without either losing its evidence.
            bool hadEarlierWindow = tracing.Trace.FilterHi != 0;
            // Grow only if we must: SetCapacity discards the ring, so calling it when the ring
            // is already big enough would reintroduce exactly the wipe this is removing.
            if (tracing.Trace.Capacity < 65536)
            {
                tracing.Trace.SetCapacity(65536);
            }
            tracing.Trace.CaptureReads = true;    // the denominator - see the note above
            tracing.Trace.CaptureWrites = true;
            if (hadEarlierWindow)
            {
                tracing.Trace.AddWindow(lo, (uint)NBPG);
            }
            else
            {
                tracing.Trace.EnableWindow(lo, (uint)NBPG);
            }
            _l1WatchArmed = true;

            L1FaultWatchReport =
                (hadEarlierWindow
                    ? "ADDED a second window to the shared MPM ring, keeping the earlier watch's "
                      + "window AND its recorded entries (both subjects are in the dump below; "
                      + "tell them apart by address). "
                    : "ARMED as the only window on the shared MPM ring. ")
                + $"ARMED on ND-100 phys 0x{lo:X8}..0x{(lo + (uint)NBPG):X8} "
                + $"(ND-500 phys 0x{l1TableAddress:X8}, {NBPG} bytes = the whole L1 table page); "
                + $"the faulting entry is ND-500 phys 0x{l1EntryAddress:X8} "
                + $"= ND-100 phys 0x{(_mpmStartAddress + l1EntryAddress):X8}. "
                + "Reads are captured too: the walk re-reads that entry on EVERY fault, so if no "
                + "read appears below the watch is not covering the cell and the dump proves nothing.";
        }
    }
}
