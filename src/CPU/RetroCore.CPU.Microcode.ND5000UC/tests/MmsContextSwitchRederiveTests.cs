//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// A SECOND process context loaded after program-MMS is already on. The microcode's CNTXTLOAD
    /// writes the new process segment through <c>NEW_PS_1 @015043 D,MM,PS</c> (and the domain
    /// through <c>NEW_CED @015054 D,MM,DOM</c>); the hardware MMS then walks THAT process's
    /// capability tables. The engine keeps a derived snapshot of the bases, and until 2026-09-08 it
    /// kept the snapshot taken at the FIRST process's first fetch for the whole run - so on
    /// ND5000UC run660 the user program started by SINTRAN's <c>run</c> (process 1, P=0x08000004)
    /// fetched through the SWAPPER's capability table instead of page-faulting on its own, and the
    /// ND-100 never got the page-fault message the macro control posts at once. These fixtures pin
    /// the invalidation: the latch write marks the roots dirty, and the next fetch re-derives.
    /// </summary>
    [TestFixture]
    public class MmsContextSwitchRederiveTests
    {
        private const int NoopEntry = 130;      // octal 000202 - a lone G,OOPS word
        private const int NewPs1 = 0x1A23;      // octal 015043 NEW_PS_1: ALU,A TYP,HW A,SC13 D,MM,PS
        private const int NewCedPlus1 = 0x1A2C; // octal 015054 (NEW_CED+1): ... D,MM,DOM

        private const uint PstBase = 0x2000;
        private const uint Domain = 0;
        private const uint Segment = 1;
        private const uint PageOffset = 0x100;

        // Process A (the swapper's shape): MM,PS = 5 -> DIT page 0x30; program cap seg1 -> PSN 3 -> page 0x40.
        private const uint PsA = 5, DitPfnA = 0x30, ProgPsnA = 3, ProgPfnA = 0x40;
        // Process B (the user program): MM,PS = 6 -> DIT page 0x31; program cap seg1 -> PSN 8 -> page 0x60.
        private const uint PsB = 6, DitPfnB = 0x31, ProgPsnB = 8, ProgPfnB = 0x60;

        private static CpuND5000UC CreateRunner(out ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(1024 * 1024);
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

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

        /// <summary>Lays out one process: PST[ps] -> its DIT page, program cap for seg1 ON that page -> progPsn, PST[progPsn] -> code page.</summary>
        private static void LayOutProcess(ArrayMicroMemory mem, uint ps, uint ditPfn, uint progPsn, uint progPfn)
        {
            uint ditBase = ditPfn << MmsUnit.PageShift;
            mem.Write(PstBase + (ps * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, ditPfn & 0x3FFFFFFFu);
            uint progCapAddr = ditBase + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u);
            mem.Write(progCapAddr, 2, progPsn);
            mem.Write(PstBase + (progPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, progPfn & 0x3FFFFFFFu);
        }

        private static void LatchRoots(CpuND5000UC cpu, uint ps)
        {
            cpu.Regs.Imm[0] = PstBase >> MmsUnit.PageShift;   // MM,PSTP
            cpu.Regs.Imm[7] = Domain;                         // MM,DOM
            cpu.Regs.Imm[5] = ps;                             // MM,PS
        }

        /// <summary>
        /// The real NEW_PS_1 microword's destination write (D,MM,PS) and the NEW_CED+1 write
        /// (D,MM,DOM) must mark the MMS roots dirty; an ordinary MM latch (MM,PHS @015044) must not.
        /// </summary>
        [Test]
        public void MmPsAndMmDomWrites_MarkTheRootsDirty()
        {
            CpuND5000UC cpu = CreateRunner(out _);
            cpu.Regs.MmsRootsDirty = false;

            ref readonly Microword newPs1 = ref cpu.Cache.Words[NewPs1];
            OperandRouter.WriteDest(cpu.Regs, in newPs1, 6u);
            Assert.That(cpu.Regs.Imm[5], Is.EqualTo(6u), "NEW_PS_1 @015043 writes MM,PS (Imm[5]) on the instruction bank");
            Assert.That(cpu.Regs.MmsRootsDirty, Is.True, "a MM,PS write invalidates the derived bases");

            cpu.Regs.MmsRootsDirty = false;
            ref readonly Microword newCed = ref cpu.Cache.Words[NewCedPlus1];
            OperandRouter.WriteDest(cpu.Regs, in newCed, 2u);
            Assert.That(cpu.Regs.Imm[7], Is.EqualTo(2u), "NEW_CED+1 @015054 writes MM,DOM (Imm[7])");
            Assert.That(cpu.Regs.MmsRootsDirty, Is.True, "a MM,DOM write invalidates the derived bases");

            cpu.Regs.MmsRootsDirty = false;
            ref readonly Microword newPs1Plus1 = ref cpu.Cache.Words[NewPs1 + 1];   // 015044 D,MM,PHS
            OperandRouter.WriteDest(cpu.Regs, in newPs1Plus1, 9u);
            Assert.That(cpu.Regs.MmsRootsDirty, Is.False, "MM,PHS is not a translation root");
        }

        /// <summary>
        /// Process A runs (auto-enable at its first virtual fetch), then the roots are re-latched
        /// for process B the way CNTXTLOAD does. The SAME virtual P must now fetch process B's code:
        /// A's page negates X1 once, B's page negates it twice.
        /// </summary>
        [Test]
        public void SecondContextLoad_FetchFollowsTheNewProcessSegment()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            LayOutProcess(mem, PsA, DitPfnA, ProgPsnA, ProgPfnA);
            LayOutProcess(mem, PsB, DitPfnB, ProgPsnB, ProgPfnB);

            uint virtualP = (Segment << 27) | PageOffset;
            uint codeA = (ProgPfnA << MmsUnit.PageShift) | PageOffset;
            uint codeB = (ProgPfnB << MmsUnit.PageShift) | PageOffset;
            mem.Write(codeA, 1, 0x90); mem.Write(codeA + 1, 1, 0x03);                              // W1 NEG ; NOOP
            mem.Write(codeB, 1, 0x90); mem.Write(codeB + 1, 1, 0x90); mem.Write(codeB + 2, 1, 0x03); // W1 NEG ; W1 NEG ; NOOP

            // Process A.
            cpu.Regs.Wrf[0] = 9;
            cpu.Regs.P = virtualP;
            LatchRoots(cpu, PsA);
            RunToEnd(cpu, 50);
            Assert.That(cpu.ProgramMmsEnabled, Is.True);
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-9)), "process A's page ran (one negate)");

            // CNTXTLOAD for process B: the microcode's own D,MM,PS write.
            cpu.Regs.Wrf[0] = 9;
            cpu.Regs.P = virtualP;
            cpu.State.Mpc = NoopEntry;
            ref readonly Microword newPs1 = ref cpu.Cache.Words[NewPs1];
            OperandRouter.WriteDest(cpu.Regs, in newPs1, PsB);
            RunToEnd(cpu, 50);
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(9u),
                "after MM,PS := process B the same virtual P must fetch B's page (two negates); a stale snapshot would run A's page again and leave -9");
        }

        /// <summary>
        /// The run668 shape, exactly as the macro control reports it ("PST entry 11 is ZERO - no
        /// mapping exists (segment 1, cap=0x000B)"): process B's program capability names a PSN
        /// whose PST ENTRY IS THE WORD ZERO. Decoded naively that is mode AZI with page frame 0, i.e.
        /// physical page 0, and the fetch at 0x08000004 came back as opcode 0 from physical
        /// address 4. It must page-fault instead, and nothing at physical 4 may run.
        /// </summary>
        [Test]
        public void SecondContextLoad_ZeroPstEntry_PageFaultsInsteadOfMappingPageZero()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            LayOutProcess(mem, PsA, DitPfnA, ProgPsnA, ProgPfnA);
            // Process B: DIT page and a program cap -> PSN 8; PST[8] stays the word 0.
            uint ditBaseB = DitPfnB << MmsUnit.PageShift;
            mem.Write(PstBase + (PsB * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, DitPfnB & 0x3FFFFFFFu);
            mem.Write(ditBaseB + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u), 2, ProgPsnB);
            mem.Write(PstBase + (ProgPsnB * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, 0u);

            uint virtualP = (Segment << 27) | 4u;   // 0x08000004
            uint codeA = (ProgPfnA << MmsUnit.PageShift) | 4u;
            mem.Write(codeA, 1, 0x90); mem.Write(codeA + 1, 1, 0x03);
            // A trap at physical address 4: W1 NEG there must NOT execute either.
            mem.Write(4u, 1, 0x90); mem.Write(5u, 1, 0x03);

            cpu.Regs.Wrf[0] = 3;
            cpu.Regs.P = virtualP;
            LatchRoots(cpu, PsA);
            RunToEnd(cpu, 50);
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-3)), "process A ran");

            cpu.Regs.Wrf[0] = 3;
            cpu.Regs.P = virtualP;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.IduSts &= ~0xFFu;
            ref readonly Microword newPs1 = ref cpu.Cache.Words[NewPs1];
            OperandRouter.WriteDest(cpu.Regs, in newPs1, PsB);

            cpu.Tick();

            Assert.That(cpu.Regs.IduSts & 0xFFu, Is.EqualTo((uint)MmsUnit.TrapPageFault),
                "a ZERO PST entry is 'no mapping exists': the fetch must raise PGF (0o46)");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(3u), "neither process A's code nor physical page 0 may have run");
            Assert.That(cpu.Regs.P, Is.EqualTo(virtualP), "P must stay at the faulting instruction");

            // THE MMS-FAULT DELIVERY (2026-09-08, run670): the microcode's TRAP_SAM triages an MMS
            // fault from AFLAG bit 8 + IMM,STS, not from the trap number. Without them the page
            // fault was routed as a numbered trap subject to the trap-enable word (0 for a fresh
            // process) and SINTRAN got "TRAP HANDLER MISSING" instead of a swapper page-in.
            Assert.That(cpu.Regs.Access.InstructionMmsTrapPending, Is.EqualTo(1), "AFLAG bit 8: instruction-side MMS fault pending");
            Assert.That(cpu.Regs.Imm[11] & 0xFu, Is.EqualTo(MmsUnit.FaultCodeZeroPst), "IMM,STS carries the MMWHERE code 0xD (zero PST entry)");
            Assert.That(cpu.Regs.Imm[11] & 0x80000040u, Is.EqualTo(0x80000040u), "IMM,STS: fault flag + I-channel, the macro's 0x8000004D shape");
            Assert.That(cpu.Regs.Imm[2], Is.EqualTo(virtualP), "IMM,LA holds the faulting logical address for the trap record");
            // The rest of the latch set TRAP_IFC2 reads (012760 IMM,PHYS, 012761 IMM,CAP): the trap
            // record's halfword 17 is IMM,CAP's low half = the PSN SINTRAN hands the swapper as the
            // segment to page in. With these at 0 the swapper answered 2067B (ND5000UC run676).
            Assert.That(cpu.Regs.Imm[4], Is.EqualTo((uint)ProgPsnB), "IMM,CAP holds the capability word the walk read");
            Assert.That(cpu.Regs.Imm[10], Is.EqualTo((uint)ProgPsnB & MmsUnit.CapPsnMask), "IMM,PHYS holds the physical segment number");
            Assert.That(cpu.Regs.Imm[3], Is.EqualTo(0u), "IMM,WR: a fetch is not a write");
            Assert.That(cpu.Regs.Access.ReadAflag() & (1u << AccessModule.InstructionMmsTrapBit), Is.Not.EqualTo(0u), "the bit is visible where TRAP_SAM reads it");

            // And the REAL microcode's triage takes the MMS-fault route: from the trap vector,
            // TRAP_SAM -> TRAP_NDF -> (AFLAG bit 8) -> TRAP_IFC @012743 -> TRAP_MONC (not 6/7) ->
            // TRAP_IFC1/2, on to the page-fault handler TRAP_PGF0 @013430. Record the path.
            System.Collections.Generic.List<int> path = new System.Collections.Generic.List<int>();
            bool sawIfc = false, sawPgf0 = false, sawThm = false;
            for (int t = 0; t < 800 && !sawPgf0; t++)
            {
                int mpc = cpu.State.Mpc;
                path.Add(mpc);
                if (mpc == 0x15E3) sawIfc = true;    // 0o12743 TRAP_IFC
                if (mpc == 0x1718) sawPgf0 = true;   // 0o13430 TRAP_PGF0
                if (mpc == 0x1711) sawThm = true;    // 0o13421 TRAP_THM
                try { cpu.Tick(); } catch (System.InvalidOperationException ex) { Assert.Fail("microword threw at Mpc=0o" + System.Convert.ToString(mpc, 8) + ": " + ex.Message); }
            }
            string trail = string.Join(",", path.ConvertAll(p => System.Convert.ToString(p, 8)));
            Assert.That(sawIfc, Is.True, "TRAP_SAM must take the instruction-fault route (TRAP_IFC @012743): " + trail);
            Assert.That(sawThm, Is.False, "the page fault must NOT be routed as 'trap handler missing' (TRAP_THM @013421): " + trail);
            Assert.That(sawPgf0, Is.True, "the fault-code vector must reach TRAP_PGF0 @013430 (stop + swapper message): " + trail);
        }

        /// <summary>
        /// The run660 shape: process B's program capability names a PSN whose PST entry is EMPTY
        /// (its pages are not in yet). The fetch at 0x08000004 must PAGE-FAULT (trap 0o46 pending)
        /// and must NOT execute process A's code that lives at the same virtual address.
        /// </summary>
        [Test]
        public void SecondContextLoad_UnmappedPage_PageFaultsInsteadOfRunningTheOldProcess()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            LayOutProcess(mem, PsA, DitPfnA, ProgPsnA, ProgPfnA);
            // Process B: DIT page and a program cap -> PSN 8; PST[8] = ASI (mode 1) with a page table
            // whose PTEs are all ZERO = "not present" (the control's shape: PST[11]=0x40000FF9 and the
            // first fetch page-faults, run656 montrail #49).
            uint ditBaseB = DitPfnB << MmsUnit.PageShift;
            mem.Write(PstBase + (PsB * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, DitPfnB & 0x3FFFFFFFu);
            mem.Write(ditBaseB + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u), 2, ProgPsnB);
            const uint pageTablePfnB = 0x70;   // the page table page, left all zero
            mem.Write(PstBase + (ProgPsnB * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (1u << 30) | pageTablePfnB);

            uint virtualP = (Segment << 27) | 4u;   // 0x08000004, the real entry P
            uint codeA = (ProgPfnA << MmsUnit.PageShift) | 4u;
            mem.Write(codeA, 1, 0x90); mem.Write(codeA + 1, 1, 0x03);

            cpu.Regs.Wrf[0] = 3;
            cpu.Regs.P = virtualP;
            LatchRoots(cpu, PsA);
            RunToEnd(cpu, 50);
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-3)), "process A ran");

            cpu.Regs.Wrf[0] = 3;
            cpu.Regs.P = virtualP;
            cpu.State.Mpc = NoopEntry;
            cpu.Regs.IduSts &= ~0xFFu;
            ref readonly Microword newPs1 = ref cpu.Cache.Words[NewPs1];
            OperandRouter.WriteDest(cpu.Regs, in newPs1, PsB);

            // One tick: the fetch page-faults. The dispatch must NOT decode the zero the faulted
            // read returned (until 2026-09-08 it threw "Opcode 0 has no entry in the reconstructed
            // dispatch map" - which this test hid with a try/catch; ND5000UC run668 hit it on the
            // ladder and the station stopped the CPU). The trap divert lands on CS 000100 at the
            // next boundary with P still at the faulting instruction.
            cpu.Tick();

            Assert.That(cpu.Regs.IduSts & 0xFFu, Is.EqualTo((uint)MmsUnit.TrapPageFault),
                "the fetch at 0x08000004 for process B must raise PGF (0o46): its page is not in");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(3u), "process A's code at the same virtual P must NOT have run");
            Assert.That(cpu.Regs.P, Is.EqualTo(virtualP), "P must stay at the faulting instruction for TRAP_SAM's record");
            cpu.Tick();
            Assert.That(cpu.State.Mpc, Is.Not.EqualTo(NoopEntry), "the next tick must be inside the trap pipeline, not the fetch word");
        }
    }
}
