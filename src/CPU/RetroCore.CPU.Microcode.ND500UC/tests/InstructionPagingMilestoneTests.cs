//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// MILESTONE 6b: INSTRUCTION-SIDE paging. A real 3START whose context AL#17
    /// word turns IPROCC.PON on (bits 31-24 = the IPROCC image, start path
    /// 011507-011517): instruction FETCHES translate through the IMM, the first
    /// fetch misses the ITSB, the hardware raises S2 bit 8 (instruction
    /// failure, NEC-01 §3.17.3), the sorter's I-side triage (011133-011135:
    /// ISTS0 bit 4, IMSTS bit 6 TSEF) dispatches the REAL instruction walker
    /// (012207-012324) which reads the PROGRAM capability at DIT + seg*2 (the
    /// program table at +0, 012245-012247; the data table sits at +100B), walks
    /// PST/index, writes D,ITSB (012304/012320) and RESTARTS - the program then
    /// fetches from the PHYSICAL page and runs. A zero index entry instead
    /// answers the carved 46B record with the PROGRAM-side flag: composed
    /// status = TRAPINF&lt;&lt;8 | subtype +100B.
    /// </summary>
    [TestFixture]
    public class InstructionPagingMilestoneTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;
        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;

        // ── classic tables: PST at 0 (PSTBASE = the 007771 LARG = 0), DIT page
        // 2. The PROGRAM segment 0 maps logical page 3 -> physical page 7. ──
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint ProgPsn = 3;             // program segment 0's physical segment
        private const uint IndexPage = 1;           // single-index page (0x800)
        private const uint ProgLaPage = 3;          // logical page 3 (0x1800-0x1FFF)
        private const uint ProgPhysPage = 7;        // physical page 7 (0x3800-0x3FFF)

        private const uint ProgramLa = ProgLaPage * 2048;           // logical 0x1800
        private const uint ProgramPhys = ProgPhysPage * 2048;       // physical 0x3800
        private const uint SecondPhysPage = 8;                      // logical page 4 -> physical page 8
        private const uint SecondPhys = SecondPhysPage * 2048;      // physical 0x4000

        /// <summary>
        /// Stages a 3START whose INSTRUCTION side pages (IPROCC.PON in AL#17
        /// bits 31-24); the data side stays physical (DPROCC image 0). The
        /// program bytes live ONLY at the PHYSICAL page - a non-translating
        /// fetch would read zeros at the logical address.
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, bool mapProgramPage,
            out Nd3022Model nd3022, out ArrayMicroMemory mem)
        {
            return ActivatedStart(program, mapProgramPage, out nd3022, out mem, 0, false);
        }

        /// <summary>
        /// As above, but the program can start part-way into the page
        /// (<paramref name="programOffset"/>) so an instruction can be made to
        /// STRADDLE the page boundary, and the FOLLOWING logical page 4 can be
        /// mapped too (<paramref name="mapSecondPage"/>) - logical page 4
        /// -&gt; physical page 8.
        /// </summary>
        private static CpuND500UC ActivatedStart(byte[] program, bool mapProgramPage,
            out Nd3022Model nd3022, out ArrayMicroMemory mem,
            uint programOffset, bool mapSecondPage)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            // 32 KB, not 16 - the straddle test needs a SECOND physical program
            // page (page 8 = 0x4000), which 16 KB cannot hold.
            mem = new ArrayMicroMemory(32 * 1024);
            cpu.Memory = mem;

            mem.Write(Ps * 2, 2, DitPage);                  // PST[1] = direct -> DIT page
            mem.Write(ProgPsn * 2, 2, 0x4000u | IndexPage); // PST[3] = single-index
            // DIT dom 0, PROGRAM cap for seg 0 at +0 (the data table is at
            // +100B): direct program capability = PSN in the low 13 bits
            // (ND-05.009.4 fig 9; bit 15 = indirect, off).
            mem.Write(DitPage * 2048 + 0, 2, ProgPsn);
            if (mapProgramPage)
            {
                mem.Write(IndexPage * 2048 + ProgLaPage * 2, 2, ProgPhysPage);
            }
            if (mapSecondPage)
            {
                mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
            }

            // Context: P = the LOGICAL program address; AL#17 packs
            // IPROCC image (bits 31-24) = PON, DPROCC image (23-16) = 0, PS.
            mem.Write(CtxBase + 0, 4, ProgramLa + programOffset);
            mem.Write(CtxBase + 16, 4, 0x11111111);         // slot 5: X#0 = W1
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | Ps);
            mem.Write(CtxBase + 4 * 23, 4, 0);              // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);              // AM#14 alternative domain

            // Program bytes at the PHYSICAL page only. Bytes that run past the
            // end of page 3 land on the SECOND physical page, which is what
            // makes a straddling instruction a real translation test rather
            // than a contiguous-memory one.
            for (uint i = 0; i < program.Length; i++)
            {
                uint off = programOffset + i;
                mem.Bytes[(off < 2048 ? ProgramPhys + off : SecondPhys + (off - 2048))] = program[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 6] = 0x13;                  // MICFU = 23B 3START
            for (uint i = 7; i < 32; i++)
            {
                m[MsgBase + i] = 0;
            }

            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            return cpu;
        }

        private static void RunToIdle(CpuND500UC cpu)
        {
            const int ActivateEntry = 0xF78;        // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 20000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// A program page that is in the tables but has no memory behind it is a memory timeout on the instruction side: cause 106 (011133B, 011134B
        /// to 011143B).
        /// </summary>
        [Test]
        public void ProgramPage_WithNoMemoryBehindIt_IsAMemoryTimeout()
        {
            const uint PageOutsideTheMemory = 100;      // 32 KB of memory is pages 0 to 15
            CpuND500UC cpu = ActivatedStart(new byte[] { 0x54, 0x02, 0x00 }, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(IndexPage * 2048 + ProgLaPage * 2, 2, PageOutsideTheMemory);
            RunToIdle(cpu);

            Assert.That(cpu.ExecCount[0x1263], Is.EqualTo(1), "011143B, cause 106, ran once");
            Assert.That(cpu.ExecCount[0x1265], Is.Zero, "011145B, the cause of a translation fault, did not run");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "no instruction ran");
            Assert.That(cpu.Regs.Imm.Sts1Upper & 0x0400, Is.Zero, "the timeout is cleared (011341B)");
        }

        /// <summary>
        /// THE MILESTONE: instruction fetches translate through the IMM. The
        /// first fetch (PRF,START at 011400) misses the ITSB, the REAL
        /// instruction walker (012207+) maps the page through the PROGRAM
        /// capability and restarts; the macro program - visible ONLY at the
        /// physical page - then runs to its normal 41B stop.
        /// </summary>
        [Test]
        public void Real3Start_InstructionPaging_FetchThroughRealIWalker()
        {
            byte[] program =
            {
                0x54, 0x02,                         // W1 + 2 (register + short constant - no data access)
                0x54, 0x05,                         // W1 + 5
                0x00,                               // terminator
            };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            // The program REALLY ran - and it only exists at the physical page.
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u + 7),
                "W1 = context value + 2 + 5 - the fetches translated to the physical page");

            // Exactly one instruction-side walk (all bytes share page 3).
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.EqualTo(1), "one ITSB miss (the first fetch)");
            Assert.That(cpu.Regs.Imm.TsbHits, Is.GreaterThan(0), "the restart + later fetches hit");
            Assert.That(cpu.Regs.Imm.Locked, Is.False, "the walker ended the blocking (bit 3 of control register 1)");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.Zero, "data side physical - no data walks");

            // The REAL instruction walker executed: head, program-capability
            // path and the D,ITSB write (012304 main / 012320 alternate).
            Assert.That(cpu.ExecCount[0x148A], Is.GreaterThan(0), "012212: I-walker head (ILADDR reload)");
            Assert.That(cpu.ExecCount[0x14A5], Is.GreaterThan(0), "012245: program-side domain arm");
            Assert.That(cpu.ExecCount[0x14C4] + cpu.ExecCount[0x14D0], Is.GreaterThan(0),
                "012304/012320: D,ITSB write");

            // Normal stop - the walk left no trace in the answer.
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN = 41B (the terminator)");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// AN INSTRUCTION THAT STRADDLES A PAGE BOUNDARY (2026-08-19). This is
        /// the shape that stops SINTRAN's swapper during RUN: at PSEG 0x17FE it
        /// executes <c>78 c4 08 02 3f 28</c> = <c>W1 / &lt;absolute&gt;</c>, six
        /// bytes running 0x17FE..0x1803 - so the opcode and one operand byte are
        /// on one page and the four address-part bytes are on the NEXT one. The
        /// engine's fault trail showed the decode faulting on the second page
        /// (<c>IMM LADDR=0x08001800</c>) and then a data access going out at
        /// <c>LADDR=0x00000000</c> - an address no operand of that instruction
        /// has - which is what SINTRAN reported as PROTECT VIOLATION /
        /// "accessing non existing logical segment, capability is 0".
        /// <para>Here BOTH pages are mapped, so nothing may fault at all and the
        /// instruction must simply work: a decode that reads its operand bytes
        /// through the IMM one at a time crosses the boundary without noticing.
        /// The sibling test below removes the second page's mapping so the
        /// walker has to map it mid-instruction.</para>
        /// </summary>
        [Test]
        public void Straddle_InstructionCrossesPageBoundary_BothPagesMapped()
        {
            // At logical 0x1FFE: `W2 := <absolute 0x2FF8>` = 0D C4 00 00 2F F8
            // (two bytes on page 3, the four address bytes on page 4), then the
            // 00 terminator.
            byte[] program = { 0x0D, 0xC4, 0x00, 0x00, 0x2F, 0xF8, 0x00 };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7FE, mapSecondPage: true);
            mem.Write(0x2FF8, 4, 0x5A5A1234);           // the data side is physical here

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x5A5A1234u),
                "W2 must hold the loaded word - the four address-part bytes come from the SECOND page");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 (normal answer)");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21),
                "TRAPN = 41B - the 00 terminator, i.e. the straddling instruction RETIRED first");
        }

        /// <summary>
        /// The same straddling instruction with the SECOND page unmapped: the
        /// decode faults part-way through the instruction, the real I-walker
        /// maps the page, and the instruction must RESTART and complete - not
        /// leave a half-decoded operand behind. In the boot this is where a data
        /// access at logical address 0 appeared out of nowhere.
        /// </summary>
        [Test]
        public void Straddle_InstructionCrossesPageBoundary_SecondPageFaultsThenMaps()
        {
            byte[] program = { 0x0D, 0xC4, 0x00, 0x00, 0x2F, 0xF8, 0x00 };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7FE, mapSecondPage: false);
            mem.Write(0x2FF8, 4, 0x5A5A1234);
            // The walker will map logical page 4 when it faults: give the index
            // entry a value it can find only by walking (the test's point is
            // that the RESTART works, so the mapping is staged the same way the
            // walker would leave it).
            mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
            for (uint i = 2; i < program.Length; i++)
            {
                mem.Bytes[SecondPhys + (0x7FE + i - 2048)] = program[i];
            }

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x5A5A1234u),
                "W2 must hold the loaded word after the mid-instruction walk and restart");
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.GreaterThan(0), "the second page really did miss");
        }

        /// <summary>
        /// CALL of a routine whose entry instruction lies across two pages, the second not yet looked up. The entry instruction tests a condition
        /// that CALL saved (002401B, 002433B) and stops the machine for ever when it is false, and the search for a program page saves a false one
        /// (012212B). The miss starts the CALL again, so the condition is saved once more and the routine is entered.
        /// </summary>
        /// <param name="at">
        /// Where the entry instruction begins in the first page; 0x800 is the first byte of the second page.
        /// </param>
        /// <param name="entry">
        /// The entry instruction: ENTS, ENTF or ENTM.
        /// </param>
        [Test]
        public void Straddle_EntryOfARoutine([Values(0x7FD, 0x7FE, 0x7FF, 0x800)] int at, [Values(0xB8, 0xDD, 0xDF)] int entry)
        {
            const int Start = 0x600;
            const int CallSavesEntry = 0x4E6;       // 002346B
            byte[] code = entry switch
            {
                0xB8 => [0xB8, 0xCE, 0x01, 0x00],
                0xDD => [0xDD, 0x00, 0x00, 0x60, 0x00],
                _ => [0xDF, 0x00, 0x00, 0x60, 0x00, 0xCE, 0x01, 0x00, 0xCE, 0x10, 0x00],
            };
            uint target = ProgramLa + (uint)at;
            byte[] program = new byte[0x240];
            new byte[] { 0xC3, 0x00, 0x00, (byte)(target >> 8), (byte)target, 0xCD, 0x00 }.CopyTo(program, 0);      // CALL, no arguments
            code.CopyTo(program, at - Start);
            new byte[] { 0x0C, 0x07, 0x00 }.CopyTo(program, at - Start + code.Length);                              // W1 := 7, then an illegal code
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem, Start, mapSecondPage: true);
            mem.Write(CtxBase + 8, 4, 0x5000);              // B
            mem.Write(CtxBase + (4 * 19), 4, 0x7000);       // TOS
            mem.Write(0x5008, 4, 0x5100);                   // the next frame of ENTS
            RunToIdle(cpu);
            Assert.That(cpu.ExecCount[CallSavesEntry], Is.EqualTo(2), "the miss starts the CALL again");
            Assert.That((cpu.Regs.X[0], cpu.Regs.B), Is.EqualTo((7u, entry == 0xB8 ? 0x5100u : 0x6000u)));
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "the illegal code after the entry");
        }

        /// <summary>
        /// A conditional jump whose displacement is on the next page. The prefetch reads the displacement
        /// when the microword gives PRF,CEOPT or PRF,CEOPF, so the page miss comes after the instruction
        /// has begun. The page is looked up, the jump starts again at its own address, and the
        /// jump is taken once: W1 gets 2 and 5 but not the 30 that is jumped over.
        /// </summary>
        [TestCase(false, 0x7FDu)]
        [TestCase(true, 0x7FDu)]
        [TestCase(true, 0x7FCu)]
        public void Straddle_JumpDisplacementOnTheNextPage(bool halfword, uint offset)
        {
            // IF -K GO; K is 0.
            byte[] program = halfword
                ? [0x54, 0x02, 0xD3, 0x00, 0x06, 0x54, 0x1E, 0x03, 0x54, 0x05, 0x00]
                : [0x54, 0x02, 0xD2, 0x05, 0x54, 0x1E, 0x03, 0x54, 0x05, 0x00];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out _, programOffset: offset, mapSecondPage: true);

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u + 7), "W1");
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.EqualTo(2), "one miss for each page");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN: the 00 at the end");
            Assert.That(cpu.Prefetch.Board.JumpsTaken, Is.GreaterThan(0), "jumps on the prefetch board");
        }

        /// <summary>
        /// IF -ST GO with the bit number through a descriptor and the displacement on the next page. The jump starts again,
        /// and the index register is stepped once.
        /// </summary>
        [Test]
        public void Straddle_DescriptorAndDisplacementOnTheNextPage()
        {
            // IF -ST GO DESC(2F00H)(R3); the element says bit 8, K, which is 0.
            byte[] program = [0xFD, 0x65, 0xF2, 0xC4, 0x00, 0x00, 0x2F, 0x00, 0x0C, 0x54, 0x1E, 0x03, 0x54, 0x05, 0x00];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out _, out ArrayMicroMemory mem, programOffset: 0x7F8, mapSecondPage: true);
            mem.Write(0x2F00, 4, 2);                   // with one element K would be set: it is the last
            mem.Write(0x2F04, 4, 0x2F10);
            mem.Write(0x2F10, 1, 8);

            RunToIdle(cpu);

            Assert.That((cpu.Regs.X[0], cpu.Regs.X[2]), Is.EqualTo((0x11111111u + 5, 1u)), "W1 and the index");
            Assert.That(cpu.Prefetch.Board.JumpsTaken, Is.EqualTo(1));
        }

        /// <summary>
        /// A loop whose displacement is on the next page. The microprogram stores the index in the word after the one
        /// that takes the displacement, so the page miss must stop that word: W1 is stepped once, gets 5 added and not
        /// the 30 that is jumped over.
        /// </summary>
        [TestCase(false, 0x7FCu)]
        [TestCase(true, 0x7FCu)]
        [TestCase(true, 0x7FBu)]
        public void Straddle_LoopDisplacementOnTheNextPage(bool halfword, uint offset)
        {
            // W LOOPD W1,W2; W2 is 0.
            byte[] program = halfword
                ? [0xFD, 0x2A, 0xD0, 0xD1, 0x00, 0x09, 0x54, 0x1E, 0x03, 0x54, 0x05, 0x00]
                : [0xFD, 0x25, 0xD0, 0xD1, 0x08, 0x54, 0x1E, 0x03, 0x54, 0x05, 0x00];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out _, programOffset: offset, mapSecondPage: true);

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u - 1 + 5), "W1");
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.EqualTo(2), "one miss for each page");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "TRAPN: the 00 at the end");
            Assert.That(cpu.Prefetch.Board.JumpsTaken, Is.GreaterThan(0), "jumps on the prefetch board");
        }

        /// <summary>
        /// THE BOOT'S CASE: a straddling instruction whose second page cannot
        /// be mapped by the walker at all (zero index entry), so the decode is
        /// abandoned PART-WAY THROUGH and the fault has to go out to SINTRAN as
        /// a page-fault report. The instruction never runs, and the point of
        /// this test is that it must not do anything else either - in the boot
        /// a data access at logical address 0 appeared right after this fault,
        /// which SINTRAN reported as PROTECT VIOLATION / "accessing non existing
        /// logical segment, capability is 0" and which no operand of that
        /// instruction could explain.
        /// </summary>
        [Test]
        public void Straddle_SecondPageUnmappable_ReportsCleanlyWithNoStrayDataAccess()
        {
            byte[] program = { 0x0D, 0xC4, 0x00, 0x00, 0x2F, 0xF8, 0x00 };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7FE, mapSecondPage: false);
            mem.Write(0x2FF8, 4, 0x5A5A1234);

            RunToIdle(cpu);

            // The fault that matters is the INSTRUCTION-side one on the second
            // page (logical 0x2000). Nothing may have gone out on the data side
            // at address 0 - that is the boot's symptom.
            bool strayDataAccessAtZero = false;
            bool instructionFaultOnSecondPage = false;
            for (int i = 0; i < cpu.FaultTrail.Count; i++)
            {
                string f = cpu.FaultTrail[i];
                if (f.StartsWith("DMM", StringComparison.Ordinal) && f.Contains("LADDR=0x00000000"))
                {
                    strayDataAccessAtZero = true;
                }
                if (f.StartsWith("IMM", StringComparison.Ordinal) && f.Contains("LADDR=0x00002000"))
                {
                    instructionFaultOnSecondPage = true;
                }
            }
            Assert.That(instructionFaultOnSecondPage, Is.True,
                $"the decode must fault on the SECOND page. Trail:\n  {string.Join("\n  ", cpu.FaultTrail)}");
            Assert.That(strayDataAccessAtZero, Is.False,
                $"an abandoned decode must not issue a data access at logical address 0. Trail:\n  {string.Join("\n  ", cpu.FaultTrail)}");
        }

        /// <summary>
        /// THE BOOT'S EXACT PAIRING. The straddling instruction is not the one
        /// that matters - what matters is that the instruction BEFORE it ends
        /// on a word that carries both an ORB and a PRF,EOP (every load does:
        /// 000002B is <c>ALU,BDIR ORB ORD ORT JMPMAP PRF,EOP</c>). That single
        /// word reads its own operand AND decodes the next instruction, so when
        /// the decode faults part-way across the page boundary the word has to
        /// be re-run - and it must re-run against ITS OWN operand, not against
        /// whatever the abandoned decode left behind.
        /// <para>In the boot both faults were recorded at CS 2B for the same
        /// P: first <c>IMM LADDR=0x08001800</c> (the decode crossing the page)
        /// and then <c>DMM LADDR=0x00000000</c> - a data read at address zero
        /// that no operand of either instruction can account for.</para>
        /// </summary>
        [Test]
        public void Straddle_AfterAnOrbEopWord_NoStrayDataAccessAtZero()
        {
            // Two loads back to back: the first ends exactly at 0x1FFE, the
            // second starts there and runs across the boundary into page 4.
            byte[] program =
            {
                0x0D, 0xC4, 0x00, 0x00, 0x2F, 0xF8,     // W2 := <abs 0x2FF8>   (0x1FF8-0x1FFD)
                0x0C, 0xC4, 0x00, 0x00, 0x2F, 0xFC,     // W1 := <abs 0x2FFC>   (0x1FFE-0x2003, STRADDLES)
                0x00,                                   // terminator
            };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7F8, mapSecondPage: false);
            mem.Write(0x2FF8, 4, 0x5A5A1234);
            mem.Write(0x2FFC, 4, 0xA5A5DCBA);

            RunToIdle(cpu);

            bool strayDataAccessAtZero = false;
            for (int i = 0; i < cpu.FaultTrail.Count; i++)
            {
                string f = cpu.FaultTrail[i];
                if (f.StartsWith("DMM", StringComparison.Ordinal) && f.Contains("LADDR=0x00000000"))
                {
                    strayDataAccessAtZero = true;
                }
            }
            Assert.That(strayDataAccessAtZero, Is.False,
                $"a load word whose PRF,EOP decode faulted must not re-run its ORB against the abandoned "
                + $"decode's operand. Trail:\n  {string.Join("\n  ", cpu.FaultTrail)}");
            Assert.That(cpu.Regs.X[1], Is.EqualTo(0x5A5A1234u),
                "the FIRST load must still have delivered its own operand");
        }

        /// <summary>
        /// THE BOOT'S BUG, reproduced: a straddling instruction whose second
        /// page is unmappable, with the DATA SIDE PAGED TOO.
        /// <para>That last detail is the whole reason the three tests above pass
        /// and this one used to fail. When the decode faults part-way through
        /// the instruction, <c>ReadInstr</c> delivers 0 for the bytes it could
        /// not read, so an ABSOLUTE operand's address part decodes as
        /// 0x00000000. With the data side physical, probing that address is a
        /// harmless read of physical byte 0 and nothing is raised. With the data
        /// side PAGED - which is how a real user process runs - the probe
        /// translates, misses, and raises a second, entirely fictitious
        /// DATA-side fault at logical address 0 on top of the genuine
        /// instruction-side one. SINTRAN then sees a data protect violation
        /// ("accessing non existing logical segment, capability is 0") where it
        /// should have seen a program page fault it knows how to service, and
        /// stops the swapper.</para>
        /// <para>MEASURED in the boot at PSEG 0x17FE on
        /// <c>78 c4 08 02 3f 28</c>; the fix is in PrefetchBoard.OperandSpecifier
        /// - a faulted decode resolves no effective address at all.</para>
        /// </summary>
        [Test]
        public void Straddle_SecondPageUnmappable_DataSidePaged_RaisesNoFictitiousFaultAtZero()
        {
            const uint DataPsn = 4;
            const uint DataIndexPage = 5;
            const uint DataLaPage = 4;
            const uint DataPhysPage = 6;

            // At logical 0x1FFE: `W2 := <absolute 0x2020>` - two bytes on page
            // 3, the four address-part bytes on the unmappable page 4.
            byte[] program = { 0x0D, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x00 };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7FE, mapSecondPage: false);

            // Page the DATA side as well, so a probe of logical 0 has to
            // translate instead of hitting physical memory unchecked.
            mem.Write(CtxBase + 4 * 18, 4,
                (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | DataPsn);
            mem.Write(DataIndexPage * 2048 + DataLaPage * 2, 2, DataPhysPage);

            RunToIdle(cpu);

            bool fictitiousFaultAtZero = false;
            for (int i = 0; i < cpu.FaultTrail.Count; i++)
            {
                string f = cpu.FaultTrail[i];
                if (f.StartsWith("DMM", StringComparison.Ordinal) && f.Contains("LADDR=0x00000000"))
                {
                    fictitiousFaultAtZero = true;
                }
            }
            Assert.That(fictitiousFaultAtZero, Is.False,
                "a decode that faulted mid-instruction must not resolve an operand address from the "
                + $"zeros ReadInstr returns, and must not probe it. Trail:\n  {string.Join("\n  ", cpu.FaultTrail)}");
        }

        /// <summary>
        /// The INSTRUCTION-side page fault: the program page is NOT mapped
        /// (zero index entry), so the I-walker faults out through its +100B
        /// subtype arms (012406-012412) and the trap writer answers the carved
        /// 46B record with the PROGRAM-side flag - composed status halfword =
        /// TRAPINF (bits 2 and 6, active low, at rest) &lt;&lt; 8 | subtype 102B (zero
        /// last-level index entry + the 100B instruction-side flag; the carve's
        /// "bit 6 = program side").
        /// </summary>
        [Test]
        public void Real3Start_InstructionPageFault_Answers46BWithProgramFlag()
        {
            byte[] program = { 0x54, 0x02, 0x00 };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: false,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "N5STA = 3 - answered in place");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "TRAPN = 46B PAGE FAULT");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramLa),
                "restart P = the never-fetched instruction");
            Assert.That(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13], Is.EqualTo(ProgramLa),
                "P = same - nothing executed");

            // The carved 46B fault parameters, instruction-side flavor.
            Assert.That(((uint)m[MsgBase + 15] << 16) | m[MsgBase + 16], Is.EqualTo(ProgramLa),
                "fault LA (hw 17-20) = the unmapped LOGICAL fetch address (ILADDR)");
            Assert.That(m[MsgBase + 17], Is.EqualTo((ushort)ProgPsn),
                "physical segment (hw 21) = the PROGRAM capability's PSN (cap & 7777B, I-scratch slot 5)");
            Assert.That(m[MsgBase + 18], Is.EqualTo((ushort)0x4442),
                "composed status (hw 22) = TRAPINF 104B (trace counts, no outside request) << 8 | subtype 102B "
                + "(100B = instruction side + 2 = zero last-level index entry)");

            Assert.That(cpu.Regs.Imm.LAddr, Is.EqualTo(ProgramLa), "ILADDR latched the fetch LA");
            Assert.That(cpu.ExecCount[0x148A], Is.GreaterThan(0), "the real I-walker ran");
            Assert.That(cpu.Regs.X[0], Is.EqualTo(0x11111111u), "W1 untouched");
            Assert.That(cpu.Regs.S2, Is.Zero, "S2 clean at IDLE");
        }

        /// <summary>
        /// The prefetch meets the missing page after PRF,START, but status register 2 gets the fault with the next PRF,PCONT or
        /// PRF,EOP, and the word after that is trapped (5109 sheets 4 and 5). So 011400B still sees nothing.
        /// </summary>
        [Test]
        public void MissingProgramPage_IsLatchedByTheNextStepOfThePrefetch()
        {
            const uint InstructionFailure = 1u << 8;
            CpuND500UC cpu = ActivatedStart([0x54, 0x02, 0x00], mapProgramPage: true, out _, out _);
            int ticks = 0;
            while (cpu.ExecCount[0x1300] == 0 && ticks++ < 5000)
            {
                cpu.Tick();
            }

            Assert.That((cpu.State.Mpc, cpu.Regs.S2 & InstructionFailure), Is.EqualTo((0x1301, 0u)), "after 011400B, PRF,START");
            cpu.Tick();
            Assert.That(cpu.Regs.S2 & InstructionFailure, Is.EqualTo(InstructionFailure), "after 011401B, PRF,PCONT");
            cpu.Tick();
            Assert.That(cpu.ExecCount[0x197], Is.EqualTo(1), "000627B, the trap entry");
        }

        /// <summary>
        /// A fault of the prefetch stays until D,TRAPCLR (IFLT, 5109 sheet 5: gate 17D keeps a new address from clearing it). So it traps after
        /// the PRF,PCONT in 002351B, although 002350B has a PRF,CLEAR, and 002353B does not make an instruction sequence error of it.
        /// </summary>
        [Test]
        public void PrefetchClear_KeepsTheFault()
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore()) { Memory = new ArrayMicroMemory(1024) };
            cpu.Regs.TrapOnOff = 1;
            cpu.Regs.ProgramPageMissing = true;
            cpu.State.Mpc = 0x4E8;                          // 002350B
            cpu.Tick();
            cpu.Tick();
            Assert.That((S2TrapStatus)cpu.Regs.S2, Is.EqualTo(S2TrapStatus.InstructionFailure));
            cpu.Tick();
            Assert.That((cpu.ExecCount[0x197], cpu.ExecCount[0x4EB]), Is.EqualTo((1L, 0L)), "the trap entry, and not 002353B");
        }

        /// <summary>
        /// A loop jumps to a page that is not in memory, and its index is on a page that may only be read. Both are put right, one after the
        /// other, and the index is counted once: the refused store starts the loop again, the missing page the instruction it jumps to.
        /// </summary>
        /// <param name="program">The loop, at the end of a page; the index is at 2020H.</param>
        /// <param name="index">The index before.</param>
        /// <param name="next">The index after.</param>
        [TestCase(new byte[] { 0xBF, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x1F, 0x10 }, 5u, 6u, Description = "W LOOPI")]
        [TestCase(new byte[] { 0xFD, 0x1D, 0xC4, 0x00, 0x00, 0x20, 0x20, 0x1F, 0x10 }, 0x40400000u, 0x40800000u,
            Description = "D LOOPI, 1.0 to 2.0: stored in two words, the first before PRF,WFIN")]
        public void LoopToAMissingPage_WithAReadOnlyIndex_CountsOnce(byte[] program, uint index, uint next)
        {
            const uint DataPsn = 4;
            const uint DataIndexPage = 5;
            const uint DataPhys = 9 * 2048;
            const uint Loop = ProgramLa + 0x7F7;
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x7F7, mapSecondPage: false);
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);
            mem.Write(DitPage * 2048 + 64, 2, DataPsn);     // no permission to write
            mem.Write(DataIndexPage * 2048 + 4 * 2, 2, 9);
            mem.Write(DataPhys + 0x20, 4, index);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x24), "44B, protect violation");
            Assert.That((((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], mem.Read(DataPhys + 0x20, 4)), Is.EqualTo((Loop, index)));

            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | DataPsn);
            for (int i = 0; i < cpu.Regs.Dmm.Tsb.Length; i++)
            {
                cpu.Regs.Dmm.Tsb[i].Valid = false;          // the operating system clears it when it changes a capability
            }

            Again(cpu, nd3022);
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
            Assert.That((((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], mem.Read(DataPhys + 0x20, 4)), Is.EqualTo((Loop + 0x10, next)));

            mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
            Again(cpu, nd3022);
            Assert.That((m[MsgBase + 14], cpu.Regs.P, mem.Read(DataPhys + 0x20, 4)), Is.EqualTo(((ushort)0x21, Loop + 0x10, next)), "41B, the 00 there");
        }

        private static void Again(CpuND500UC cpu, Nd3022Model nd3022)
        {
            nd3022.Nd100Memory[MsgBase + 2] = 1;
            nd3022.Nd100Memory[MsgBase + 6] = 0x15;         // 25B, continue
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            RunToIdle(cpu);
        }

        /// <summary>
        /// The trap handler is on a page that is not looked up yet, or not in memory. The process starts again at the instruction that trapped,
        /// so that it traps again: 011370B sets AM#37 to -1, with which ENTT does not start. So P may not be the handler, and 011627B, which
        /// asks if the handler begins with an ENTER, must go on to 011630B although the instruction could not be fetched.
        /// </summary>
        /// <param name="inMemory">The page is in memory.</param>
        [TestCase(true)]
        [TestCase(false)]
        public void TrapHandlerOnAMissingPage(bool inMemory)
        {
            const uint Tha = 0x2C00;
            const uint EnableWord = CtxBase + 0x78;         // the traps from 40B and up
            CpuND500UC cpu = ActivatedStart([0x0D, 0x05, 0x00], mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0, mapSecondPage: inMemory);
            mem.Write(CtxBase + 88, 4, Tha);
            mem.Write(EnableWord, 4, 2);                    // 41B, illegal instruction
            mem.Write(Tha + 4 * 0x21, 4, ProgramLa + 0x800);

            // ENTT 16,32 ; W4 := 0 ; W4 =: the enable word ; RETT
            byte[] handler = [0xBC, 0x10, 0x20, 0x0F, 0x00, 0x23, 0xC4, 0x00, 0x00, (byte)(EnableWord >> 8), (byte)(EnableWord & 0xFF), 0x83];
            handler.CopyTo(mem.Bytes, (int)SecondPhys);

            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            if (!inMemory)
            {
                Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
                Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramLa + 2), "P to start again at");
                Assert.That(cpu.ExecCount[0x13DF], Is.Zero, "no RETT yet");
                mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
                m[MsgBase + 2] = 1;
                m[MsgBase + 6] = 0x15;                      // 25B, continue
                nd3022.Activate(MsgBase);
                cpu.Regs.S2 = 1u << 5;
                RunToIdle(cpu);
            }

            Assert.That(cpu.ExecCount[0x13DF], Is.EqualTo(1), "011737B, RETT: the handler has run once");
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B: the instruction again, with the trap switched off by the handler");
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramLa + 2));
        }

        /// <summary>
        /// The next instruction is on a page that does not exist. PRF,EOP has moved P to it: the microprogram answers with P (012207B and
        /// on), and saved P is the instruction that ended, which it uses when the whole segment is missing (012417B).
        /// </summary>
        [Test]
        public void NextInstructionOnAMissingPage_PIsThatInstruction()
        {
            CpuND500UC cpu = ActivatedStart([0x0C, 0x05, 0x00], mapProgramPage: true, out Nd3022Model nd3022, out _,
                programOffset: 0x7FE, mapSecondPage: false);
            (uint P, uint Saved) atTheTrap = default;
            for (int i = 0; i < 20000 && nd3022.Nd100Memory[MsgBase + 2] != 3; i++)
            {
                long traps = cpu.ExecCount[0x197];
                cpu.Tick();
                if (cpu.ExecCount[0x197] != traps)
                {
                    atTheTrap = (cpu.Regs.P, cpu.Regs.Sp);
                }
            }

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramLa + 0x800));
            Assert.That(atTheTrap, Is.EqualTo((ProgramLa + 0x800, ProgramLa + 0x7FE)));
            Assert.That(cpu.Regs.X[0], Is.EqualTo(5u));
        }

        /// <summary>
        /// The instruction begins on one page and goes on in the next, which is not in memory. P is the instruction, wherever the page border lies in it, and it
        /// is run again from its first byte when the page is there.
        /// </summary>
        /// <param name="onFirstPage">
        /// The number of bytes on the first page.
        /// </param>
        /// <param name="program">
        /// The instruction. It copies 5 to the word at B + 28.
        /// </param>
        [TestCase(1u, new byte[] { 0x1A, 0x05, 0x47 })]                                     // W MOVE $5,b.28, before the first operand
        [TestCase(2u, new byte[] { 0x1A, 0x05, 0x47 })]                                     // before the second operand
        [TestCase(3u, new byte[] { 0x1A, 0x05, 0xC4, 0x00, 0x00, 0x2E, 0x1C })]             // in the address of the second operand
        [TestCase(2u, new byte[] { 0x1A, 0xCE, 0x00, 0x05, 0x47 })]                         // in the first operand, a halfword
        [TestCase(4u, new byte[] { 0x1A, 0xCE, 0x00, 0x05, 0x47 })]
        public void InstructionThatGoesOnOnAMissingPage_IsRunFromItsFirstByte(uint onFirstPage, byte[] program)
        {
            uint offset = 0x800 - onFirstPage;
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: offset, mapSecondPage: false);
            mem.Write(CtxBase + 8, 4, 0x2E00);                  // B

            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
            Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramLa + offset), "P to start again at");
            mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = 0x15;                              // 25B, continue
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            RunToIdle(cpu);
            Assert.That(mem.Read(0x2E1C, 4), Is.EqualTo(5u));
            Assert.That(cpu.Regs.P, Is.EqualTo(ProgramLa + offset + (uint)program.Length), "the 00 after it");
        }

        /// <summary>
        /// A return to a page that is not looked up yet, and to one that is not in memory: SINTRAN brings it in and the process goes
        /// on. RET has changed B and L when the page is missed, so it must not be run again: P is the place it returns to.
        /// </summary>
        [TestCase(true, false)]
        [TestCase(false, false)]
        [TestCase(false, true)]
        public void ReturnToAMissingPage_IsRunOnce(bool inMemory, bool anotherProcessBetween)
        {
            byte[] program = [0x80, 0x00];                  // RET = 80H
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x100, mapSecondPage: inMemory);
            mem.Bytes[SecondPhys] = 0x0C;                       // W1 := 7
            mem.Bytes[SecondPhys + 1] = 0x07;
            mem.Bytes[SecondPhys + 2] = 0x00;
            mem.Write(CtxBase + 8, 4, 0x2E00);                  // B
            mem.Write(0x2E00, 4, 0x2E40);                       // the B before
            mem.Write(0x2E04, 4, ProgramLa + 0x800);            // the place to return to
            mem.Write(0x2E40, 4, 0x2E80);                       // where a second RET would go
            mem.Write(0x2E44, 4, ProgramLa + 0x101);

            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            if (!inMemory)
            {
                Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x26), "46B, page fault");
                Assert.That(((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11], Is.EqualTo(ProgramLa + 0x800), "P to start again at");
                mem.Write(IndexPage * 2048 + (ProgLaPage + 1) * 2, 2, SecondPhysPage);
                if (anotherProcessBetween)
                {
                    const uint OtherContext = CtxBase + 0x100;
                    mem.Write(OtherContext, 4, 0x600);          // P, not paged
                    mem.Write(OtherContext + 4 * 18, 4, Ps + 1);
                    mem.Bytes[0x600] = 0x0C;                    // W1 := 9
                    mem.Bytes[0x601] = 0x09;
                    mem.Bytes[0x602] = 0x00;
                    m[MsgBase + 2] = 1;
                    m[MsgBase + 4] = X5Cpu + 1;
                    m[MsgBase + 6] = 0x13;                      // 23B, start
                    nd3022.Activate(MsgBase);
                    cpu.Regs.S2 = 1u << 5;
                    RunToIdle(cpu);
                    Assert.That(cpu.Regs.X[0], Is.EqualTo(9u), "the other process ran");
                    m[MsgBase + 4] = X5Cpu;
                }

                m[MsgBase + 2] = 1;
                m[MsgBase + 6] = 0x15;                          // 25B, continue
                nd3022.Activate(MsgBase);
                cpu.Regs.S2 = 1u << 5;
                RunToIdle(cpu);
            }

            Assert.That((cpu.Regs.X[0], cpu.Regs.B, cpu.Regs.P), Is.EqualTo((7u, 0x2E40u, ProgramLa + 0x802)));
            Assert.That(m[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B, the 00 at the end");
        }

        private const int HashedBecauseNotInACall = 0x14CE;     // 012316B: FAS2 off, so the entry goes to the hashed part
        private const int WrittenInSequentialPart = 0x14D0;     // 012320B: D,ITSB with FAS2A on

        /// <summary>
        /// The pages that get the same place in the hashed part of the instruction translation buffer as <paramref name="page"/>, that page first.
        /// </summary>
        /// <param name="page">
        /// A logical page.
        /// </param>
        /// <returns>
        /// The pages, all below 1024, so that one index page holds them.
        /// </returns>
        private static List<uint> PagesOnTheSamePlace(uint page)
        {
            MmsChannel probe = new MmsChannel(true);
            probe.Con1Write(0xF8);                              // 370B, as 000644B at the start
            probe.Procc = MmsChannel.ProccPon | MmsChannel.ProccFas2;
            probe.Translate(page * 2048, false, false, out _);
            int place = probe.PresentedIndex;
            List<uint> pages = [page];
            for (uint other = 1; other < 1024; other++)
            {
                probe.Con1Write(0xF8);
                probe.Translate(other * 2048, false, false, out _);
                if (other != page && probe.PresentedIndex == place)
                {
                    pages.Add(other);
                }
            }
            return pages;
        }

        /// <summary>
        /// A return to a page with the same place in the hashed part as the page of the RET. The RET is over, so its page is not needed any more:
        /// the new entry takes its place and the sequential part stays empty.
        /// </summary>
        /// <remarks>
        /// 012302B tests FAS2A, 012312B the sign of AM#37, which is -1 when no call is going on. 012316B switches FAS2 off, which clears FAS2A, so
        /// that 012304B writes the hashed place.
        /// </remarks>
        [Test]
        public void ReturnToAPageOnTheSamePlace_TakesThePlace()
        {
            List<uint> pages = PagesOnTheSamePlace(ProgLaPage);
            uint target = pages[1] * 2048;
            CpuND500UC cpu = ActivatedStart([0x80, 0x00], mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem,
                programOffset: 0x100, mapSecondPage: false);
            mem.Write(CtxBase + 4 * 18, 4, ((MmsChannel.ProccPon | MmsChannel.ProccFas2) << 24) | Ps);
            mem.Write(IndexPage * 2048 + pages[1] * 2, 2, SecondPhysPage);
            mem.Bytes[SecondPhys] = 0x0C;                       // W1 := 7
            mem.Bytes[SecondPhys + 1] = 0x07;
            mem.Write(CtxBase + 8, 4, 0x2E00);                  // B
            mem.Write(0x2E00, 4, 0x2E40);                       // the B before
            mem.Write(0x2E04, 4, target);                       // the place to return to

            RunToIdle(cpu);

            Assert.That((cpu.Regs.X[0], cpu.Regs.B, cpu.Regs.P), Is.EqualTo((7u, 0x2E40u, target + 2)));
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B, the 00 at the end");
            Assert.That((cpu.Regs.Imm.TsbMisses, cpu.ExecCount[HashedBecauseNotInACall], cpu.ExecCount[WrittenInSequentialPart], cpu.Regs.Imm.Stsb),
                Is.EqualTo((2L, 1L, 0L, 0u)));
        }

        /// <summary>
        /// A call of a routine on a page with the same place as the page of the CALL. ENTS goes back to the CALL for the arguments, so both pages
        /// are needed for one instruction: the second entry goes to the sequential part, and no page is looked up twice.
        /// </summary>
        /// <remarks>
        /// 002346B makes AM#37 zero, so 012312B goes on to 012314B, which tests bit 3 of the count kept in place 6 of the channel's own registers.
        /// 012320B writes the entry, 012321B adds one to the count and 012324B makes it the top of the sequential part.
        /// </remarks>
        [Test]
        public void CallToAPageOnTheSamePlace_KeepsBoth()
        {
            List<uint> pages = PagesOnTheSamePlace(ProgLaPage);
            uint target = pages[1] * 2048;
            // CALL target with one argument, the word at 2C00H; W2 := 5.
            byte[] program = [0xC3, (byte)(target >> 24), (byte)(target >> 16), (byte)(target >> 8), (byte)target, 0x01,
                0xC4, 0x00, 0x00, 0x2C, 0x00, 0x0D, 0x05, 0x00];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(CtxBase + 4 * 18, 4, ((MmsChannel.ProccPon | MmsChannel.ProccFas2) << 24) | Ps);
            mem.Write(IndexPage * 2048 + pages[1] * 2, 2, SecondPhysPage);
            byte[] routine = [0xB8, 0x18, 0x0C, 0x07, 0x80];    // ENTS 24; W1 := 7; RET
            routine.CopyTo(mem.Bytes, (int)SecondPhys);
            mem.Write(CtxBase + 8, 4, 0x2E00);                  // B
            mem.Write(CtxBase + 4 * 19, 4, 0x3000);             // the top of the stack
            mem.Write(0x2E08, 4, 0x2E40);                       // the next frame

            RunToIdle(cpu);

            Assert.That((cpu.Regs.X[0], cpu.Regs.X[1], cpu.Regs.B, cpu.Regs.P), Is.EqualTo((7u, 5u, 0x2E00u, ProgramLa + 13)));
            Assert.That((mem.Read(0x2E44, 4), mem.Read(0x2E50, 4), mem.Read(0x2E54, 4)), Is.EqualTo((ProgramLa + 11, 1u, 0x2C00u)),
                "the place to return to, the number of arguments, the address of the argument");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B, the 00 at the end");
            Assert.That((cpu.Regs.Imm.TsbMisses, cpu.ExecCount[HashedBecauseNotInACall], cpu.ExecCount[WrittenInSequentialPart], cpu.Regs.Imm.Stsb),
                Is.EqualTo((2L, 0L, 1L, 1u)));
        }

        /// <summary>
        /// Routines on twelve pages with three places between them, each calling the next. The first three entries go to the hashed part, the next
        /// eight to the sequential part. Then bit 3 of the count is on (012314B), so the ninth goes to the hashed part and the sequential part is emptied
        /// (012305B, 012306B).
        /// </summary>
        /// <remarks>
        /// After the look-up the process goes back to the CALL (AM#36, 011075B, 011076B). The entry of its page went away with the sequential part, so that page is
        /// looked up again. No call is going on then, so it goes to the hashed part.
        /// </remarks>
        [Test]
        public void TheSequentialPartOfTheInstructionSide_HoldsEight()
        {
            List<uint>[] places = [PagesOnTheSamePlace(ProgLaPage), PagesOnTheSamePlace(ProgLaPage + 1), PagesOnTheSamePlace(ProgLaPage + 2)];
            CpuND500UC cpu = ActivatedStart([0x00], mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            const int Routines = 12;
            uint last = 0;
            for (int i = Routines - 1; i >= 0; i--)
            {
                // All the pages are one page of memory, each routine at its own place in it.
                uint page = places[i % 3][i / 3];
                uint offset = (uint)i * 0x20;
                mem.Write(IndexPage * 2048 + page * 2, 2, ProgPhysPage);
                byte[] code = i == Routines - 1
                    ? [0xB8, 0x18, 0x0C, 0x07, 0x00]            // ENTS 24; W1 := 7
                    : [0xB8, 0x18, 0xC3, (byte)(last >> 24), (byte)(last >> 16), (byte)(last >> 8), (byte)last, 0x00];      // ENTS 24; CALL the next
                code.CopyTo(mem.Bytes, (int)(ProgramPhys + offset));
                last = page * 2048 + offset;
            }
            mem.Write(CtxBase, 4, ProgramLa + 2);               // P: the CALL of the first routine
            mem.Write(CtxBase + 4 * 18, 4, ((MmsChannel.ProccPon | MmsChannel.ProccFas2) << 24) | Ps);
            mem.Write(CtxBase + 8, 4, 0x2C00);                  // B
            mem.Write(CtxBase + 4 * 19, 4, 0x3000);             // the top of the stack
            mem.Write(0x2C08, 4, 0x2C40);                       // the next frame

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(7u));
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B, the 00 at the end");
            Assert.That((cpu.Regs.Imm.TsbMisses, cpu.ExecCount[WrittenInSequentialPart], cpu.ExecCount[HashedBecauseNotInACall], cpu.Regs.Imm.Stsb),
                Is.EqualTo((13L, 8L, 2L, 0u)), "twelve pages, and that of the last CALL once more");
        }

        /// <summary>
        /// A return to an instruction whose operand is on a data page that is not looked up yet. PRF,START begins with that
        /// instruction, but it is not taken before the PRF,EOP in the next word (002546B, 002221B). RET has changed B and L by then,
        /// so the miss of the operand may not stop that word: P must be the instruction that has the operand.
        /// </summary>
        [Test]
        public void ReturnToAnInstructionWithAMissingDataPage_IsRunOnce()
        {
            const uint DataPsn = 4;
            const uint DataIndexPage = 5;
            // RET; the place it returns to: W1 := the word at 2820H, on logical data page 5.
            byte[] program = [0x80, 0x00, 0x0C, 0xC4, 0x00, 0x00, 0x28, 0x20, 0x00];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true, out Nd3022Model nd3022, out ArrayMicroMemory mem);
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | DataPsn);
            mem.Write(DataIndexPage * 2048 + 4 * 2, 2, 6);      // logical page 4, the stack
            mem.Write(DataIndexPage * 2048 + 5 * 2, 2, 9);      // logical page 5, the operand
            mem.Write(9 * 2048 + 0x20, 4, 0xFEED5EEDu);
            mem.Write(CtxBase + 8, 4, 0x2100);                  // B
            mem.Write(6 * 2048 + 0x100, 4, 0x2140);             // the B before
            mem.Write(6 * 2048 + 0x104, 4, ProgramLa + 2);      // the place to return to
            mem.Write(6 * 2048 + 0x140, 4, 0x2180);             // where a second RET would go
            mem.Write(6 * 2048 + 0x144, 4, ProgramLa + 1);

            RunToIdle(cpu);

            Assert.That((cpu.Regs.X[0], cpu.Regs.B, cpu.Regs.P), Is.EqualTo((0xFEED5EEDu, 0x2140u, ProgramLa + 8)));
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(2), "the stack and the operand");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "41B, the 00 at the end");
        }

        /// <summary>
        /// BOTH sides paged at once: instruction fetches through the IMM,
        /// data operands through the DMM - two independent walks (program
        /// capability at DIT+0, data capability at DIT+100B), then the load
        /// completes from the data side's physical page.
        /// </summary>
        [Test]
        public void Real3Start_BothSidesPaged_TwoIndependentWalks()
        {
            // Data segment 0: logical page 4 -> physical page 6 through its own
            // physical segment 4 and index page (reuse page 1: entries live at
            // different slots - program page 3 at +6, data page 4 at +8...
            // distinct PSNs share the index page only if their PST entries
            // point at DIFFERENT pages; give data its own index page 5).
            const uint DataPsn = 4;
            const uint DataIndexPage = 5;           // 0x2800
            const uint DataLaPage = 4;
            const uint DataPhysPage = 6;
            uint loadPhys = DataPhysPage * 2048 + 0x20;         // physical 0x3020 of logical 0x2020

            byte[] program =
            {
                0x0C, 0xC4, 0x00, 0x00, 0x20, 0x20,             // W1 := absolute 0x2020
                0x00,
            };
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);

            // Add the DATA side on top of the harness: DPROCC image = PON in
            // AL#17 bits 23-16, data capability + tables.
            mem.Write(CtxBase + 4 * 18, 4,
                (MmsChannel.ProccPon << 24) | (MmsChannel.ProccPon << 16) | Ps);
            mem.Write(DataPsn * 2, 2, 0x4000u | DataIndexPage);     // PST[4] single-index
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | DataPsn);   // data cap seg 0: WPM + PSN
            mem.Write(DataIndexPage * 2048 + DataLaPage * 2, 2, DataPhysPage);
            mem.Write(loadPhys, 4, 0xFEED5EEDu);

            RunToIdle(cpu);

            Assert.That(cpu.Regs.X[0], Is.EqualTo(0xFEED5EEDu),
                "W1 loaded through BOTH translations (I-fetch + D-operand)");
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.EqualTo(1), "one instruction walk");
            Assert.That(cpu.Regs.Dmm.TsbMisses, Is.EqualTo(1), "one data walk");
            Assert.That(nd3022.Nd100Memory[MsgBase + 14], Is.EqualTo((ushort)0x21), "clean 41B stop");
        }

        /// <summary>
        /// Message functions 34B and 35B, "logical instruction memory" (ND-05.012.01, 13.21 and 13.22), with paging
        /// on: the address goes through the page tables of the process, as an instruction fetch does. The page is not
        /// in the translation buffer, so the real walker runs in the middle of the function.
        /// </summary>
        /// <param name="function">34B reads, 35B writes.</param>
        [TestCase((ushort)0x1C)]
        [TestCase((ushort)0x1D)]
        public void InstructionMemoryMessages_GoThroughThePageTables(ushort function)
        {
            byte[] program = [0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            const uint Buffer = 0x200;
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 6] = function;
            m[MsgBase + 7] = (ushort)(ProgramLa >> 16);
            m[MsgBase + 8] = (ushort)ProgramLa;
            m[MsgBase + 10] = (ushort)Buffer;
            m[MsgBase + 11] = 8;
            if (function == 0x1D)
            {
                for (int i = 0; i < 4; i++)
                {
                    m[Buffer + i] = (ushort)(0xC1C2 + 0x0202 * i);
                }
            }

            RunToIdle(cpu);
            Assert.That(cpu.Regs.Imm.TsbMisses, Is.EqualTo(1), "the walker ran once");
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)3), "answered without an error");
            byte first = (byte)(function == 0x1C ? 0x11 : 0xC1);
            for (uint i = 0; i < 8; i++)
            {
                ushort word = m[Buffer + i / 2];
                Assert.That((byte)((i & 1) == 0 ? word >> 8 : word), Is.EqualTo((byte)(first + i)), $"ND-100 byte {i}");
                Assert.That(mem.Bytes[ProgramPhys + i], Is.EqualTo((byte)(first + i)), $"ND-500 byte {i}");
            }
        }

        /// <summary>
        /// Message functions 34B and 35B with an address that is not a multiple of four. The microprogram looks at bit 1 only
        /// (010100B, 010101B and 010143B, 010144B): with that bit on the answer is status 4 and nothing moves (010130B, 010175B);
        /// with only bit 0 on the bytes move from the odd address.
        /// </summary>
        /// <param name="function">
        /// 34B reads, 35B writes.
        /// </param>
        /// <param name="offset">
        /// The two lowest bits of the address.
        /// </param>
        [Test]
        public void InstructionMemoryMessages_LookAtBit1OfTheAddress(
            [Values((ushort)0x1C, (ushort)0x1D)] ushort function, [Values(1u, 2u, 3u)] uint offset)
        {
            byte[] program = [0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x1B, 0x1C];
            CpuND500UC cpu = ActivatedStart(program, mapProgramPage: true,
                out Nd3022Model nd3022, out ArrayMicroMemory mem);
            const uint Buffer = 0x200;
            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 6] = function;
            m[MsgBase + 7] = (ushort)((ProgramLa + offset) >> 16);
            m[MsgBase + 8] = (ushort)(ProgramLa + offset);
            m[MsgBase + 10] = (ushort)Buffer;
            m[MsgBase + 11] = 8;
            bool writes = function == 0x1D;
            for (int i = 0; i < 4; i++)
            {
                m[Buffer + i] = (ushort)(writes ? 0xC1C2 + 0x0202 * i : 0x5555);
            }

            RunToIdle(cpu);
            bool refused = (offset & 2) != 0;
            Assert.That(m[MsgBase + 2], Is.EqualTo((ushort)(refused ? 4 : 3)), "status");
            for (uint i = 0; i < 12; i++)
            {
                bool moved = !refused && i >= offset && i < offset + 8;
                Assert.That(mem.Bytes[ProgramPhys + i], Is.EqualTo((byte)(writes && moved ? 0xC1 + i - offset : 0x11 + i)), $"ND-500 byte {i}");
            }

            for (uint i = 0; i < 8; i++)
            {
                ushort word = m[Buffer + i / 2];
                byte want = writes ? (byte)(0xC1 + i) : refused ? (byte)0x55 : (byte)(0x11 + offset + i);
                Assert.That((byte)((i & 1) == 0 ? word >> 8 : word), Is.EqualTo(want), $"ND-100 byte {i}");
            }
        }
    }
}
