//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Abstractions.Configuration; using RetroCore.CPU.ND500.Configuration;
using RetroCore.Common; using RetroCore.CPU.ND100.Lib;

namespace RetroCore.CPU.ND500
{
    public partial class CpuND500
    {
        // ─────────────────────────────────────────────────────────────────────────
        // Demand-grown segments (MON 412B FSCNT / 422B GSWSP)
        //
        // The ND-500 Reference Manual (ND-05.009.4 line 1237) describes a physical segment as
        // "any size from 2**11 to 2**27 bytes in units of 2k bytes (1 page)" whose "pages can be
        // moved (swapped) between main memory and secondary storage as the need arises" - real
        // hardware demand-pages a segment rather than committing its whole extent at connect time.
        //
        // Sizing a segment to the backing file's CURRENT length and mapping every page up front in
        // PS_ASI mode is wrong twice over for MON 412B AccessType 1 ("uninitialized empty file"):
        // the file is empty BY DEFINITION so its length says nothing about how much the caller will
        // address, and PS_ASI caps a segment at 512 pages (1 MB) because L1 must be 0. The ND
        // linker connects its output domain that way and then writes ~4.2 MB into it, faulting at
        // the first address past the mapped pages.
        //
        // So MON-allocated segments are built in PS_ADI (two-level) mode, which spans the
        // architectural 128 MB (L1 = 7 bits = 128 tables, L2 = 9 bits = 512 pages each), with only
        // the pages actually needed mapped at creation. A data fault inside such a segment
        // allocates the missing page on the spot and lets the access retry; pages never touched
        // cost nothing.
        //
        // Ported from nd500x src/cpu/nd500_segment_alloc.c.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>Number of segments that can be demand-grown at once.</summary>
        private const int GrowableMaxSegments = 64;

        /// <summary>A segment whose pages are allocated on demand as the program touches them.</summary>
        private sealed class GrowableSegment
        {
            /// <summary>Slot occupied.</summary>
            public bool InUse;

            /// <summary>Owning domain.</summary>
            public byte Domain;

            /// <summary>Logical segment number within the domain.</summary>
            public uint Segment;

            /// <summary>Physical byte address of the L1 table.</summary>
            public uint L1TableBase;

            /// <summary>PTE protection to install on grown pages: true = read/write.</summary>
            public bool Writable;

            /// <summary>
            /// True when every page reachable through <see cref="L1TableBase"/> was allocated here
            /// and may be freed on release; false when the segment adopted pages it does not own.
            /// </summary>
            public bool OwnsPages;

            /// <summary>Host file this segment was connected to, for write-back.</summary>
            public string HostPath;
        }

        private readonly GrowableSegment[] _growable = new GrowableSegment[GrowableMaxSegments];

        /// <summary>
        /// Claim a free PST index and point it at a growable segment's L1 table, in PS_ADI mode.
        /// </summary>
        /// <param name="l1Pfn">Page frame of the segment's L1 table.</param>
        /// <returns>The PST index, or -1 when none is free.</returns>
        /// <remarks>
        /// PS_ADI (two-level) rather than PS_ASI is the whole point: PS_ASI requires L1 == 0 and so
        /// caps a segment at 512 pages (1 MB), which is not enough for the linker's output.
        /// Index 0 is skipped because a zero PST entry means "not present".
        /// <para>
        /// The entry goes in through <see cref="SetPstEntry"/>, so it reaches the GUEST table at
        /// PSTP as well as the emulator array - without that mirror the walk, which reads the guest
        /// table whenever PSTP is set, sees a zero entry and page-faults. A PSN is only taken when
        /// it is free in BOTH tables: an entry the guest installed itself is not visible in the
        /// emulator array, and overwriting it would steal a live mapping. (The C emulator's
        /// find_free_psn checks only its own array, and starts its scan at PSN 102 to stay clear of
        /// the PSNs its DOM loader takes.)
        /// </para>
        /// </remarks>
        private int AllocatePstEntryForGrowable(uint l1Pfn)
        {
            if (PST == null) return -1;

            for (int psn = 1; psn < MAX_PST; psn++)
            {
                if (PST[psn].PhysicalPFN != 0) continue;
                // Generation width, not a hand-written stride: on an ND500 machine a 32-bit
                // read at psn*4 inspects the WRONG entry, so this scan could hand out a slot
                // that is already in use, or skip one that is free.
                if (PSTP != 0 && ReadPstRaw((uint)psn) != 0) continue;

                SetPstEntry(psn, (byte)PS_ADI, l1Pfn);
                return psn;
            }
            return -1;
        }

        /// <summary>Find the growable segment registered for a domain and logical segment.</summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number.</param>
        /// <returns>The slot, or null when the segment is not growable.</returns>
        private GrowableSegment GrowableFind(byte domain, uint segment)
        {
            for (int i = 0; i < _growable.Length; i++)
            {
                GrowableSegment g = _growable[i];
                if (g != null && g.InUse && g.Domain == domain && g.Segment == segment) return g;
            }
            return null;
        }

        /// <summary>Claim a free growable slot.</summary>
        /// <returns>The slot, or null when all are taken.</returns>
        private GrowableSegment GrowableClaim()
        {
            for (int i = 0; i < _growable.Length; i++)
            {
                if (_growable[i] == null) _growable[i] = new GrowableSegment();
                if (!_growable[i].InUse) return _growable[i];
            }
            return null;
        }

        /// <summary>
        /// Install a page table entry.
        /// </summary>
        /// <param name="tableBase">Physical byte address of the table.</param>
        /// <param name="index">Entry index.</param>
        /// <param name="pfn">Physical page frame number; 0 means "not present".</param>
        /// <param name="readOnly">True to mark the page read-only (PG_R).</param>
        /// <remarks>
        /// Hardware pte.h format: protection at bit 31, PFN in bits 29:0 (0 = RW, 1 = RO).
        /// </remarks>
        private void WritePte(uint tableBase, uint index, uint pfn, bool readOnly)
        {
            // MIRROR THE WALKER. These tables are read back by ReadPageTableEntry through
            // PageTableEntryStride, and on an ND500 that is a HALFWORD stride with a
            // 16-bit entry (bit 15 write-protect, page in bits 13-0). Writing a 32-bit entry at
            // a stride of 4 there does two wrong things at once: it lands on the wrong index,
            // and it spans - and so corrupts - the neighbouring entry. The walker models the
            // hardware, so the walker is the authority and this follows it.
            //
            // These are OUR OWN tables (the growable/demand path allocates them), so nothing
            // else depends on the old layout; the only requirement is that writer and walker
            // agree.
            if (Nd500HalfwordTables)
            {
                ushort half = (ushort)((readOnly ? 0x8000u : 0u) | (pfn & 0x3FFFu));
                WritePhysical16(tableBase + (index * 2), half);
                return;
            }

            uint value = (readOnly ? 0x80000000u : 0u) | (pfn & 0x3FFFFFFFu);
            WritePhysical32(tableBase + (index * 4), value);
        }

        /// <summary>Read the PFN out of a page table entry.</summary>
        /// <param name="tableBase">Physical byte address of the table.</param>
        /// <param name="index">Entry index.</param>
        /// <returns>The PFN, or 0 when the entry is not present.</returns>
        private uint ReadPtePfn(uint tableBase, uint index)
        {
            // Same branch as WritePte, for the same reason. If these two ever disagree the
            // growable path silently maps pages it cannot then find.
            if (Nd500HalfwordTables)
                return ReadPhysical16(tableBase + (index * 2)) & 0x3FFFu;

            return ReadPhysical32(tableBase + (index * 4)) & 0x3FFFFFFFu;
        }

        /// <summary>
        /// Map one page of a growable segment, creating its L2 table if needed.
        /// </summary>
        /// <param name="g">The segment.</param>
        /// <param name="l1Index">L1 table index (bits 26-20 of the virtual address).</param>
        /// <param name="l2Index">L2 table index (bits 19-11).</param>
        /// <returns>The physical PFN mapped, or 0 on failure.</returns>
        private uint GrowableMapPage(GrowableSegment g, uint l1Index, uint l2Index)
        {
            uint l2Pfn = ReadPtePfn(g.L1TableBase, l1Index);
            if (l2Pfn == 0)
            {
                l2Pfn = AllocatePhysicalPages(1);   // 512 entries * 4B = exactly one page
                if (l2Pfn == 0) return 0;

                // Bit 31 of an L1 entry is RESERVED and must be 0. ND-05.009.4 Figure 14: "Bit 31
                // in an index page table entry is reserved except on the last indexing level" - an
                // L1 entry addresses another TABLE, not a data page, so it carries no protection.
                WritePte(g.L1TableBase, l1Index, l2Pfn, false);
            }

            uint l2TableBase = l2Pfn << PGSHIFT;
            uint dataPfn = ReadPtePfn(l2TableBase, l2Index);
            if (dataPfn == 0)
            {
                dataPfn = AllocatePhysicalPages(1);
                if (dataPfn == 0) return 0;
                WritePte(l2TableBase, l2Index, dataPfn, !g.Writable);
            }

            // COUNT THE PAGE MAPS, NOT JUST THE BUILDS. DemandSegmentsBuilt counts successful
            // AllocateBackedDataSegment calls only, and it measured ZERO on the NC-A06 lane -
            // which was read as "the growable path never runs". That does not follow:
            // GrowSegmentOnFault and GrowableWriteBytes reach GrowableMapPage WITHOUT going
            // through a build, so the path can be busy while the build counter stays at zero.
            GrowablePagesMapped++;
            NoteDemandEvent(g.Segment,
                $"GROWABLE MAP dom {g.Domain} seg {g.Segment} L1={l1Index} L2={l2Index} -> PFN 0x{dataPfn:X}");
            return dataPfn;
        }

        // ── THE GROW-ATTEMPT RING ────────────────────────────────────────────────────────
        //
        // WHY, 2026-08-29. The report printed `calls=41 ok=1 noSlot=40` and ONE `lastMiss`
        // string. That answers "how many" and describes one attempt, and the open question was
        // whether any of those 40 refusals is THE SAME EVENT as the uncaught fault at seq 12 that
        // fed the divide a zero. A count carries no position on the clock, so the two streams
        // could not be lined up at all - and a single lastMiss naming a different address reads
        // like a denial when it is only silence about the other 39.
        //
        // Same shape as the uncaught-fault ring in CpuND500.UncaughtFaults.cs; see the note there
        // on why last-wins fields manufacture fake refutations.

        /// <summary>Ring capacity for grow attempts. 41 seen on the run that raised the question.</summary>
        private const int GrowRingCapacity = 256;

        private long[] _grSeq;         // shared-event-clock position
        private uint[] _grVirtual;     // the faulting virtual address
        private byte[] _grDomain;
        private byte[] _grSegment;
        private ushort[] _grL1;
        private ushort[] _grL2;
        private byte[] _grOutcome;     // 0 = no slot, 1 = grown, 2 = map failed
        private int _grNext;

        /// <summary>Records one <see cref="GrowSegmentOnFault"/> attempt and how it ended.</summary>
        /// <param name="virtualAddress">The address that faulted.</param>
        /// <param name="domain">Domain whose tables were being walked.</param>
        /// <param name="segment">Logical segment number of the address.</param>
        /// <param name="l1Index">Index into the first level page table.</param>
        /// <param name="l2Index">Index into the second level page table.</param>
        /// <param name="outcome">0 = no slot registered, 1 = grown, 2 = slot found but mapping failed.</param>
        private void NoteGrowAttempt(uint virtualAddress, byte domain, uint segment, uint l1Index, uint l2Index, byte outcome)
        {
            if (_grSeq == null)
            {
                _grSeq = new long[GrowRingCapacity];
                _grVirtual = new uint[GrowRingCapacity];
                _grDomain = new byte[GrowRingCapacity];
                _grSegment = new byte[GrowRingCapacity];
                _grL1 = new ushort[GrowRingCapacity];
                _grL2 = new ushort[GrowRingCapacity];
                _grOutcome = new byte[GrowRingCapacity];
            }
            int slot = _grNext % GrowRingCapacity;
            // Peek, not Next - same basis as the read trail and the uncaught-fault ring, so the
            // three can be compared directly. See NoteUncaughtProtectionFault for why.
            _grSeq[slot] = Nd500EventClock.Peek();
            _grVirtual[slot] = virtualAddress;
            _grDomain[slot] = domain;
            _grSegment[slot] = (byte)segment;
            _grL1[slot] = (ushort)l1Index;
            _grL2[slot] = (ushort)l2Index;
            _grOutcome[slot] = outcome;
            _grNext++;
        }

        /// <summary>
        /// Allocate the missing page behind a faulting address, if it lies in a growable segment.
        /// </summary>
        /// <param name="virtualAddress">The address that faulted.</param>
        /// <param name="domain">Domain whose tables were being walked.</param>
        /// <returns>True when a page was mapped and the access should be retried.</returns>
        /// <remarks>
        /// This is what makes a connected output file grow as the program writes past its current
        /// extent - the ND linker writes ~4.2 MB into a segment it connected while the file was
        /// empty.
        /// </remarks>
        private bool GrowSegmentOnFault(uint virtualAddress, byte domain)
        {
            uint segment = (virtualAddress >> SGSHIFT) & 0x1F;
            uint l1Index = (virtualAddress >> L1_INDEX_SHIFT) & L1_INDEX_MASK;
            uint l2Index = (virtualAddress >> L2_INDEX_SHIFT) & L2_INDEX_MASK;

            _growFaultCalls++;

            GrowableSegment g = GrowableFind(domain, segment);
            if (g == null)
            {
                // COUNT THE REFUSAL, DO NOT JUST LOG IT. Logger.Log at Debug does not reach
                // the boot-harness transcript, so on that lane a refusal here is invisible and
                // reads exactly like "the growable path was never involved". Measured
                // 2026-08-28: a run with 88 identical L1 faults showed ZERO occurrences of
                // every growable log string, which proved nothing at all about the code.
                _growFaultNoSlot++;
                NoteGrowAttempt(virtualAddress, domain, segment, l1Index, l2Index, 0);
                _lastGrowFaultMiss = $"dom {domain} seg {segment} (L1={l1Index} L2={l2Index})"
                    + " - no growable slot registered for that domain+segment pair";
                return false;
            }

            bool grown = GrowableMapPage(g, l1Index, l2Index) != 0;
            if (grown) _growFaultOk++; else _growFaultMapFail++;
            NoteGrowAttempt(virtualAddress, domain, segment, l1Index, l2Index, grown ? (byte)1 : (byte)2);
            if (grown)
            {
                Logger.Log($"ND-500: grew segment {System.Convert.ToString((int)segment, 8)}B of domain {domain} at VA 0x{virtualAddress:X8} (L1={l1Index} L2={l2Index})", Logger.LogLevel.Debug);
            }
            return grown;
        }

        // ─────────────────────────────────────────────────────────────────────────
        // REMOVED 2026-09-18: DemandZeroAtPte (RETROCORE_ND500_ASI_DEMAND_ZERO) - a coupling fallback
        // that planted a ZEROED page into a PS_ASI PTE nobody had paged in. It invented page state
        // SINTRAN owns, and it was aimed at the wrong cause. The CONVERT-DOM "NO SUCH PAGE" it tried
        // to paper over was ours: the page-fault status halfword (link.22) never carried the WRITE
        // bit 0x0200, so the swapper treated every fault as a read and never asked for LALLOPAGE
        // (fixed in Nd500MicrocodeServicer, classic 46B branch). With the bit set, real SINTRAN
        // allocates the fresh output page itself. Two lessons from its history, kept on purpose:
        // an eager version zero-filled disk-backed DATA pages before their page-in arrived and
        // corrupted the program ("NO SUCH COMMAND OR DOMAIN"); and a zero page is never a valid
        // stand-in for a page SINTRAN would have filled. See docs ND500-EXCEPTION-PATH-ANALYSIS.
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>
        /// EMULATION-LANE process working-page grow. Returns false (does nothing) on the forwarded
        /// real-SINTRAN lane - gated at RUNTIME by <see cref="MonitorCallSink"/>, NOT by the compile
        /// symbol.
        /// </summary>
        /// <remarks>
        /// On the SintranEmulation lane the DOM loader maps every byte of a domain's file content
        /// into RESIDENT pages up front (CpuND500.Loader.cs), and there is NO swapper to page
        /// anything in later. So a not-present PS_ASI page INSIDE an already-loaded DATA segment can
        /// only be the running program touching its own zeroed working area (BSS / heap / dynamic
        /// buffers) past the loaded content - CONVERT-DOM reads its source domain into a buffer
        /// ~984 KB (page ~480) into its own data segment, whose file content is only ~73 pages, and
        /// faults. Real SINTRAN grows a process's working pages on demand exactly like this. We
        /// allocate a freshly zeroed physical page and fill the PTE writable so the access resumes.
        ///
        /// THE GATE IS RUNTIME, NOT COMPILE-TIME - and getting that wrong caused a real regression
        /// (2026-09-12). The <c>SINTRAN_EMULATION</c> symbol is defined in Emulated.HW.csproj, so it
        /// is TRUE on the FORWARDED lane too (the classic ND-500 boot harness links the same
        /// Emulated.HW.dll). A first version relied on <c>#if SINTRAN_EMULATION</c> alone and so this
        /// demand-zero FIRED ON THE FORWARDED LANE, zero-filling DATA pages that real SINTRAN's
        /// swapper was about to page in with the domain's real content - the convert then read zeros,
        /// computed a bad pointer and jumped to PC=0 (TRAP 44B, cap-zero). On the forwarded lane real
        /// SINTRAN OWNS paging and a missing page is a genuine fault to service - we must never
        /// pre-empt it. <see cref="MonitorCallSink"/> is the runtime discriminator: non-null means MON
        /// calls are forwarded to real SINTRAN (forwarded lane), null means SintranEmulation answers
        /// them in-process (the only lane where this grow is correct). See CpuND500.IndirectSegments.cs.
        ///
        /// The caller excludes instruction fetches: a missing CODE page is a control-flow error, not
        /// a working-page touch (and program pages are read-only anyway). It also re-checks presence
        /// so a page that became present between fault and here is never overwritten.
        /// </remarks>
        /// <param name="pteByteAddr">Physical byte address of the not-present PTE.</param>
        /// <returns>True when a page was mapped and the faulting access should be retried.</returns>
        private bool TryGrowEmulationDataPage(uint pteByteAddr)
        {
#if SINTRAN_EMULATION
            // FORWARDED LANE: real SINTRAN's swapper services the fault - never pre-empt it. The
            // compile symbol is on in this build for BOTH lanes, so this runtime gate is the real
            // one. Without it this method regressed the forwarded convert (see remarks).
            if (MonitorCallSink != null) return false;

            if (IsPtePresent(pteByteAddr)) return false;

            uint dataPfn = AllocatePhysicalPages(1);   // zeroed by default = demand-zero working page
            if (dataPfn == 0) return false;

            WritePteAtAddr(pteByteAddr, dataPfn, readOnly: false);
            GrowablePagesMapped++;
            NoteDemandEvent(0,
                $"EMU WORKING-PAGE GROW PTE@0x{pteByteAddr:X8} -> PFN 0x{dataPfn:X}");
            return true;
#else
            // Real-SINTRAN lane: SINTRAN owns page allocation; never invent a working page here.
            _ = pteByteAddr;
            return false;
#endif
        }

        /// <summary>Write a PTE at its raw physical byte address, mirroring <see cref="WritePte"/>'s
        /// format. The coupling only keeps the combined PTE address (not table base + index), so a
        /// by-address writer is needed; writer and walker (ReadPageTableEntry) must agree on stride.</summary>
        private void WritePteAtAddr(uint pteByteAddr, uint pfn, bool readOnly)
        {
            if (Nd500HalfwordTables)
            {
                WritePhysical16(pteByteAddr, (ushort)((readOnly ? 0x8000u : 0u) | (pfn & 0x3FFFu)));
                return;
            }
            WritePhysical32(pteByteAddr, (readOnly ? 0x80000000u : 0u) | (pfn & 0x3FFFFFFFu));
        }

        // ─────────────────────────────────────────────────────────────────────────
        // Segment-level DEMAND allocation (called from TranslateVirtualAddress when a
        // DATA capability is ZERO). SINTRAN maps a scratch segment on first use; the NC
        // C compiler's code generator references more work-segments (2..6) than it
        // explicitly allocates via MON 422B GSWSP and relies on that. Bounded to a
        // plausible work-segment range and gated so genuinely-wild accesses still trap.
        //
        // Ported from nd500x src/cpu/nd500_mmu.c (the demand-map block in
        // nd500_mmu_translate) + nd500_segment_alloc.c (alloc_backed_segment).
        // ─────────────────────────────────────────────────────────────────────────

        /// <summary>Lowest logical segment the MMU may demand-allocate.</summary>
        /// <remarks>
        /// Segment 0 is the alias of the identity-backed loaded image and must not be replaced.
        /// </remarks>
        private const uint DemandSegMinSegment = 1;

        /// <summary>Highest logical segment the MMU may demand-allocate.</summary>
        /// <remarks>
        /// Includes 29 (_Kstack / u-area) and 30 (UDATA); 31 is the SINTRAN window and stays
        /// special. Same bounds as DEMAND_SEG_MIN_SEGMENT / DEMAND_SEG_MAX_SEGMENT in nd500x
        /// src/cpu/nd500_mmu.c.
        /// </remarks>
        private const uint DemandSegMaxSegment = 30;

        /// <summary>Bytes mapped up front for a demand-allocated segment; it grows beyond this
        /// through <see cref="GrowSegmentOnFault"/>.</summary>
        private const uint DemandSegInitBytes = 128u * 1024u;

        /// <summary>
        /// Whether the MMU demand-allocates a backed segment for a zero DATA capability instead of
        /// going straight to a protect violation. Mirrors the nd500x <c>mmu_demand_segments</c>
        /// switch. ON by default.
        /// </summary>
        /// <remarks>
        /// WAS <c>static readonly</c>. Per-process and frozen at type initialisation, which made it
        /// unsettable once anything had touched this type - in a test run the first test decided it
        /// for all the rest. It is also per-CPU state by nature, not per-process: two CPUs in one
        /// process could not disagree about it.
        ///
        /// Now an instance field, settable through the <c>demand_segments</c> configuration key
        /// (see CpuND500.Config.cs). The ND500X_NO_DEMAND_SEGMENTS environment variable still works
        /// as a deprecated fallback, keeping its original polarity: setting it to a non-empty value
        /// that does not start with '0' turns demand segments OFF.
        /// </remarks>
        private bool DemandSegmentsEnabled = ResolveDemandSegments();

        private static bool ResolveDemandSegments()
        {
            string e = LegacyEnvFallback.Get("ND500X_NO_DEMAND_SEGMENTS", "demand_segments");
            return string.IsNullOrEmpty(e) || e[0] == '0';
        }

        /// <summary>
        /// Whether the MMU demand-allocates a backed segment for a zero DATA capability.
        /// Set from the <c>demand_segments</c> configuration key.
        /// </summary>
        public bool DemandSegments
        {
            get => DemandSegmentsEnabled;
            set => DemandSegmentsEnabled = value;
        }

        /// <summary>
        /// TRUE only when this CPU is running the NDIX (ND-Unix) kernel, NOT real SINTRAN.
        /// DEFAULT FALSE. Gates the NDIX-ONLY demand-segment hack (<see cref="AllocateBackedDataSegment"/>):
        /// that mechanism back-fills segment 29 (the u-area) and friends that the NDIX kernel expects the
        /// ND-100 loader to have set up - it INVENTS backed segment + capability state locally. On the
        /// real-SINTRAN lane SINTRAN owns all segment creation, so a zero-capability access there is a
        /// genuine WILD fault that must NOT be silently demand-backed (that would invent state and mask
        /// the fault, exactly the class Ronny's "no invented state, derive from messages" directive
        /// forbids). SINTRAN is single-domain (CED always 0), so the old <c>currentDomain==0</c> guard did
        /// NOT distinguish NDIX from SINTRAN - this flag does. NDIX runs set it true (via the
        /// <c>ndix_mode</c> config key, or the NDIX front-end); everything else leaves it false.
        /// </summary>
        public bool NdixMode { get; set; }

        /// <summary>
        /// Build a backed, demand-growable PS_ADI DATA segment and install the domain's data
        /// capability for it.
        /// </summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number to back.</param>
        /// <param name="sizeBytes">Bytes to map up front; the rest is grown on fault.</param>
        /// <returns>True when the segment is now backed and its capability installed.</returns>
        /// <remarks>
        /// The write permission is fixed at read/write, matching nd500_mon_allocate_segment
        /// (a thin wrapper over alloc_backed_segment with writable=1) in nd500x
        /// src/cpu/nd500_segment_alloc.c. PS_ADI rather than PS_ASI for the reason given at the
        /// top of this file: PS_ASI requires L1 == 0 and so caps the segment at 1 MB.
        /// </remarks>
        private bool AllocateBackedDataSegment(byte domain, uint segment, uint sizeBytes)
        {
            if (segment >= MAXSEG) return false;

            // Refuse a segment that already has a capability - the C allocator returns
            // ERR_ILLEGAL_SEGMENT for that case, and overwriting a live mapping would strand
            // whatever pages it points at.
            ushort existing = GetDataCapability(domain, segment);
            if (existing != 0)
            {
                // A REFUSAL IS A RESULT. If the theory in CpuND500.DemandTrail.cs is right,
                // the interesting run has a refusal EARLY (the segment is already live) and a
                // success LATER (after something cleared the capability). Recording only the
                // successes would hide the ordering that tells those apart.
                NoteDemandEvent(segment,
                    $"DEMAND-BUILD REFUSED dom {domain} seg {segment}: capability 0x{existing:X4} already installed, P=0x{regs.P:X8}");
                return false;
            }

            GrowableSegment g = GrowableClaim();
            if (g == null) return false;

            uint pages = (sizeBytes + (uint)NBPG - 1) / (uint)NBPG;
            if (pages == 0) pages = 1;

            try
            {
                uint l1Pfn = AllocatePhysicalPages(1);
                if (l1Pfn == 0) return false;

                g.InUse = true;
                g.Domain = domain;
                g.Segment = segment;
                g.L1TableBase = l1Pfn << PGSHIFT;
                g.Writable = true;
                g.OwnsPages = true;
                g.HostPath = null;

                for (uint i = 0; i < pages; i++)
                {
                    uint l1Index = (i >> 9) & L1_INDEX_MASK;
                    uint l2Index = i & 0x1FF;
                    if (GrowableMapPage(g, l1Index, l2Index) == 0)
                    {
                        g.InUse = false;
                        return false;
                    }
                }

                // Publish: a PS_ADI PST entry over the L1 table, then the data capability that
                // points at it. nd500x scans for a free PSN from 102 upwards (past the PSNs its
                // DOM loader takes); this port keeps the existing growable-segment PST scan so the
                // demand path and ConnectFileAsSegment allocate PST indices the same way.
                int psn = AllocatePstEntryForGrowable(l1Pfn);
                if (psn < 0)
                {
                    g.InUse = false;
                    return false;
                }

                SetDataCapability(domain, segment, (ushort)(DC_WRP | (uint)psn));
                DemandSegmentsBuilt++;
                // The L1 TABLE BASE is the identity of this build. Two builds of the same
                // logical segment with DIFFERENT L1 bases mean the same virtual address now
                // reaches different physical pages - which is the whole question.
                NoteDemandEvent(segment,
                    $"DEMAND-BUILT dom {domain} seg {segment}: {pages} page(s), L1 base=0x{g.L1TableBase:X8}, PSN={psn}, P=0x{regs.P:X8}");
                return true;
            }
            catch (OutOfMemoryException ex)
            {
                g.InUse = false;
                Logger.Log($"ND-500: demand allocation of data segment {segment} (domain {domain}) failed: {ex.Message}", Logger.LogLevel.Warning);
                return false;
            }
        }

        /// <summary>
        /// Write bytes into a growable segment at a byte offset, growing it as needed.
        /// </summary>
        /// <param name="g">The segment.</param>
        /// <param name="offset">Byte offset within the segment.</param>
        /// <param name="data">Bytes to write.</param>
        /// <param name="count">How many bytes of <paramref name="data"/> to write.</param>
        /// <returns>True on success.</returns>
        private bool GrowableWriteBytes(GrowableSegment g, uint offset, byte[] data, int count)
        {
            for (int i = 0; i < count; i++)
            {
                uint byteOffset = offset + (uint)i;
                uint pageIndex = byteOffset >> PGSHIFT;
                uint l1Index = (pageIndex >> 9) & L1_INDEX_MASK;
                uint l2Index = pageIndex & 0x1FF;

                uint pfn = GrowableMapPage(g, l1Index, l2Index);
                if (pfn == 0) return false;

                uint phys = (pfn << PGSHIFT) + (byteOffset & (NBPG - 1));
                WritePhysical8(phys, data[i], RetroCore.Abstractions.Memory.MemoryAccessType.Write);
            }
            return true;
        }

        /// <summary>
        /// Connect a host file to a domain as a demand-grown segment (MON 412B FSCNT).
        /// </summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number; 0 means "first free".</param>
        /// <param name="accessType">
        /// SINTRAN access type: 1 means "uninitialized empty file", so the zeroed pages are left
        /// alone; every other type loads the file's bytes verbatim.
        /// </param>
        /// <param name="writable">True when the program may write through the segment.</param>
        /// <param name="hostPath">Backing host file.</param>
        /// <returns>True when the segment was created.</returns>
        /// <remarks>
        /// This overload discards the assigned segment number, so it is only safe when
        /// <paramref name="segment"/> is an explicit number the caller already knows.
        /// </remarks>
        public bool ConnectFileAsSegment(byte domain, uint segment, uint accessType, bool writable, string hostPath)
        {
            return ConnectFileAsSegment(domain, segment, accessType, writable, hostPath, out _);
        }

        /// <summary>
        /// Connect a host file to a domain as a demand-grown segment, reporting which segment
        /// it landed on (MON 412B FSCNT).
        /// </summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number to use, or 0 for the first free one.</param>
        /// <param name="accessType">
        /// SINTRAN access type: 1 means "uninitialized empty file", so the zeroed pages are left
        /// alone; every other type loads the file's bytes verbatim.
        /// </param>
        /// <param name="writable">True when the program may write through the segment.</param>
        /// <param name="hostPath">Backing host file.</param>
        /// <param name="assignedSegment">The segment actually used - the caller needs this to
        /// address the mapped file, and it differs from <paramref name="segment"/> whenever 0
        /// was passed.</param>
        /// <returns>True when the segment was created.</returns>
        public bool ConnectFileAsSegment(byte domain, uint segment, uint accessType, bool writable, string hostPath, out uint assignedSegment)
        {
            assignedSegment = segment;

            if (string.IsNullOrEmpty(hostPath)) return false;

            // Segment 0 means "give me the first free one", exactly as for MON 422B GSWSP -
            // and the caller has no other way to learn which segment it got, which is why the
            // number goes back out through assignedSegment.
            //
            // This was missing, and it is what broke the whole C compile. NC-A06 issues
            // 412B with LogSegmentNo=0, then builds a segment base from the returned number
            // (putbf ...,$27,$5 -> 5 << 27 = 0x28000000). Handing back the INPUT 0 made that
            // base null, and the next store through it trapped. See
            // TestDOMLoader_InitialisedData and nd500x alloc_backed_segment().
            if (segment == 0)
            {
                assignedSegment = FindFreeSegmentInDomain(domain);
                if (assignedSegment == 0)
                {
                    Logger.Log($"ND-500: MON 412B has no free segment in domain {domain}", Logger.LogLevel.Warning);
                    return false;
                }

                segment = assignedSegment;
            }
            else if (segment >= MAXSEG)
            {
                // A domain has only 32 segments (0..MAXSEG-1) - the logical segment number is the
                // top 5 bits of an address. The C allocator rejects any explicit segment above 31
                // outright (alloc_backed_segment -> ERR_ILLEGAL_SEGMENT); C# previously accepted it,
                // which was the task #52 segment-range delta. Now matches C (the caller maps this
                // false -> I1 = 124 "Illegal parameter", the closest Appendix A code to an
                // out-of-range/illegal segment). TestMON_SegmentMappedFiles was reconciled to use an
                // in-range LOG_SEGMENT.
                Logger.Log($"ND-500: MON 412B segment {segment} out of range (0-{MAXSEG - 1})", Logger.LogLevel.Warning);
                return false;
            }
            else if (GetDataCapability(domain, segment) != 0)
            {
                // An explicit in-range segment that already carries a capability is refused, the way
                // the C allocator returns ERR_ILLEGAL_SEGMENT: overwriting a live mapping would
                // strand the pages it points at.
                Logger.Log($"ND-500: MON 412B segment {segment} is not free in domain {domain}", Logger.LogLevel.Warning);
                return false;
            }

            GrowableSegment g = GrowableClaim();
            if (g == null)
            {
                Logger.Log("ND-500: no free growable-segment slot for MON 412B", Logger.LogLevel.Warning);
                return false;
            }

            uint l1Pfn = AllocatePhysicalPages(1);
            if (l1Pfn == 0)
            {
                Logger.Log("ND-500: out of physical memory building a growable segment", Logger.LogLevel.Warning);
                return false;
            }

            g.InUse = true;
            g.Domain = domain;
            g.Segment = segment;
            g.L1TableBase = l1Pfn << PGSHIFT;
            g.Writable = writable;
            g.OwnsPages = true;
            g.HostPath = hostPath;

            // Publish it: a PS_ADI PST entry pointing at the L1 table, plus the domain's data
            // capability, so the program's own accesses translate through these tables.
            int psn = AllocatePstEntryForGrowable(l1Pfn);
            if (psn < 0)
            {
                g.InUse = false;
                Logger.Log("ND-500: no free PST index for a growable segment", Logger.LogLevel.Warning);
                return false;
            }
            SetDataCapability(domain, segment, (ushort)(0x8000 | psn));

            // AccessType 1 is an uninitialized (empty) file: leave the zeroed pages as they are.
            if (accessType == 1) return true;

            try
            {
                // Deliberately NOT File.ReadAllBytes: it opens with FileShare.Read, which refuses a
                // file we already hold open for READ/WRITE ourselves - and that is the normal case
                // here. MON 412B FSCNT maps an ALREADY-OPEN SINTRAN file as a segment, and
                // OpenFileTable holds that handle with FileAccess.ReadWrite. Scratch file 64 is the
                // one every program gets for free, so this hit LED on its first FSCNT.
                //
                // FileShare.ReadWrite matches how OpenFileTable opens the same file, so the two
                // handles coexist. The C emulator never sees this: POSIX lets a process reopen a
                // file it already has open, so nd500x has no equivalent guard.
                byte[] contents;
                using (FileStream fsIn = new FileStream(hostPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    contents = new byte[fsIn.Length];
                    int got = 0;
                    while (got < contents.Length)
                    {
                        int n = fsIn.Read(contents, got, contents.Length - got);
                        if (n <= 0) break;   // short read: use what we got rather than spin
                        got += n;
                    }
                }
                if (contents.Length > 0 && !GrowableWriteBytes(g, 0, contents, contents.Length))
                {
                    Logger.Log($"ND-500: could not load '{hostPath}' into segment {segment}", Logger.LogLevel.Warning);
                    return false;
                }
            }
            catch (IOException ex)
            {
                Logger.Log($"ND-500: reading '{hostPath}' for segment {segment} failed: {ex.Message}", Logger.LogLevel.Warning);
                return false;
            }

            return true;
        }

        /// <summary>
        /// Write a connected segment's mapped pages back to its host file.
        /// </summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number.</param>
        /// <param name="hostPath">Destination file; when null the path recorded at connect is used.</param>
        /// <returns>1 written, 0 nothing to do, -1 on failure.</returns>
        /// <remarks>
        /// Walks the two-level tables and writes every MAPPED page at its file offset. Pages the
        /// program never touched are not written, which is what keeps a sparsely-written output
        /// file honest.
        /// </remarks>
        public int WriteBackFileSegment(byte domain, uint segment, string? hostPath = null)
        {
            GrowableSegment g = GrowableFind(domain, segment);
            if (g == null || !g.Writable) return 0;   // not ours, or read-only: nothing to flush

            string path = hostPath ?? g.HostPath;
            if (string.IsNullOrEmpty(path)) return 0;

            try
            {
                // FileShare.ReadWrite: MON 43B CLOSE flushes the segment while the OpenFileTable
                // still holds its own ReadWrite handle on the same file (the C, with POSIX fopen,
                // has no sharing locks at all). The 3-arg FileStream overload defaults to
                // FileShare.Read, which REFUSES to coexist with that write handle - on Windows the
                // whole write-back failed "being used by another process" and HELLO:DOM kept only
                // its WFILE'd block 0 + zeros, silently. [LINKER-B01 fix part 11, 2026-08-09]
                using (var fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    byte[] page = new byte[NBPG];

                    for (uint l1 = 0; l1 <= L1_INDEX_MASK; l1++)
                    {
                        uint l2Pfn = ReadPtePfn(g.L1TableBase, l1);
                        if (l2Pfn == 0) continue;               // whole 1 MB range unmapped

                        uint l2Base = l2Pfn << PGSHIFT;
                        for (uint l2 = 0; l2 <= 0x1FF; l2++)
                        {
                            uint pfn = ReadPtePfn(l2Base, l2);
                            if (pfn == 0) continue;             // page never touched

                            uint pageIndex = (l1 << 9) | l2;
                            long offset = (long)pageIndex * NBPG;
                            uint phys = pfn << PGSHIFT;

                            for (uint i = 0; i < NBPG; i++)
                            {
                                page[i] = ReadPhysical8(phys + i, RetroCore.Abstractions.Memory.MemoryAccessType.Read);
                            }

                            fs.Seek(offset, SeekOrigin.Begin);
                            fs.Write(page, 0, (int)NBPG);
                        }
                    }

                    fs.Flush();
                }
            }
            catch (IOException ex)
            {
                Logger.Log($"ND-500: write-back of segment {System.Convert.ToString((int)segment, 8)}B to '{path}' FAILED: {ex.Message}", Logger.LogLevel.Warning);
                return -1;
            }

            Logger.Log($"ND-500: segment {System.Convert.ToString((int)segment, 8)}B written back to '{path}'", Logger.LogLevel.Machine);
            return 1;
        }

        /// <summary>
        /// Release a connected segment so its logical number can be reused.
        /// </summary>
        /// <param name="domain">Owning domain.</param>
        /// <param name="segment">Logical segment number.</param>
        /// <remarks>
        /// Clears the domain's DATA CAPABILITY as well as the registry slot: a later re-connect of
        /// the same (or another) file to the same logical segment is refused while the capability
        /// is still set. CONVERT-DOM-A03 closes and re-opens a file mid-conversion and re-connects
        /// it to the SAME logical segment, so this is load-bearing rather than tidiness.
        /// </remarks>
        public void ReleaseFileSegment(byte domain, uint segment)
        {
            GrowableSegment g = GrowableFind(domain, segment);
            if (g == null) return;

            SetDataCapability(domain, segment, 0);

            g.InUse = false;
            g.HostPath = null;
            g.L1TableBase = 0;

            Logger.Log($"ND-500: released segment {System.Convert.ToString((int)segment, 8)}B of domain {domain}", Logger.LogLevel.Debug);
        }

        // -- GROWABLE-SEGMENT REPORT (2026-08-28) ------------------------------------
        // Built because the boot harness cannot see Logger.Log at Debug/Warning level, so
        // every existing account of this subsystem was invisible on the lane where it
        // matters. Counters rather than a log line, and the counters have to ADD UP: a
        // single number nobody can cross-check is the failure mode that cost the most on
        // this project, so Calls must equal NoSlot + MapFail + Ok.

        private int _growFaultCalls;
        private int _growFaultNoSlot;
        private int _growFaultMapFail;
        private int _growFaultOk;
        private string _lastGrowFaultMiss = "(none)";

        /// <summary>
        /// What the growable-segment machinery actually did, in a form the boot harness can
        /// print. Lists every registered segment with the number of L1 entries its table
        /// really holds, so "registered but only N entries wide" is visible directly rather
        /// than inferred from a page-fault address.
        /// </summary>
        public string GrowableSegmentsReport
        {
            get
            {
                System.Text.StringBuilder sb = new System.Text.StringBuilder();
                sb.Append($"GrowSegmentOnFault calls={_growFaultCalls}");
                sb.Append($" ok={_growFaultOk} noSlot={_growFaultNoSlot} mapFail={_growFaultMapFail}");
                // The cross-check. If this ever prints MISMATCH the counters are lying and
                // nothing below should be believed.
                int sum = _growFaultOk + _growFaultNoSlot + _growFaultMapFail;
                sb.Append(sum == _growFaultCalls ? " [counts agree]" : $" [MISMATCH sum={sum}]");
                sb.Append($" lastMiss: {_lastGrowFaultMiss}");

                // EVERY ATTEMPT, WITH ITS POSITION ON THE SHARED CLOCK. The line above is a
                // sample of one; this is the population, and the @[seq] is what lets a refusal be
                // compared against [SILENTZERO-RING] and [READTRAIL] instead of merely sounding
                // related to them.
                if (_grSeq != null)
                {
                    int held = _grNext < GrowRingCapacity ? _grNext : GrowRingCapacity;
                    int first = _grNext <= GrowRingCapacity ? 0 : _grNext % GrowRingCapacity;
                    sb.Append(System.Environment.NewLine)
                      .Append("  GROW ATTEMPTS  #    @[seq]     VA          dom seg  L1    L2    outcome")
                      .Append(System.Environment.NewLine);
                    for (int k = 0; k < held; k++)
                    {
                        int slot = (first + k) % GrowRingCapacity;
                        string outcome = _grOutcome[slot] == 1 ? "grown"
                                       : _grOutcome[slot] == 2 ? "MAP FAILED"
                                       : "no slot registered";
                        sb.Append(string.Format("                 {0,-4} @[{1,-7}] 0x{2:X8}  {3,-3} {4,-4} {5,-5} {6,-5} {7}",
                                k, _grSeq[slot], _grVirtual[slot], _grDomain[slot], _grSegment[slot],
                                _grL1[slot], _grL2[slot], outcome))
                          .Append(System.Environment.NewLine);
                    }
                    sb.Append("  ").Append(Nd500ReportFooter.Ring(held, _growFaultCalls, GrowRingCapacity));
                }

                int registered = 0;
                for (int i = 0; i < _growable.Length; i++)
                {
                    GrowableSegment g = _growable[i];
                    if (g == null || !g.InUse) continue;
                    registered++;

                    // Count the L1 entries that are actually present. This is the number the
                    // whole question turns on: a segment whose file needs 1067 pages but whose
                    // L1 table holds 2 entries covers 1024 pages and no more.
                    int l1Present = 0;
                    uint pagesMapped = 0;
                    for (uint l1 = 0; l1 <= L1_INDEX_MASK; l1++)
                    {
                        uint l2Pfn = ReadPtePfn(g.L1TableBase, l1);
                        if (l2Pfn == 0) continue;
                        l1Present++;
                        uint l2Base = l2Pfn << PGSHIFT;
                        for (uint l2 = 0; l2 < 512; l2++)
                            if (ReadPtePfn(l2Base, l2) != 0) pagesMapped++;
                    }

                    sb.Append($" | slot{i}: dom={g.Domain} seg={g.Segment}");
                    sb.Append($" L1@0x{g.L1TableBase:X8} l1Entries={l1Present} pagesMapped={pagesMapped}");
                    sb.Append($" ({pagesMapped * (uint)NBPG} bytes) writable={g.Writable}");
                    sb.Append($" host={(g.HostPath ?? "(none)")}");
                }
                if (registered == 0)
                    sb.Append(" | NO growable segments registered at all");
                return sb.ToString();
            }
        }

    }
}
