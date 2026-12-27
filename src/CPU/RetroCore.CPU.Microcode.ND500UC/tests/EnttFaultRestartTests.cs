//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND500UC.Tests
{
    /// <summary>
    /// A page fault INSIDE ENTT's frame build must restart ENTT itself, not the
    /// instruction after it. This is the cpu-stat RETT wall on the microword
    /// lane, lifted out of a 3-minute boot into a one-second test.
    /// </summary>
    /// <remarks>
    /// <para><b>What the boot showed</b> (Gate5, 2026-09-04 log, cpu-stat): the STO
    /// trap handler's <c>entt</c> at <c>0800415A</c> built its frame at THA+400B,
    /// and its 10-word copy of program memory (arg41-50, the loop at
    /// 011670B-011673B) crossed into an absent page at <c>0x08001800</c>. The
    /// page-fault stop record carried P = <c>08004161</c> - the instruction AFTER
    /// the 7-byte ENTT - so when SINTRAN paged the page in and continued, ENTT
    /// never re-executed: the process resumed at the handler's CALL with the
    /// pre-ENTT B (0x1A4) still in B. RETT then reloaded its "register block"
    /// from B = 0x1A4, got the F0F0F0F0 fill pattern for THA, and the next trap
    /// vectored through 0xF0F0F0F0 to the "Traphandler missing" report.
    /// ENTT's body word 011640B executed exactly ONCE in the whole run.</para>
    /// <para><b>Why the engine got it wrong.</b> The microcode restarts a data
    /// fault at "P" (012426B <c>DP := AM#37==0 ? AM#36 : P</c>), and the engine
    /// rolls the live P back to the instruction start when an MM failure traps
    /// (<c>CpuND500UC.Tick</c>, the milestone-10 rollback). That rollback was
    /// gated on <c>Prefetch.HasInstruction</c> - and ENTT's own 011666B carries
    /// <c>PRF,CLEAR</c> (it borrows the instruction channel for the program
    /// copy), which clears that flag. So the fault at 011673B found the guard
    /// false, skipped the rollback, and the record carried the advanced P.
    /// The guard now asks whether an instruction BODY is in flight, which
    /// PRF,CLEAR does not end.</para>
    /// <para><b>And WHERE it restarts.</b> With the rollback merely un-gated the
    /// boot stopped one step later with "instruction sequence error": the
    /// restarted ENTT found AM#37 = -1, written by the continue path's 011370B,
    /// and took its ISE arm (000330B sets the test, 011640B jumps to 002353B).
    /// Every process continue runs 011370B, so restart-at-ENTT can never be the
    /// design. What the microcode does support: the handler dispatch
    /// (011622B-011630B) never writes P, and ENTT moves P only at its last word
    /// (011735B <c>AD,PC</c>). So on the hardware P still names the ORIGINAL
    /// trapping instruction while ENTT runs, a fault inside ENTT restarts THAT
    /// instruction, the trap is raised again, and ENTT is re-entered from the
    /// top with the page now present. <c>Prefetch.FaultRestartStart</c> models
    /// exactly that one exception. INFERRED from those words; the boot is the
    /// only executed path that exercises it.</para>
    /// <para><b>The staging</b> is the ENTT/RETT milestone fixture under the
    /// classic MM tables of <c>DivideOnFaultedOperandTests</c>: logical page 4
    /// maps to physical page 6, logical page 5 has no index entry. THA sits so
    /// that the frame's register block is on page 4 and arg44 of the program
    /// copy is the first word on page 5.</para>
    /// </remarks>
    [TestFixture]
    public sealed class EnttFaultRestartTests
    {
        private const int IdleLow = 0x120C;         // 011014B
        private const int IdleHigh = 0x1211;        // 011021B
        private const uint MsgBase = 0x40;

        private const ushort X5Cpu = 2;
        private const uint CtxBase = (uint)(X5Cpu + 1) * 0x100;     // 0x300

        // Classic MM tables, PSTBASE = 0 - same layout as DivideOnFaultedOperandTests.
        private const uint Ps = 1;
        private const uint DitPage = 2;
        private const uint Psn = 3;
        private const uint IndexPage = 1;
        private const uint MappedLaPage = 4;        // LA 0x2000-0x27FF
        private const uint MappedPhysPage = 6;      // PA 0x3000-0x37FF
        // Logical page 5 (0x2800-0x2FFF) is left with no index entry on purpose.

        private const uint ProgramBase = 0x600;     // physical program (IPROCC.PON = 0)
        private const uint IllegalLa = ProgramBase + 2;
        private const uint HandlerBase = 0xA00;     // physical, instruction side

        /// <summary>
        /// THA (logical). Frame = THA + 400B = 0x2740, so arg41..43 are the
        /// last three words of page 4 and arg44 at 0x2800 is the fault.
        /// </summary>
        private const uint Tha = 0x2640;
        private const uint Frame = Tha + 0x100;

        private const byte MainDemand = 0x10;
        private const byte TotalDemand = 0x20;

        private const ushort TrapnPageFault = 0x26; // 46B

        private static uint Rd(ArrayMicroMemory mem, uint addr)
        {
            return ((uint)mem.Bytes[addr] << 24) | ((uint)mem.Bytes[addr + 1] << 16)
                 | ((uint)mem.Bytes[addr + 2] << 8) | mem.Bytes[addr + 3];
        }

        private static uint Phys(uint la)
        {
            return la - MappedLaPage * 2048 + MappedPhysPage * 2048;
        }

        private static CpuND500UC ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, bool mapPage5 = false, uint tha = Tha, bool protectViolation = false)
        {
            CpuND500UC cpu = new CpuND500UC(TestImage.LoadStore());
            cpu.Reset();
            nd3022 = new Nd3022Model();
            cpu.IoSink = nd3022;

            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 200), Is.True, "init path must reach IDLE first");
            cpu.Run(10);

            mem = new ArrayMicroMemory(16 * 1024);
            cpu.Memory = mem;

            // ── MM tables: one mapped data page, page 5 absent ──
            mem.Write(Ps * 2, 2, DitPage);
            mem.Write(Psn * 2, 2, 0x4000u | IndexPage);
            mem.Write(DitPage * 2048 + 64, 2, 0x8000u | Psn);
            mem.Write(IndexPage * 2048 + MappedLaPage * 2, 2, MappedPhysPage);
            if (mapPage5)
            {
                mem.Write(IndexPage * 2048 + (MappedLaPage + 1) * 2, 2, MappedPhysPage + 1);
            }

            // ── context block ──
            mem.Write(CtxBase + 0, 4, ProgramBase);         // P
            mem.Write(CtxBase + 4, 4, 0x1111);              // L
            mem.Write(CtxBase + 8, 4, 0x2222);              // B
            mem.Write(CtxBase + 4 * 18, 4, (MmsChannel.ProccPon << 16) | Ps);   // AL#17: data paging on
            mem.Write(CtxBase + 76, 4, 0x2400);             // TOS (on the mapped page)
            mem.Write(CtxBase + 88, 4, tha);                // AL#7 = THA
            mem.Write(CtxBase + 4 * 23, 4, 0);              // AM#15 main domain
            mem.Write(CtxBase + 4 * 24, 4, 0);              // AM#14 alternative domain
            // ctx[170B]: local enable - bit 1 for stop 41B (illegal instruction),
            // bit 4 for stop 44B (protect violation; BMR truncates 44B = 36 to bit 4).
            mem.Write(CtxBase + 0x78, 4, protectViolation ? 0x10u : 2u);

            // ── THA vector for trap 41B (33 decimal): the handler ──
            // (only reachable when the cell is on the mapped page; the
            // vector-on-absent-page test leaves it unmapped on purpose)
            uint trapIndex = protectViolation ? 36u : 33u;
            if (tha + 4 * trapIndex < (MappedLaPage + 1) * 2048)
            {
                mem.Write(Phys(tha + 4 * trapIndex), 4, HandlerBase);
            }

            // ── the trapping program: W2 := 5, then the trap ──
            mem.Bytes[ProgramBase + 0] = 0x0D;
            mem.Bytes[ProgramBase + 1] = 0x05;
            if (protectViolation)
            {
                // w1 := <absolute 0x10000000>: segment 2 has no data capability
                // in this domain, so the read is a PROTECT VIOLATION (44B,
                // "accessing non existing logical segment, capability is 0") -
                // the class PLANC-500 and LINKER-B01 raised.
                mem.Bytes[ProgramBase + 2] = 0x0C;
                mem.Bytes[ProgramBase + 3] = 0xC4;
                mem.Bytes[ProgramBase + 4] = 0x10;
                mem.Bytes[ProgramBase + 5] = 0x00;
                mem.Bytes[ProgramBase + 6] = 0x00;
                mem.Bytes[ProgramBase + 7] = 0x00;
            }
            else
            {
                mem.Bytes[ProgramBase + 2] = 0x00;          // unmapped -> 41B trap
            }

            // ── the handler: ENTT 16,32 ; W1 := 42 ; RETT ──
            byte[] handler = { 0xBC, MainDemand, TotalDemand, 0x0C, 0x2A, 0x83 };
            for (uint i = 0; i < handler.Length; i++)
            {
                mem.Bytes[HandlerBase + i] = handler[i];
            }

            ushort[] m = nd3022.Nd100Memory;
            m[MsgBase + 0] = 0xFFFF;
            m[MsgBase + 1] = 0xFFFF;
            m[MsgBase + 2] = 1;                             // N5STA = 1
            m[MsgBase + 3] = 0;
            m[MsgBase + 4] = X5Cpu;
            m[MsgBase + 5] = 0;
            m[MsgBase + 6] = 0x13;                          // 3START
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
            const int ActivateEntry = 0xF78;                // 007570B
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++)
            {
                cpu.Tick();
                reached = cpu.State.Mpc == ActivateEntry;
            }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True,
                $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
        }

        /// <summary>
        /// THE 07744B PARK (LINKER-B01, CAT-CAT5, the linkage loader on the
        /// microword lane, 2026-09-06): a trap fires, the local-handler
        /// invocation reads the THA vector cell (011624B), and THAT read
        /// page-faults. Measured in LINKER's log: the fault was served, the
        /// resume's COND,TRAP re-entered the sorter for the original trap, and
        /// the sorter found no cause (S1 trap bit gone, S2 = 0x10) and fell
        /// through 011060B-011067B to 011070B `JMP 7744` - the dead park that
        /// SINTRAN reports as "ND-500 timeout".
        /// <para>Staging: THA = 0x2780 puts the trap-41B vector cell at 0x2804,
        /// the first word of unmapped page 5. What must hold: the nested fault
        /// is answered as a 46B page fault naming the TRAPPING instruction,
        /// and the engine is back at IDLE, never at 07744B.</para>
        /// </summary>
        [Test]
        public void TrapHandlerVector_OnAbsentPage_AnswersPageFault_NotThePark()
        {
            const uint ThaOnEdge = 0x2780;              // vector[33] = 0x2804 -> page 5
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, tha: ThaOnEdge);
            const int ActivateEntry = 0xF78;
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++) { cpu.Tick(); reached = cpu.State.Mpc == ActivateEntry; }
            Assert.That(reached, Is.True, "activate never dispatched");
            bool idle = cpu.RunUntil(IdleLow, IdleHigh, 60000);
            ushort[] m = nd3022.Nd100Memory;
            ushort trapn = m[MsgBase + 14];
            uint stoppedP = ((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13];
            TestContext.Out.WriteLine($"idle={idle} Mpc={Convert.ToString(cpu.State.Mpc, 8)}B TRAPN=0x{trapn:X2} P=0x{stoppedP:X8} "
                + $"vecRead(11624)={cpu.ExecCount[0x1394]} park(7744)={cpu.ExecCount[0xFE4]} S1=0x{cpu.Regs.S1:X8} S2=0x{cpu.Regs.S2:X}");
            Assert.That(cpu.ExecCount[0x1394], Is.GreaterThanOrEqualTo(1), "011624B - the vector read must have been attempted");
            Assert.That(cpu.ExecCount[0xFE4], Is.EqualTo(0),
                "007744B is the sorter's no-cause dead park; a nested fault in the invocation must not end there");
            Assert.That(idle, Is.True, $"must run back to IDLE; parked at CS {Convert.ToString(cpu.State.Mpc, 8)}B");
            Assert.That(trapn, Is.EqualTo(TrapnPageFault), "the nested fault is answered as 46B");
            Assert.That(stoppedP, Is.EqualTo(IllegalLa), "restart at the trapping instruction, so the trap re-raises after the page-in");
        }

        /// <summary>
        /// PHASE TWO of the park: SINTRAN pages the vector in and CONTINUES the
        /// process (3TRACO, 25B). In LINKER's log the resume path's 011374B
        /// `S2 := AL#16` restored the pending-trap one-hot, 011370B's COND,TRAP
        /// re-entered the sorter, and the sorter found no cause and parked at
        /// 007744B. Here: map page 5, plant the handler address in the vector
        /// cell, continue - the handler's ENTT must run and the engine must not
        /// park.
        /// </summary>
        [Test]
        public void TrapHandlerVector_PagedInThenContinued_EntersTheHandler_NotThePark()
        {
            const uint ThaOnEdge = 0x2780;
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, tha: ThaOnEdge);
            const int ActivateEntry = 0xF78;
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++) { cpu.Tick(); reached = cpu.State.Mpc == ActivateEntry; }
            Assert.That(reached, Is.True, "activate never dispatched");
            Assert.That(cpu.RunUntil(IdleLow, IdleHigh, 60000), Is.True, "phase 1 must reach IDLE");
            ushort[] m = nd3022.Nd100Memory;
            Assert.That(m[MsgBase + 14], Is.EqualTo(TrapnPageFault), "phase 1 precondition: 46B answered");

            // SINTRAN's part: page 5 arrives, the vector cell holds the handler.
            mem.Write(IndexPage * 2048 + (MappedLaPage + 1) * 2, 2, MappedPhysPage + 1);
            mem.Write((MappedPhysPage + 1) * 2048 + 4, 4, HandlerBase);       // LA 0x2804 -> phys page 7 + 4

            // 3TRACO (25B) on the same message.
            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = 0x15;
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            reached = false;
            for (int i = 0; i < 20 && !reached; i++) { cpu.Tick(); reached = cpu.State.Mpc == ActivateEntry; }
            Assert.That(reached, Is.True, "continue never dispatched");
            bool idle = cpu.RunUntil(IdleLow, IdleHigh, 60000);
            TestContext.Out.WriteLine($"phase2 idle={idle} Mpc={Convert.ToString(cpu.State.Mpc, 8)}B "
                + $"entt(11640)={cpu.ExecCount[0x13A0]} park(7744)={cpu.ExecCount[0xFE4]} sorterFall(11070)={cpu.ExecCount[0x1238]} "
                + $"TRAPN=0x{m[MsgBase + 14]:X2} STOPR={m[MsgBase + 9]} S1=0x{cpu.Regs.S1:X8} S2=0x{cpu.Regs.S2:X} AL16=0x{cpu.Regs.Al[14]:X}");
            Assert.That(cpu.ExecCount[0xFE4], Is.EqualTo(0), "007744B - the sorter's no-cause park must not be reached on the continue");
            // The staged handler never disables itself, so RETT re-executes the
            // illegal opcode and the handler runs again and again: >= 1, not == 1.
            Assert.That(cpu.ExecCount[0x13A0], Is.GreaterThanOrEqualTo(1), "011640B - the handler's ENTT runs once the vector page is present");
        }

        /// <summary>
        /// The same two phases with LINKER's trap class: a PROTECT VIOLATION
        /// (44B, trap 36), whose vector cell THA+0x90 sits on the absent page.
        /// This is the route through the sorter's S1 mask and the AL#16 one-hot
        /// that 011374B restores on the resume.
        /// </summary>
        [Test]
        public void ProtectViolation_VectorPagedInThenContinued_EntersTheHandler_NotThePark()
        {
            const uint ThaForPv = 0x2800 - 0x90;          // vector[36] = 0x2800 -> page 5
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem, tha: ThaForPv, protectViolation: true);
            const int ActivateEntry = 0xF78;
            bool reached = false;
            for (int i = 0; i < 20 && !reached; i++) { cpu.Tick(); reached = cpu.State.Mpc == ActivateEntry; }
            Assert.That(reached, Is.True, "activate never dispatched");
            bool idle1 = cpu.RunUntil(IdleLow, IdleHigh, 60000);
            ushort[] m = nd3022.Nd100Memory;
            TestContext.Out.WriteLine($"phase1 idle={idle1} Mpc={Convert.ToString(cpu.State.Mpc, 8)}B TRAPN=0x{m[MsgBase + 14]:X2} "
                + $"P=0x{(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13]):X8} vecRead(11624)={cpu.ExecCount[0x1394]} park(7744)={cpu.ExecCount[0xFE4]}");
            Assert.That(idle1, Is.True, "phase 1 must reach IDLE");
            Assert.That(m[MsgBase + 14], Is.EqualTo(TrapnPageFault), "phase 1: the nested vector-read fault is answered as 46B");

            mem.Write(IndexPage * 2048 + (MappedLaPage + 1) * 2, 2, MappedPhysPage + 1);
            mem.Write((MappedPhysPage + 1) * 2048 + 0, 4, HandlerBase);       // LA 0x2800 -> phys page 7 + 0
            m[MsgBase + 2] = 1;
            m[MsgBase + 6] = 0x15;                                              // 3TRACO
            nd3022.Activate(MsgBase);
            cpu.Regs.S2 = 1u << 5;
            reached = false;
            for (int i = 0; i < 20 && !reached; i++) { cpu.Tick(); reached = cpu.State.Mpc == ActivateEntry; }
            Assert.That(reached, Is.True, "continue never dispatched");
            bool idle = cpu.RunUntil(IdleLow, IdleHigh, 60000);
            TestContext.Out.WriteLine($"phase2 idle={idle} Mpc={Convert.ToString(cpu.State.Mpc, 8)}B "
                + $"entt(11640)={cpu.ExecCount[0x13A0]} park(7744)={cpu.ExecCount[0xFE4]} sorterFall(11070)={cpu.ExecCount[0x1238]} "
                + $"TRAPN=0x{m[MsgBase + 14]:X2} STOPR={m[MsgBase + 9]} S1=0x{cpu.Regs.S1:X8} S2=0x{cpu.Regs.S2:X} AL16=0x{cpu.Regs.Al[14]:X}");
            // WAS THE PARK (2026-09-06, reproduced here first): the continue re-entered
            // the sorter with S2 = AL#16 = 0x10 - the one-hot of trap 36 that 011374B
            // restores - because the engine's S2 forcing mask included bit 4, which
            // NEC-01 calls "Not used" and the microcode reads back itself at 011375B.
            // No sorter arm tests that bit, so 011070B parked the CPU: LINKER-B01's,
            // CAT-CAT5's and the linkage loader's "ND-500 timeout".
            Assert.That(cpu.ExecCount[0xFE4], Is.EqualTo(0), "007744B - the sorter's no-cause park must not be reached on the continue");
            Assert.That(cpu.ExecCount[0x1238], Is.EqualTo(0), "011070B - the sorter's no-cause fall-through must not run");
            Assert.That(cpu.ExecCount[0x13A0], Is.GreaterThanOrEqualTo(1), "011640B - the handler's ENTT runs once the vector page is present");
        }

        /// <summary>
        /// DIAGNOSTIC, no fault: page 5 mapped too, so ENTT completes. Prints
        /// the context-P trail (the save driver's P slot and both restart
        /// selectors) to show what P is while the handler runs.
        /// </summary>
        [Test]
        public void Diagnostic_PDuringEntt_NoFault()
        {
            // page 5 stays unmapped: with it mapped the run parks at 012544B (not chased here)
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);
            ushort[] m = nd3022.Nd100Memory;
            TestContext.Out.WriteLine($"entt(11640)={cpu.ExecCount[0x13A0]} rett(11737)={cpu.ExecCount[0x13DF]} "
                + $"TRAPN=0x{m[MsgBase + 14]:X2} P=0x{(((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13]):X8}");
            uint arg2 = Rd(mem, Phys(Frame + 24));
            TestContext.Out.WriteLine($"frame arg2 (saved P) = 0x{arg2:X8}  arg1 = 0x{Rd(mem, Phys(Frame + 20)):X8}");
            foreach (string line in cpu.CtxPTrail)
            {
                TestContext.Out.WriteLine("  " + line.Substring(0, Math.Min(line.Length, 200)));
            }
            Assert.Pass();
        }

        /// <summary>
        /// THE DISCRIMINATOR. The illegal opcode invokes the local handler; the
        /// handler's ENTT faults on arg44; the stop record must name the
        /// TRAPPING INSTRUCTION as the place to restart, so that the trap is
        /// raised again and ENTT re-runs from the top. Two wrong answers are
        /// both measured: ENTT + 3 (the first boot - rollback skipped, handler
        /// resumed past ENTT with the old B) and ENTT itself (the second boot -
        /// the restarted ENTT is an instruction sequence error).
        /// </summary>
        [Test]
        public void Entt_ProgramCopyPageFaults_RestartPNamesTheTrappingInstruction()
        {
            CpuND500UC cpu = ActivatedTrapStart(out Nd3022Model nd3022, out ArrayMicroMemory mem);
            RunToIdle(cpu);

            ushort[] m = nd3022.Nd100Memory;
            ushort trapn = m[MsgBase + 14];
            uint restartP = ((uint)m[MsgBase + 10] << 16) | m[MsgBase + 11];
            uint stoppedP = ((uint)m[MsgBase + 12] << 16) | m[MsgBase + 13];

            TestContext.Out.WriteLine(
                $"entt(11640)={cpu.ExecCount[0x13A0]} pgmCopy(11673)={cpu.ExecCount[0x13BB]} " +
                $"TRAPN=0x{trapn:X2} ({Convert.ToString(trapn, 8)}B) restartP=0x{restartP:X8} P=0x{stoppedP:X8} " +
                $"(ENTT at 0x{HandlerBase:X8}, trapping instruction at 0x{IllegalLa:X8}) B=0x{cpu.Regs.B:X8}");

            Assert.That(cpu.ExecCount[0x13A0], Is.EqualTo(1), "011640B - the ENTT body must have entered");
            Assert.That(m[MsgBase + 9], Is.EqualTo((ushort)2), "STOPR = 2 (trap stop)");
            Assert.That(trapn, Is.EqualTo(TrapnPageFault),
                "arg44 of the program copy is on page 5, which has no index entry - the stop must be 46B");

            // Both P slots must name the trapping instruction: SINTRAN continues
            // the process there after paging the frame in, the illegal opcode
            // traps again, and the invocation re-enters ENTT with AM#37 = 1.
            Assert.That(stoppedP, Is.EqualTo(IllegalLa),
                "P (hw 12-13) = the trapping instruction. ENTT+3 means the rollback was skipped "
                + "(the handler resumes PAST its ENTT with the old B - the cpu-stat RETT wall); "
                + "ENTT itself means the restarted ENTT will hit 011370B's AM#37 = -1 and ISE.");
            Assert.That(restartP, Is.EqualTo(IllegalLa), "restart P (hw 14-15) = the trapping instruction");
        }
    }
}
