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
    /// A trail of DEMAND-SEGMENT lifetime events: every backed data segment built on demand,
    /// and every change to a domain's data capability.
    ///
    /// WHY THIS EXISTS. NC-A06 loads a halfword from 0x10002016 and gets ZERO, and the
    /// divisor it feeds to DIV4 is that zero. Two explanations were killed without a boot:
    /// the halfword read itself is correct (Instructionset.Init.cs registers 0x0009 as
    /// H2 :=, and the path to ReadVirtualMemory16 has nothing in it that could drop bytes),
    /// and no fault went undispatched (UncaughtProtectionFaults measured 0 across a whole
    /// boot). What is left is that the address does not name the same PHYSICAL cell at read
    /// time that it named when 0xF0F0F0F0 was written there 124 times.
    ///
    /// That is possible here for a specific, documented reason. 0x10002016 >> SGSHIFT is
    /// segment 2, and NC-A06's DOM ships exactly ONE segment descriptor - number 1 - so
    /// there is no capability for segment 2 in the file at all. It is demand-built at run
    /// time by AllocateBackedDataSegment, whose own comment names this compiler: "the NC C
    /// compiler's code generator references more work-segments (2..6) than it explicitly
    /// allocates via MON 422B GSWSP and relies on that". A demand build calls
    /// AllocatePhysicalPages for a fresh L1 table and fresh pages. Build it twice and the
    /// second build hands out zeroed pages while the fill stays in the first build's pages -
    /// which is exactly the symptom.
    ///
    /// A second build is REFUSED while a capability is still installed (see the
    /// GetDataCapability guard at the top of AllocateBackedDataSegment), so the theory needs
    /// the capability to be CLEARED in between. That is why this trail records capability
    /// writes and not just allocations: the allocation count alone cannot tell the two
    /// stories apart, and the clear is the load-bearing event.
    ///
    /// Cost when off (the default): one null check per capability write.
    /// </summary>
    public partial class CpuND500
    {
        /// <summary>Event ring, oldest entry overwritten first. Null when the trail is off.</summary>
        private string[] _dsTrail;

        /// <summary>Next slot to write in <see cref="_dsTrail"/>.</summary>
        private int _dsNext;

        /// <summary>How many slots hold a real entry (&lt;= the ring length).</summary>
        private int _dsCount;

        /// <summary>Events dropped off the back of the ring, so a full ring cannot read as complete.</summary>
        private long _dsDropped;

        /// <summary>
        /// Turn the demand-segment trail on by giving it a depth, or off with 0.
        /// Lifetime events are rare - a handful per segment per run - so a small ring
        /// reaches back across an entire boot. This is NOT the data trail: that one records
        /// every load and store and needs a window to stay useful.
        /// </summary>
        public int DemandTrailDepth
        {
            get => _dsTrail == null ? 0 : _dsTrail.Length;
            set
            {
                if (value <= 0) { _dsTrail = null; _dsNext = 0; _dsCount = 0; _dsDropped = 0; return; }
                _dsTrail = new string[value];
                _dsNext = 0;
                _dsCount = 0;
                _dsDropped = 0;
            }
        }

        /// <summary>
        /// Record only this logical segment, or -1 (the default) for all of them.
        /// Narrowing matters because the DOM loader installs a capability for every segment
        /// it loads, and those load-time writes would otherwise bury the run-time ones.
        /// </summary>
        public int DemandTrailSegment { get; set; } = -1;

        /// <summary>
        /// How many individual PAGES the growable path has mapped. Distinct from
        /// <see cref="DemandSegmentsBuilt"/>: a page can be mapped by GrowSegmentOnFault or
        /// GrowableWriteBytes without any segment BUILD happening, so a zero build count is
        /// NOT evidence that the growable path is idle. Measuring only builds is how that
        /// mistake was made on the NC-A06 lane.
        /// </summary>
        public long GrowablePagesMapped;

        /// <summary>How many demand-built data segments this CPU has created. Never reset.</summary>
        public long DemandSegmentsBuilt;

        /// <summary>
        /// How many times a data capability went from non-zero to ZERO. This is the event the
        /// theory above turns on: without a clear, a second demand build cannot happen.
        /// </summary>
        public long DataCapabilitiesCleared;

        /// <summary>
        /// First N operands seen by RPGU/RWIP/ZPGU/ZWIP, with how our code interpreted them.
        ///
        /// WHY. The microcode (CONT-STORE-10611 010614-010656) and NEC-01 3.17.8.4 say the
        /// broadside is a 16-bit window over a 16k-bit buffer, addressed by the TEN MOST
        /// SIGNIFICANT BITS OF THE REAL ADDRESS, and that a CLEAR takes a 16-bit MASK applied
        /// to both the I-side and D-side buffers (ALU,ANDCB ... D,DWIPGU / D,IWIPGU).
        ///
        /// Our Rpgu reads the operand as a GROUP INDEX (startBit = operand * 16) and our Zpgu
        /// reads it as a single BIT NUMBER. If SINTRAN passes an address or a mask instead,
        /// then we read the state of unrelated pages, and a clear whose operand exceeds the
        /// array bound is silently dropped by the bounds guard. Both would let the swapper
        /// evict a page whose real state it never actually saw.
        ///
        /// Capped and first-N ON PURPOSE: the question is what the operands LOOK like, which
        /// the first few answer completely. This is not a diagnostic ring hunting a late event.
        /// </summary>
        public readonly System.Collections.Generic.List<string> PguWipLog = new System.Collections.Generic.List<string>();

        /// <summary>Record one PGU/WIP instruction operand, up to a small cap.</summary>
        public void NotePguWip(string text)
        {
            PguWipBitQueries++;
            if (PguWipLog.Count < 64) PguWipLog.Add(text);
        }

        /// <summary>Append one event, if the trail is on and the segment is in scope.</summary>
        /// <param name="segment">Logical segment the event concerns.</param>
        /// <param name="text">Already-formatted event text.</param>
        internal void NoteDemandEvent(uint segment, string text)
        {
            if (_dsTrail == null) return;
            if (DemandTrailSegment >= 0 && segment != (uint)DemandTrailSegment) return;

            if (_dsCount == _dsTrail.Length) _dsDropped++;

            _dsTrail[_dsNext] = text;
            _dsNext = _dsNext + 1 == _dsTrail.Length ? 0 : _dsNext + 1;
            if (_dsCount < _dsTrail.Length) _dsCount++;
        }

        /// <summary>
        /// Render the trail oldest-first, with the two counters that answer the question on
        /// their own even if the ring rolled.
        /// </summary>
        public string DumpDemandTrail()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("demand segments built=").Append(DemandSegmentsBuilt)
              .Append(" growable pages mapped=").Append(GrowablePagesMapped)
              .Append(" data capabilities cleared=").Append(DataCapabilitiesCleared);
            if (DemandTrailSegment >= 0) sb.Append(" [segment ").Append(DemandTrailSegment).Append(" only]");
            sb.Append((char)10);

            if (_dsTrail == null)
            {
                sb.Append("(demand trail is off - set DemandTrailDepth)");
                return sb.ToString();
            }
            if (_dsCount == 0)
            {
                sb.Append("(demand trail is empty - no event matched)");
                return sb.ToString();
            }
            if (_dsDropped > 0)
                sb.Append("WARNING: ").Append(_dsDropped).Append(" earlier event(s) rolled out of the ring")
                  .Append((char)10);

            int start = _dsCount == _dsTrail.Length ? _dsNext : 0;
            for (int i = 0; i < _dsCount; i++)
            {
                int k = start + i;
                if (k >= _dsTrail.Length) k -= _dsTrail.Length;
                sb.Append("  ").Append(_dsTrail[k]).Append((char)10);
            }
            return sb.ToString();
        }
    }
}
