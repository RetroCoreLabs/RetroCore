//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.ND500;          // DOMLoaders, DomFile (real .DOM parsing)
using RetroCore.CPU.ND500.Helpers;  // header helpers
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// END-TO-END WITHOUT BOOTING SINTRAN (plan Phase 6). The live SINTRAN boot probe takes ~47-56 min
    /// per run; this lays out BY HAND the exact structures <c>nd-500-mon</c> / the swapper build in shared
    /// memory - PST, the process segment's Domain Information Table with its Program + Data capability
    /// tables, the leaf page tables, and the code - then runs a real macro program on the microword
    /// <see cref="CpuND5000UC"/> in milliseconds. It is the fast inner loop the boot cannot be.
    /// <para>
    /// The setup mirrors the load path <c>nd-500-mon</c> performs (recipe captured in
    /// PRIORITY-PLAN-ND500-ALIGNMENT-2026-08-08.md Phase 6.5): choose the shared base, allocate physical
    /// pages, write the PST + DIT + capability tables, write the code into the allocated pages, then set
    /// the MMS latches (MM,PSTP / MM,PS / MM,DOM) the way a context load would. The capability tables live
    /// ON the process segment named by MM,PS (the 2026-08-18 root cause), so this test fails if the CPU
    /// ever regresses to reading capabilities from a flat base.
    /// </para>
    /// </summary>
    [TestFixture]
    public class SyntheticDomainEndToEndTests
    {
        private const int NoopEntry = 130;   // octal 000202 - a lone G,OOPS word (as InstructionFamilyTests)

        /// <summary>
        /// Lays out a single-domain ND-5000 address space in one flat guest memory the way nd-500-mon
        /// would, and configures a <see cref="CpuND5000UC"/> to run in it. Reusable across end-to-end
        /// tests (fetch today, data-side MMS next). All addresses are the ND-500 0-based physical
        /// (Port-B) byte view - the same view <c>MpmBackedMicroMemory</c> maps to DeviceRAM 0x420000+V.
        /// </summary>
        private sealed class SyntheticDomain
        {
            public readonly ArrayMicroMemory Mem;
            public readonly uint Pstp;          // MM,PSTP latch value (PST root page); PstBase = Pstp << 11
            public readonly uint ProcessSeg;    // MM,PS latch value (the process segment number)
            public readonly uint Domain;        // MM,DOM / CED
            private uint _nextFreePage;         // simple GIVE-N500-PAGES-style bump allocator

            public uint PstBase => Pstp << MmsUnit.PageShift;
            public uint DitBase { get; private set; }   // process-segment page 0 (holds the DIT), byte address

            public SyntheticDomain(uint pstp, uint processSeg, uint domain, uint firstFreePage)
            {
                Mem = new ArrayMicroMemory(2 * 1024 * 1024);   // 2 MB - room for PST/DIT/caps + mapped pages
                Pstp = pstp;
                ProcessSeg = processSeg;
                Domain = domain;
                _nextFreePage = firstFreePage;
            }

            /// <summary>Allocate one physical page (bump allocator), return its PFN.</summary>
            public uint AllocPage() => _nextFreePage++;

            /// <summary>Write a PSTE: mode (0=AZI,1=ASI,2=ADI) in bits 31-30, pfn in bits 29-0.</summary>
            public void SetPste(uint psn, uint mode, uint pfn)
                => Mem.Write(PstBase + (psn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (mode << 30) | (pfn & 0x3FFFFFFF));

            /// <summary>
            /// Build the process segment: an AZI physical page that holds the domain's DIT. Must be
            /// called once before mapping any capability. Sets <see cref="DitBase"/>.
            /// </summary>
            public void CreateProcessSegmentWithDit()
            {
                uint ditPfn = AllocPage();
                SetPste(ProcessSeg, MmsUnit.PsAzi, ditPfn);   // PST[PS] = AZI -> the DIT page
                DitBase = ditPfn << MmsUnit.PageShift;
            }

            /// <summary>
            /// Map a PROGRAM (code) logical segment: allocate a physical page for the code, point PST[psn]
            /// at it (AZI direct), and write program_cap[segment] = psn into the DIT on the process
            /// segment. Returns the code page's byte base so the caller can write instructions there.
            /// </summary>
            public uint MapProgramSegment(uint segment, uint psn, byte[] code)
            {
                uint codePfn = AllocPage();
                SetPste(psn, MmsUnit.PsAzi, codePfn);
                Mem.Write(DitBase + MmsUnit.PcbProgramCapOffset + (segment * 2u), 2, psn);   // program cap
                uint codeBase = codePfn << MmsUnit.PageShift;
                for (int i = 0; i < code.Length; i++)
                {
                    Mem.Write(codeBase + (uint)i, 1, code[i]);
                }
                return codeBase;
            }

            /// <summary>
            /// Map a DATA logical segment: allocate a physical page, point PST[psn] at it (AZI direct),
            /// and write data_cap[segment] = psn into the DIT. Returns the data page's byte base. (Used by
            /// the upcoming data-side MMS tests; today the data path is still physical.)
            /// </summary>
            public uint MapDataSegment(uint segment, uint psn)
            {
                uint dataPfn = AllocPage();
                SetPste(psn, MmsUnit.PsAzi, dataPfn);
                // Data capability = [15 write-permit][12:0 PST index]. A real writable data segment
                // (the swapper's stack + system tables) sets bit 15; without it MmsUnit.Translate
                // raises ProtectionViolation (0x24) on any WRITE - exactly the gate a read-only cap
                // would trip. Map data segments as WRITABLE so a store lands. [data-side test 2026-08-18]
                Mem.Write(DitBase + MmsUnit.PcbDataCapOffset + (segment * 2u), 2, psn | MmsUnit.DcWritePermitBit); // data cap (writable)
                return dataPfn << MmsUnit.PageShift;
            }

            /// <summary>2 KB page size (from the MMS PageShift) - a segment longer than this needs the
            /// multi-page (ASI) mappers below, exactly as the real swapper's segment spans pages
            /// 0x53..0x72 through a leaf page table.</summary>
            private const int PageSize = 1 << MmsUnit.PageShift;

            /// <summary>
            /// Map a MULTI-PAGE PROGRAM segment the way nd-500-mon does for a real domain: PST[psn] = ASI
            /// (single-level paging) pointing at a freshly-allocated LEAF PAGE TABLE, then one physical
            /// code page per 2 KB of <paramref name="code"/> with the leaf PTE[pageIndex] set to each
            /// page's PFN, and finally program_cap[segment] = psn in the DIT. The code becomes VIRTUALLY
            /// contiguous from <c>segment&lt;&lt;27</c> even though the physical pages are scattered - that
            /// is the whole point of the leaf table. Handles any size a single L2 table covers (up to 512
            /// pages = 1 MB, plenty for a domain program segment). Returns the virtual entry base.
            /// </summary>
            public uint MapProgramSegmentPaged(uint segment, uint psn, byte[] code)
            {
                uint leafPfn = AllocPage();
                SetPste(psn, MmsUnit.PsAsi, leafPfn);                 // PST[psn] = ASI -> the leaf page table
                int pageCount = (code.Length + PageSize - 1) / PageSize;
                for (int pg = 0; pg < pageCount; pg++)
                {
                    uint codePfn = AllocPage();
                    // leaf PTE[pg] = the physical page number for virtual page pg of this segment.
                    Mem.Write((leafPfn << MmsUnit.PageShift) + (uint)(pg * (int)MmsUnit.EntrySize),
                              (int)MmsUnit.EntrySize, codePfn);
                    uint codeBase = codePfn << MmsUnit.PageShift;
                    int bytesThisPage = System.Math.Min(PageSize, code.Length - (pg * PageSize));
                    for (int i = 0; i < bytesThisPage; i++)
                    {
                        Mem.Write(codeBase + (uint)i, 1, code[(pg * PageSize) + i]);
                    }
                }
                Mem.Write(DitBase + MmsUnit.PcbProgramCapOffset + (segment * 2u), 2, psn);   // program cap
                return segment << 27;                                 // virtual entry base for this segment
            }

            /// <summary>
            /// Map a MULTI-PAGE writable DATA segment (ASI leaf table + one page per 2 KB), optionally
            /// seeding it with <paramref name="initial"/> bytes (e.g. a domain's DSEG). data_cap[segment]
            /// carries the write-permit bit (bit 15) so stores land instead of raising a protection
            /// violation. Returns the virtual base of the data segment.
            /// </summary>
            public uint MapDataSegmentPaged(uint segment, uint psn, int byteLength, byte[]? initial = null)
            {
                uint leafPfn = AllocPage();
                SetPste(psn, MmsUnit.PsAsi, leafPfn);
                int pageCount = System.Math.Max(1, (byteLength + PageSize - 1) / PageSize);
                for (int pg = 0; pg < pageCount; pg++)
                {
                    uint dataPfn = AllocPage();
                    Mem.Write((leafPfn << MmsUnit.PageShift) + (uint)(pg * (int)MmsUnit.EntrySize),
                              (int)MmsUnit.EntrySize, dataPfn);
                    if (initial != null)
                    {
                        uint dataBase = dataPfn << MmsUnit.PageShift;
                        int bytesThisPage = System.Math.Min(PageSize, initial.Length - (pg * PageSize));
                        for (int i = 0; i < bytesThisPage; i++)
                        {
                            Mem.Write(dataBase + (uint)i, 1, initial[(pg * PageSize) + i]);
                        }
                    }
                }
                // Data capability = [15 write-permit][12:0 PST index] - writable (see MapDataSegment).
                Mem.Write(DitBase + MmsUnit.PcbDataCapOffset + (segment * 2u), 2, psn | MmsUnit.DcWritePermitBit);
                return segment << 27;
            }

            /// <summary>Attach a fresh CpuND5000UC (real control store loaded) and latch the MMS roots the
            /// way a context load would - MM,PSTP / MM,PS / MM,DOM - so the first virtual fetch auto-enables
            /// translation. Does NOT set P; the caller sets the virtual entry point.</summary>
            public CpuND5000UC AttachCpu()
            {
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
                cpu.Memory = Mem;
                cpu.State.Mpc = NoopEntry;
                cpu.Regs.Imm[0] = Pstp;         // MM,PSTP
                cpu.Regs.Imm[5] = ProcessSeg;   // MM,PS   -> capabilities live on this segment
                cpu.Regs.Imm[7] = Domain;       // MM,DOM
                // A mapped domain runs with data paging ON (modus POND, bit 2) - the live context
                // load leaves MOD = 0x00420047. Since rung 14 (2026-09-09) data addresses translate
                // only while POND is set (DMOF clears it and the swapper then addresses physical
                // memory), so the bed must model the mode the way the machine has it.
                cpu.Regs.Mod |= CpuND5000UC.ModPondBit;
                return cpu;
            }
        }

        /// <summary>Runs until the program falls off its end (fetch of the unmapped 0x00 terminator
        /// throws "no entry") - the expected clean terminator, as in the InstructionFamily tests.</summary>
        private static void RunToEnd(CpuND5000UC cpu, int maxTicks)
        {
            try
            {
                cpu.Run(maxTicks);
                Assert.Fail("program must terminate by fetching the unmapped end byte");
            }
            catch (System.InvalidOperationException ex)
            {
                Assert.That(ex.Message, Does.Contain("no entry"), ex.Message);
            }
        }

        /// <summary>
        /// FETCH end-to-end, boot-free: with the swapper's real MMS geometry laid out by hand (PSTP-style
        /// root, process segment = MM,PS holding the DIT, program_cap[seg1] -> the code segment), a macro
        /// program placed at the code's PHYSICAL page executes when fetched at its VIRTUAL segment-1
        /// address - exactly the milestone the 47-min boot proves (swapper advancing past P=0x08000004),
        /// minus the boot. This is the reusable fixture the data-side MMS work will extend.
        /// </summary>
        [Test]
        public void SwapperGeometry_ProgramFetch_RunsRealCode_NoBoot()
        {
            // Geometry shaped like the live swapper: MM,PSTP=0x74, MM,PS=3, domain 0. Free pages start
            // high (0x100) so the DIT/code land clear of the low table region, like the real 0xE6..0xFB.
            SyntheticDomain dom = new SyntheticDomain(pstp: 0x74, processSeg: 3, domain: 0, firstFreePage: 0x100);
            dom.CreateProcessSegmentWithDit();

            const uint segment = 1;          // the swapper's code segment (VA 0x08000000..)
            const uint programPsn = 2;       // program_cap[seg1] -> PST[2] (the CODE), as in the real DIT

            // W1 NEG (opcode 0x90, negates X1) then the 0x03 no-op; the 0x00 after is the terminator.
            // MapProgramSegment writes the code at page offset 0, so the entry P is the segment base.
            uint codeBase = dom.MapProgramSegment(segment, programPsn, new byte[] { 0x90, 0x03 });
            Assert.That(codeBase, Is.Not.EqualTo(0), "code must be placed at a real physical page");

            CpuND5000UC cpu = dom.AttachCpu();
            cpu.Regs.Wrf[0] = 5;                                     // X1 = 5
            cpu.Regs.P = segment << 27;                             // 0x08000000 - virtual, segment bit set

            Assert.That(cpu.ProgramMmsEnabled, Is.False, "translation off until the first virtual fetch");
            RunToEnd(cpu, 50);

            Assert.That(cpu.ProgramMmsEnabled, Is.True,
                "the virtual segment-1 fetch must have auto-enabled translation (PS resolved to the DIT)");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-5)),
                "X1 := -5 proves the fetch translated PS -> DIT -> program_cap -> code page and executed - boot-free");
        }

        /// <summary>
        /// DATA-side end-to-end, boot-free (plan 6.2c). The swapper's instruction fetch and its data
        /// accesses use the SAME segment number but DIFFERENT capabilities: the fetch follows
        /// program_cap[seg] -&gt; the code page, a data load/store follows data_cap[seg] -&gt; a
        /// separate data page. This lays both out by hand and runs a real <c>W MOVE B.4, B.8</c>
        /// (read [B+4], write [B+8], both B-relative) with B a VIRTUAL segment-1 address. It proves
        /// the data read AND the data write translate through the DATA capability - the exact fix that
        /// let the live swapper advance through its CALL - and traps the regression where a data access
        /// wrongly used the program capability (it would land on the code page, or OOB). Mirrors the
        /// live boot's data-side landmark (P=0x08000052 CALL -&gt; 0x080081B2) in milliseconds.
        /// </summary>
        [Test]
        public void SwapperGeometry_DataAccess_TranslatesThroughDataCapability_NoBoot()
        {
            SyntheticDomain dom = new SyntheticDomain(pstp: 0x74, processSeg: 3, domain: 0, firstFreePage: 0x100);
            dom.CreateProcessSegmentWithDit();

            const uint segment = 1;          // one logical segment, TWO capabilities (code + data)
            const uint programPsn = 2;       // program_cap[seg1] -> PST[2] -> the CODE page
            const uint dataPsn = 4;          // data_cap[seg1]    -> PST[4] -> a DIFFERENT DATA page

            // W1 =: B.4 (opcode 0x20, the reverse store): write X1 to the memory operand [B + 4*4] (the
            // local :S displacement is word-scaled x4, so d=4 -> B+16 - see
            // InstructionFamilyTests.ReverseStore_W1_ToMemory). With B a virtual segment-1 address this
            // one WRITE must translate through the DATA capability (data_cap[seg1]) - not the program
            // capability the fetch uses - or it OOBs / lands on the code page. One memory op keeps the
            // test unambiguous.
            uint codeBase = dom.MapProgramSegment(segment, programPsn, new byte[]
            {
                0x20,        // W1 =:  (reverse store, register -> memory operand)
                0x40 | 4,    // operand: local :S d=4  -> [B + 16]
                0x03,        // NOOP
            });
            Assert.That(codeBase, Is.Not.EqualTo(0), "code must be placed at a real physical page");

            uint dataBase = dom.MapDataSegment(segment, dataPsn);
            Assert.That(dataBase, Is.Not.EqualTo(codeBase),
                "the DATA page must be a DIFFERENT physical page than the CODE page (capability separation)");
            dom.Mem.Write(dataBase + 16, 4, 0);   // clear the target so the assert cannot pass by accident

            CpuND5000UC cpu = dom.AttachCpu();
            cpu.Regs.Wrf[0] = 0x5EAF00D5;    // X1 - the value to store
            cpu.Regs.P = segment << 27;      // 0x08000000 - virtual code entry (page offset 0)
            cpu.Regs.B = segment << 27;      // 0x08000000 - virtual DATA frame base (same segment number)

            Assert.That(cpu.ProgramMmsEnabled, Is.False, "translation off until the first virtual fetch");
            RunToEnd(cpu, 120);

            Assert.That(cpu.ProgramMmsEnabled, Is.True,
                "the virtual segment-1 fetch must have auto-enabled translation");
            Assert.That(dom.Mem.Read(dataBase + 16, 4), Is.EqualTo(0x5EAF00D5u),
                "mem[B+16] := X1 proves the data WRITE translated through the DATA capability " +
                "(data_cap[seg1] -> the data page), while the fetch used the PROGRAM capability");
            Assert.That(dom.Mem.Read(codeBase + 16, 4), Is.Not.EqualTo(0x5EAF00D5u),
                "regression trap: the store must NOT have landed on the CODE page - that would mean the data " +
                "access wrongly resolved through the program capability instead of the data capability");
        }

        /// <summary>
        /// MULTI-PAGE program fetch, boot-free (plan 6.3 foundation for loading a real .DOM). A real
        /// domain's code segment spans many 2 KB pages mapped through an ASI leaf page table (the real
        /// swapper's segment is pages 0x53..0x72). This lays a &gt;2 KB program with `MapProgramSegmentPaged`
        /// and lets it fetch SEQUENTIALLY across the page-0 -&gt; page-1 boundary: 2048 NOOPs fill page 0,
        /// then a `W1 NEG` sits at virtual offset 2048 (page 1, a DIFFERENT physical page). Executing that
        /// NEG (X1 5 -&gt; -5) proves the fetch walked the leaf table for virtual page 1 - the mechanism a
        /// real multi-page DOM load needs.
        /// </summary>
        [Test]
        public void MultiPageProgram_FetchesAcrossPageBoundary_NoBoot()
        {
            SyntheticDomain dom = new SyntheticDomain(pstp: 0x74, processSeg: 3, domain: 0, firstFreePage: 0x100);
            dom.CreateProcessSegmentWithDit();

            const uint segment = 1;
            const uint programPsn = 2;

            // 2049 bytes: [0..2047] = 0x03 NOOP (all of page 0), [2048] = 0x90 W1 NEG (page 1 offset 0).
            // The byte after (virtual 2049) is an unmapped 0x00 -> the clean "no entry" terminator.
            byte[] code = new byte[2049];
            for (int i = 0; i < 2048; i++) code[i] = 0x03;   // NOOP
            code[2048] = 0x90;                                // W1 NEG on page 1

            uint entry = dom.MapProgramSegmentPaged(segment, programPsn, code);
            Assert.That(entry, Is.EqualTo(segment << 27), "entry is the virtual segment base");

            CpuND5000UC cpu = dom.AttachCpu();
            cpu.Regs.Wrf[0] = 5;                             // X1 = 5
            cpu.Regs.P = entry;                              // 0x08000000 - virtual, page 0 offset 0

            RunToEnd(cpu, 30_000);                           // 2048 NOOPs + NEG - a few thousand microwords

            Assert.That(cpu.ProgramMmsEnabled, Is.True, "the virtual fetch auto-enabled translation");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-5)),
                "X1 := -5 proves the NEG on virtual page 1 was fetched via the ASI leaf table - multi-page " +
                "code executes exactly as a real domain program spanning pages would");
        }

        /// <summary>Records every segment-31 MON and parks the CPU (returns true), so a loaded domain's
        /// first monitor call halts cleanly instead of throwing. Real MON semantics are P2.3.</summary>
        private sealed class RecordingMonSink : IMonitorCallSink
        {
            public readonly List<ushort> Mons = new List<ushort>();
            public bool OnMonitorCall(ushort monNumber, uint argCount, uint[] argAddresses, uint returnAddress)
            {
                Mons.Add(monNumber);
                return true;   // park - the driver would answer + resume (P2.3)
            }
        }

        /// <summary>
        /// P2.2 - load a REAL .DOM into a MAPPED domain and run its code UNDER MMS TRANSLATION (not the
        /// flat NllLoadRealDomTests model). cpu-stat.dom's program segment (21 KB) is mapped through an
        /// ASI leaf page table (`MapProgramSegmentPaged`), its data placed at the segment's DataLB
        /// (`MapDataSegmentPaged`), the MMS roots latched, and the CPU started at the DOM entry (STADDR).
        /// This proves a real domain program FETCHES + EXECUTES its own code through the full
        /// capability -> PST -> PTE walk - the "load DOM code into a new domain" half of the goal - and
        /// reports how far it runs (to its first SINTRAN MON, or a fault). A recording MON sink parks the
        /// first monitor call so it halts cleanly; real MON servicing + resume is P2.3.
        /// </summary>
        [Test]
        public void RealDom_LoadsIntoMappedDomain_RunsRealCodeUnderMms()
        {
            string domPath = System.IO.Path.Combine(RetroCore.Testing.TestDataFiles.Folder("Nd500Domains"), "cpu-stat.dom");
            if (!File.Exists(domPath)) Assert.Ignore($"real dom not present on this box: {domPath}");

            DomFile? dom = DOMLoaders.LoadDomFile(domPath);
            Assert.That(dom?.DOMhdr, Is.Not.Null, "not an ND-500 DOMAIN file");
            var segs = dom!.DOMhdr!.SegmentDescriptors;
            int idx = -1;
            for (int i = 0; i < segs.Length; i++)
                if (segs[i]?.ProgramData is { Length: > 0 }) { idx = i; break; }
            Assert.That(idx, Is.GreaterThanOrEqualTo(0), "no program segment with code");
            var seg = segs[idx]!;

            byte[] pseg = seg.ProgramData!;
            uint segNo = seg.SegmentNumber;                 // 1
            uint segBase = segNo << 27;                     // 0x08000000
            uint staddr = dom.DOMhdr.common.STADDR;
            uint entry = segBase | (staddr & 0x07FFFFFFu);

            // Data image spanning [0, DataLB+DataSZ) with the DSEG content at offset DataLB (+ slack for
            // early stack/scratch), so a data read at virtual DataLB+k sees the real byte.
            int dataSpan = (int)(seg.DataLB + seg.DataSZ);
            byte[] dataImage = new byte[dataSpan + 0x2000];
            if (seg.DataData is { Length: > 0 })
                Array.Copy(seg.DataData, 0, dataImage, (int)seg.DataLB,
                           Math.Min(seg.DataData.Length, dataImage.Length - (int)seg.DataLB));

            SyntheticDomain domain = new SyntheticDomain(pstp: 0x74, processSeg: 3, domain: 0, firstFreePage: 0x100);
            domain.CreateProcessSegmentWithDit();
            domain.MapProgramSegmentPaged(segNo, psn: 2, pseg);          // program cap -> the code
            domain.MapDataSegmentPaged(segNo, psn: 4, dataImage.Length, dataImage);  // data cap -> the data
            // The STACK: SINTRAN gives a program a stack segment as logical segment 0 (CPU-STAT's is
            // psn 13 on the live machine, data cap 0 = 0xC00D). Since rung 14 (2026-09-09) segment-0
            // data addresses translate like any other while data paging is on, so the bed must map
            // one - before, they fell through to physical memory and the bed never noticed.
            domain.MapDataSegmentPaged(0, psn: 5, 0x8000, new byte[0x8000]);

            CpuND5000UC cpu = domain.AttachCpu();
            RecordingMonSink sink = new RecordingMonSink();
            cpu.MonitorCallSink = sink;
            cpu.Regs.P = entry;

            uint maxP = 0;
            int instrs = 0;
            uint lastP = cpu.Regs.P;
            string stop = "tick budget";
            try
            {
                for (int t = 0; t < 2_000_000; t++)
                {
                    cpu.Tick();
                    uint p = cpu.Regs.P;
                    if (p != lastP)
                    {
                        instrs++;
                        if (p >= segBase && p < segBase + (uint)pseg.Length && p > maxP) maxP = p;
                        lastP = p;
                    }
                    if (cpu.State.Stopped != 0) { stop = sink.Mons.Count > 0 ? "MON park" : "CPU stopped"; break; }
                }
            }
            catch (Exception ex)
            {
                stop = $"{ex.GetType().Name}: {ex.Message}";
            }

            var seq = new System.Text.StringBuilder();
            for (int i = 0; i < sink.Mons.Count && i < 12; i++) seq.Append($"{Convert.ToString(sink.Mons[i], 8)}B ");
            TestContext.Out.WriteLine(
                $"cpu-stat MAPPED: entry=0x{entry:X8} (staddr=0o{Convert.ToString((int)staddr, 8)}) "
                + $"maxP=0x{maxP:X8} instrs~{instrs} mmsOn={cpu.ProgramMmsEnabled} "
                + $"mons={sink.Mons.Count} [{seq}] stop='{stop}'");

            Assert.That(cpu.ProgramMmsEnabled, Is.True, "the virtual fetch auto-enabled MMS translation");
            // The milestone: a real .DOM loaded into a MAPPED domain runs its own code through the
            // capability/PST/PTE walk and reaches its first SINTRAN monitor call - "load DOM code into a
            // new domain" all the way to a MON. Real MON servicing + resume is P2.3.
            Assert.That(sink.Mons.Count, Is.GreaterThanOrEqualTo(1),
                $"the real DOM must run under MMS to its first SINTRAN MON "
                + $"(instrs~{instrs}, maxP=0x{maxP:X8}, stop='{stop}')");
        }
    }
}
