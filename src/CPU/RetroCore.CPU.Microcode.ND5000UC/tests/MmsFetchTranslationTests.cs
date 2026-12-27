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
    /// Proves that the CpuND5000UC INSTRUCTION-FETCH path is translated through the <see cref="MmsUnit"/>
    /// when program-MMS is enabled, and stays byte-for-byte identity (plain physical fetch) when it is
    /// not. This is the fix for the swapper crash: with no translation, a fetch at the virtual
    /// P=0x08000004 (segment bit set) indexed the flat backing array out of range and threw
    /// IndexOutOfRange; with translation it must resolve to a real physical page and execute.
    /// </summary>
    /// <remarks>
    /// The success test mirrors the real swapper case: a program in a NON-zero segment (VA segment bit
    /// set, exactly like 0x08000004) that a capability -> PST -> AZI-PSTE walk maps onto a physical
    /// page holding the instruction bytes. The identity test locks the no-regression contract that
    /// every MMS-disabled path (all the InstructionFamily / mailbox / boot tests) is unaffected.
    /// </remarks>
    [TestFixture]
    public class MmsFetchTranslationTests
    {
        private const int NoopEntry = 130;      // octal 000202 - a lone G,OOPS word (same as InstructionFamilyTests)

        // Table geometry in one flat ArrayMicroMemory (byte addresses).
        private const uint PcbBase = 0x1000;    // domain-0 PCB (pcb_pc[] at +0)
        private const uint PstBase = 0x2000;    // 4-byte big-endian PSTEs
        private const uint Domain = 0;
        private const uint Segment = 1;         // a NON-zero segment, so the VA has the segment bit set
        private const uint ProgPsn = 3;         // program capability -> PST[3]
        private const uint ProgPfn = 0x40;      // AZI: PST[3].pfn -> physical page 0x40 (byte 0x20000)
        private const uint PageOffset = 0x100;  // in-page offset (< 2KB, so AZI L1/L2 index stay zero)

        // Process-segment geometry (ROOT-CAUSE FIX 2026-08-18): the domain's capability tables live ON
        // the process segment named by the MM,PS register, which is itself resolved through the PST. The
        // auto-enable path must resolve PS -> process-segment page and read the capability THERE, not at
        // a flat base. ProcSegPsn = the PS register value; PST[ProcSegPsn] = AZI -> DitPfn (the page that
        // holds the DIT / capability tables).
        private const uint ProcSegPsn = 5;      // MM,PS = 5 ; PST[5] -> the DIT page
        private const uint DitPfn = 0x30;       // AZI: process segment sits on physical page 0x30 (byte 0x18000)

        private static CpuND5000UC CreateRunner(out ArrayMicroMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(1024 * 1024);   // 1 MB - room for tables + the mapped page
            cpu.Memory = mem;
            cpu.State.Mpc = NoopEntry;
            return cpu;
        }

        /// <summary>Runs until the program falls off its end (the fetch of the unmapped 0x00 byte
        /// after the last instruction throws "no entry" - the expected terminator).</summary>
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
        /// With program-MMS enabled, a fetch at a virtual address in segment 1 resolves through the
        /// program capability + an AZI PSTE onto the physical page, and the instruction there executes.
        /// This is the exact shape that crashed before wiring: segment-bit-set virtual P, no identity
        /// backing store at that address.
        /// </summary>
        [Test]
        public void EnabledProgramMms_FetchAtVirtualSegment_TranslatesAndExecutes()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);

            // Program capability for segment 1 -> PSN 3; PST[3] = AZI direct page 0x40.
            uint progCapAddr = PcbBase + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u);
            mem.Write(progCapAddr, 2, ProgPsn);                                   // program cap (no indirect bit)
            mem.Write(PstBase + (ProgPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize,
                (ProgPfn & 0x3FFFFFFFu));                                          // AZI (mode 0) | pfn 0x40

            // Physical page the walk lands on, and the virtual address SINTRAN would run at.
            uint physical = (ProgPfn << MmsUnit.PageShift) | PageOffset;          // 0x20000 | 0x100 = 0x20100
            uint virtualP = (Segment << 27) | PageOffset;                          // 0x08000100 (segment 1)

            // Write the macro program AT THE PHYSICAL PAGE (not at the virtual address - nothing backs
            // that in the flat store, which is the whole point).
            mem.Write(physical, 1, 0x90);          // W1 NEG  (opcode 0x90, entry 000254 - negate X1)
            mem.Write(physical + 1, 1, 0x03);      // NOOP

            cpu.Regs.Wrf[0] = 5;                    // X1 = 5
            cpu.Regs.P = virtualP;                  // <-- virtual, segment bit set (the crash address shape)
            cpu.EnableProgramMms(PstBase, PcbBase, Domain);

            RunToEnd(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-5)),
                "X1 := -5 proves the fetch at the virtual segment-1 address translated to the physical page and executed");
        }

        /// <summary>
        /// The AUTO-ENABLE trigger, ROOT-CAUSE-FIX shape (2026-08-18): without any explicit
        /// EnableProgramMms call, a fetch at a virtual segment-1 address with the MMS roots latched
        /// (Imm[0]=MM,PSTP, Imm[7]=MM,DOM, Imm[5]=MM,PS) self-configures and translates. Crucially the
        /// capability tables are placed ON THE PROCESS SEGMENT (resolve PS -> its page), NOT at a flat
        /// base - so this test fails if the code ever regresses to the old flat pcb_base derivation.
        /// This mirrors the real swapper (PSTP=0x74, DOM=0, PS=3 in the live capture): the capabilities
        /// live on the process segment's page, where program_cap[seg1] points at the code.
        /// </summary>
        [Test]
        public void LatchedRoots_FetchAtVirtualSegment_AutoEnablesAndTranslates()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);

            // PST[ProcSegPsn] = AZI -> the DIT page; the capability tables live THERE.
            uint ditBase = DitPfn << MmsUnit.PageShift;                                       // process-segment page 0
            mem.Write(PstBase + (ProcSegPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (DitPfn & 0x3FFFFFFFu));

            // program_cap[seg1] ON the DIT page -> PSN 3 ; PST[3] = AZI -> the code page.
            uint progCapAddr = ditBase + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u);
            mem.Write(progCapAddr, 2, ProgPsn);
            mem.Write(PstBase + (ProgPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (ProgPfn & 0x3FFFFFFFu));

            // TRAP for regression: put a DIFFERENT (wrong) program cap at the OLD flat base (page 0 /
            // PcbBase). If translation ever reads caps from a flat base again it would pick THIS one
            // (PSN 7 -> an unmapped PST entry) and fault instead of executing.
            uint flatCapAddr = 0u + (Domain * MmsUnit.PcbStride) + MmsUnit.PcbProgramCapOffset + (Segment * 2u);
            mem.Write(flatCapAddr, 2, 7u);

            uint physical = (ProgPfn << MmsUnit.PageShift) | PageOffset;
            uint virtualP = (Segment << 27) | PageOffset;
            mem.Write(physical, 1, 0x90);          // W1 NEG
            mem.Write(physical + 1, 1, 0x03);      // NOOP

            cpu.Regs.Wrf[0] = 9;
            cpu.Regs.P = virtualP;
            // Latch the roots the way a context load would, but do NOT call EnableProgramMms.
            cpu.Regs.Imm[0] = PstBase >> MmsUnit.PageShift;   // MM,PSTP -> PstBase
            cpu.Regs.Imm[7] = Domain;                         // MM,DOM  -> domain 0
            cpu.Regs.Imm[5] = ProcSegPsn;                     // MM,PS   -> the process segment (resolved via PST)

            Assert.That(cpu.ProgramMmsEnabled, Is.False, "must start disabled - the fetch itself triggers enable");
            RunToEnd(cpu, 50);

            Assert.That(cpu.ProgramMmsEnabled, Is.True, "the virtual fetch with latched PSTP must have auto-enabled translation");
            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-9)),
                "X1 := -9 proves the auto-configured translation read the capability FROM THE PROCESS SEGMENT (not the flat base) and fetched the right page");
        }

        /// <summary>
        /// Unit test of the ROOT-CAUSE-FIX primitive <see cref="MmsUnit.ResolvePhysicalSegmentBase"/>:
        /// the process-segment (PS) register resolves through the PST to its page-0 byte base, for each
        /// index mode (AZI direct + ASI one-level). This is the step the old flat pcb_base skipped.
        /// </summary>
        [Test]
        public void ResolvePhysicalSegmentBase_ResolvesPsThroughPst_ForAziAndAsi()
        {
            ArrayMicroMemory mem = new ArrayMicroMemory(1024 * 1024);
            MmsUnit mms = new MmsUnit { PstBase = PstBase };

            // AZI: PST[5] = mode 0 | pfn 0x30 -> base 0x30<<11 = 0x18000.
            mem.Write(PstBase + (5u * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, 0x30u);
            Assert.That(mms.ResolvePhysicalSegmentBase(mem, 5u), Is.EqualTo(0x30u << MmsUnit.PageShift),
                "AZI process segment resolves to its single page");

            // ASI: PST[6] = mode 1 | pfn 0x41 (the page table); PTE[0] = leaf pfn 0x42 -> base 0x42<<11.
            mem.Write(PstBase + (6u * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (1u << 30) | 0x41u);
            mem.Write(0x41u << MmsUnit.PageShift, (int)MmsUnit.EntrySize, 0x42u);
            Assert.That(mms.ResolvePhysicalSegmentBase(mem, 6u), Is.EqualTo(0x42u << MmsUnit.PageShift),
                "ASI process segment resolves through its page table's first PTE");
        }

        /// <summary>
        /// The exact bug reproduction (regression guard): the DATA capability and PROGRAM capability for
        /// the SAME segment point at DIFFERENT PST entries (as in the real swapper: data -> the
        /// system-table region, program -> the code). The instruction fetch must follow the PROGRAM
        /// capability on the PROCESS SEGMENT. If the base derivation regresses (flat base, or reading the
        /// data cap), the fetch would land on the data page and fail. Uses EnableProgramMms with the
        /// resolved process-segment base to keep the assertion on the walk, not the latch plumbing.
        /// </summary>
        [Test]
        public void ProgramFetch_FollowsProgramCapOnProcessSegment_NotDataCap()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);
            uint ditBase = DitPfn << MmsUnit.PageShift;

            // program_cap[seg1] -> PSN 3 (code) ; data_cap[seg1] -> PSN 4 (a DIFFERENT, data page).
            mem.Write(ditBase + MmsUnit.PcbProgramCapOffset + (Segment * 2u), 2, ProgPsn);   // 3 -> code
            mem.Write(ditBase + MmsUnit.PcbDataCapOffset + (Segment * 2u), 2, 4u);           // 4 -> data
            mem.Write(PstBase + (ProgPsn * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, (ProgPfn & 0x3FFFFFFFu)); // PST[3] AZI 0x40
            mem.Write(PstBase + (4u * MmsUnit.EntrySize), (int)MmsUnit.EntrySize, 0x50u);    // PST[4] AZI 0x50 (data page)

            uint codePhysical = (ProgPfn << MmsUnit.PageShift) | PageOffset;                 // via PROGRAM cap
            uint dataPhysical = (0x50u << MmsUnit.PageShift) | PageOffset;                   // via DATA cap (wrong for fetch)
            mem.Write(codePhysical, 1, 0x90);       // W1 NEG at the CODE page
            mem.Write(codePhysical + 1, 1, 0x03);   // NOOP
            mem.Write(dataPhysical, 1, 0x00);       // the DATA page holds a 0 (would be "no entry" if mis-followed)

            cpu.Regs.Wrf[0] = 4;
            cpu.Regs.P = (Segment << 27) | PageOffset;
            cpu.EnableProgramMms(PstBase, ditBase, Domain);   // base = the resolved process-segment (DIT) page

            RunToEnd(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-4)),
                "the instruction fetch followed the PROGRAM capability (-> code page), not the data capability");
        }

        /// <summary>
        /// The no-regression contract: with program-MMS DISABLED (the default for every existing
        /// test), the fetch is a plain physical read at P - identical to today's behaviour. Same
        /// program placed directly at a physical P executes exactly as before.
        /// </summary>
        [Test]
        public void DisabledProgramMms_FetchIsPlainPhysical_Unchanged()
        {
            CpuND5000UC cpu = CreateRunner(out ArrayMicroMemory mem);

            const uint p = 0x5000;
            mem.Write(p, 1, 0x90);                  // W1 NEG
            mem.Write(p + 1, 1, 0x03);              // NOOP

            cpu.Regs.Wrf[0] = 7;
            cpu.Regs.P = p;
            Assert.That(cpu.ProgramMmsEnabled, Is.False, "MMS must be off by default");

            RunToEnd(cpu, 50);

            Assert.That(cpu.Regs.Wrf[0], Is.EqualTo(unchecked((uint)-7)), "identity fetch executes as before");
        }
    }
}
