using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Executes the real B30 monitor-call dispatcher <c>TRAP_MONC</c> and checks that it routes MMU
    /// fault code 6 to <c>CALL_MON</c> and code 7 to <c>CALL_DOM</c>.
    /// </summary>
    /// <remarks>
    /// <para><b>What this settles</b></para>
    /// The ND-5000 does not enter its monitor path by address - it enters by MMU FAULT CODE. The
    /// dispatcher is <c>TRAP_MONC</c> at octal 012740, reached from <c>TRAP_IFC</c> at 012743 which
    /// first extracts the code into SC3:
    /// <code>
    /// 012743 TRAP_IFC   ALU,AND A,SC14 B,SC7 D,SC3             ; fault code -> SC3
    /// 012740 TRAP_MONC  ALU,XOR A,MARG MARG=006 B,SC3          ; SC3 XOR 6
    /// 012741            ALU,XOR A,MARG MARG=007 B,SC3 COND,MZRO JMP CALL_MON
    /// 012742            ALU,FZRO ...                  COND,MZRO JMP CALL_DOM
    /// </code>
    /// <para>
    /// Read it with the B30's ONE-WORD CONDITION DELAY: a word's COND tests the flags left by the
    /// PREVIOUS word. So 012741's <c>COND,MZRO</c> tests 012740's <c>SC3 XOR 6</c> - zero means
    /// SC3 == 6 - and 012742's tests 012741's <c>SC3 XOR 7</c>. Read WITHOUT the delay the dispatch
    /// comes out shifted by one word (6 falling to CALL_DOM) and still looks entirely sensible,
    /// which is why this is executed rather than argued.
    /// </para>
    /// <para>
    /// The MARG constants were confirmed in the RAW <c>MICRO-5800-B30.DATA</c>, never the rendered
    /// listing, which mis-renders MARG/ORCON: word 012740 at byte offset 89600 ends
    /// <c>15 e1 00 06</c> and word 012741 at 89616 ends <c>07 e4 00 07</c>.
    /// </para>
    /// <para><b>Why the third case matters</b></para>
    /// Two inputs reaching two destinations is not enough on its own - a routine that always fell
    /// through to CALL_DOM, or one whose branch never fired, could still produce a tidy-looking
    /// pair. The unrelated code is the control: it must reach NEITHER arm. Equally, a probe that
    /// returns the same answer for every input is not measuring the input at all - that invariance
    /// is exactly what made <c>MonParkEntryProbeTests</c> a non-experiment, and this fixture exists
    /// partly to avoid repeating it.
    /// </para>
    /// <para><b>Scope - what this does NOT show</b></para>
    /// This drives SC3 directly. It shows the DISPATCH consumes the fault code as decoded; it does
    /// NOT show that a real MMU fault delivers the code into SC3 by this route, and it does not run
    /// the body of <c>CALL_MON</c>. Those are the remaining pieces of the monitor path.
    /// </remarks>
    [TestFixture]
    public class TrapMoncDispatchTests
    {
        /// <summary><c>TRAP_MONC</c> - the fault-code dispatcher (octal 012740).</summary>
        private const int TrapMonc = 0x15E0;

        /// <summary><c>TRAP_IFC</c> - extracts the fault code into SC3, then falls to the
        /// dispatcher (octal 012743).</summary>
        private const int TrapIfc = 0x15E3;

        /// <summary><c>CALL_MON</c> - the monitor-call arm, fault code 6 (octal 003744).</summary>
        private const int CallMon = 0x7E4;

        /// <summary><c>CALL_DOM</c> - the inter-domain arm, fault code 7 (octal 004020).</summary>
        private const int CallDom = 0x810;

        /// <summary>WRF index of SC3, which holds the extracted fault code. The WRF is in A/B
        /// OPERAND-ENCODING order, not architectural order: 0-3 X1-X4, 4-7 A1-A4, 8-11 SC1-SC4.</summary>
        private const int Sc3 = 10;

        /// <summary>WRF index of SC7 (block 16-19 is SC5/SC6/SC7/SC10).</summary>
        private const int Sc7 = 18;

        /// <summary>WRF index of SC14 (block 20-23 is SC11-SC14).</summary>
        private const int Sc14 = 23;

        // Comm-block layout, mirroring MailboxIdleTests and MonParkEntryProbeTests. Without this
        // seeding every microcode entry dies identically and the probe measures its own omission.
        private const uint ExtBlock = 0x1000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(1024 * 1024);
            cpu.Memory = mem;

            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);

            return cpu;
        }

        /// <summary>
        /// Runs the dispatcher from <paramref name="entry"/> and reports which arm it reached.
        /// </summary>
        /// <param name="entry">
        /// Control-store address to enter at.
        /// </param>
        /// <param name="faultCode">
        /// The value placed in SC3 (and, for the TRAP_IFC entry, in SC14/SC7 so their AND yields it).
        /// </param>
        /// <param name="reached">
        /// Receives the arm reached: "CALL_MON", "CALL_DOM", or a description of where it went.
        /// </param>
        /// <returns>
        /// The number of ticks executed before the run settled.
        /// </returns>
        private static int RunDispatcher(int entry, uint faultCode, out string reached)
        {
            CpuND5000UC cpu = CreateRunner();

            // Drive the code in by both routes: SC3 directly for a TRAP_MONC entry, and the
            // SC14/SC7 pair whose AND produces it for a TRAP_IFC entry. Setting all three keeps
            // one helper usable for both entries without changing what is under test.
            cpu.Regs.Wrf[Sc3] = faultCode;
            cpu.Regs.Wrf[Sc14] = faultCode;
            cpu.Regs.Wrf[Sc7] = 0xFFFFFFFF;   // AND mask - SC14 AND SC7 == faultCode

            cpu.State.Mpc = (ushort)entry;

            reached = "settled without reaching either arm";
            int ticks = 0;
            for (; ticks < 64; ticks++)
            {
                try
                {
                    cpu.Tick();
                }
                catch (System.Exception ex)
                {
                    reached = $"threw: {ex.Message}";
                    break;
                }

                ushort m = cpu.State.Mpc;
                if (m == CallMon) { reached = "CALL_MON"; break; }
                if (m == CallDom) { reached = "CALL_DOM"; break; }
                if (m == 0x43 || m == 0x44 || m == 0x45)
                {
                    reached = $"DUMMY dead end (Mpc=0o{System.Convert.ToString(m, 8)})";
                    break;
                }
                if (m == 0x42) { reached = "FATAL (Mpc=0o102)"; break; }
            }

            return ticks;
        }

        /// <summary>
        /// Fault code 6 must reach <c>CALL_MON</c>, code 7 must reach <c>CALL_DOM</c>, and an
        /// unrelated code must reach neither.
        /// </summary>
        [Test]
        public void TrapMonc_RoutesFaultCode6ToCallMon_And7ToCallDom()
        {
            int t6 = RunDispatcher(TrapMonc, 6, out string got6);
            int t7 = RunDispatcher(TrapMonc, 7, out string got7);
            int t5 = RunDispatcher(TrapMonc, 5, out string got5);

            TestContext.Out.WriteLine($"TRAP_MONC (0o12740) with SC3=6 -> {got6}   ({t6} ticks)");
            TestContext.Out.WriteLine($"TRAP_MONC (0o12740) with SC3=7 -> {got7}   ({t7} ticks)");
            TestContext.Out.WriteLine($"TRAP_MONC (0o12740) with SC3=5 -> {got5}   ({t5} ticks)");

            Assert.That(got6, Is.EqualTo("CALL_MON"),
                "fault code 6 (indirect capability to another computer) must dispatch to CALL_MON");
            Assert.That(got7, Is.EqualTo("CALL_DOM"),
                "fault code 7 (indirect capability within the computer) must dispatch to CALL_DOM");
            Assert.That(got5, Is.Not.EqualTo("CALL_MON"),
                "an unrelated fault code must not reach the monitor arm");
            Assert.That(got5, Is.Not.EqualTo("CALL_DOM"),
                "an unrelated fault code must not reach the inter-domain arm");
        }

        /// <summary>
        /// Drives the WHOLE delivery path from a real raised trap: AFLAG's instruction-MMS bit set
        /// and the fault code in <c>A,IMM,STS</c>, entered at the fixed trap vector rather than by
        /// assigning <c>Mpc</c> into the middle of the dispatcher.
        /// </summary>
        /// <remarks>
        /// This is the end-to-end shape the real machine uses:
        /// <code>
        /// CS 000100 (trap vector) -> TRAP_SAM 012545 -> ... -> 012572 -> TRAP_IFC 012743
        ///                        -> TRAP_MONC 012740 -> CALL_MON 003744
        /// </code>
        /// <c>TRAP_SAM</c> triages the fault SOURCE from AFLAG - bit 7 selects the data-side status
        /// register, bit 8 the instruction-side one - then masks the low 4 bits of that register
        /// (SC7 = BM04-1 = 0x0F) into SC3 for <c>TRAP_MONC</c> to compare. So delivering a monitor
        /// call needs BOTH halves: the AFLAG source bit and the code in the matching status
        /// register.
        /// <para><b>THE 0o104 / 0o105 TRAP - read this before "fixing" a failure here</b></para>
        /// The first version of this test reported a DUMMY dead end at 0o104 after 3 ticks. That
        /// was the HARNESS, not the machine: it treated 0o103/0o104/0o105 as terminal, and they are
        /// not. <c>DUMMY_1</c> (0o105) is <c>T,RETURN, T,POP</c> - it RETURNS - and
        /// <c>DUMMY_2</c> (0o104) falls straight into it, so the pair is the ordinary RETURN tail of
        /// the subroutine calls <c>TRAP_SAM</c> makes (ADR_ATRAP, ADR_MOD and one more). They are
        /// also the constant-pool sneak targets those words use. Only 0o103 can genuinely hang, and
        /// only while MSEXO holds, because it self-loops.
        /// </remarks>
        [Test]
        public void FullTrapPipeline_FromRaisedTrap_ReachesCallMonForCode6_AndCallDomFor7()
        {
            string[] outcomes = new string[2];
            int index = 0;
            foreach (uint code in new uint[] { 6, 7 })
            {
                CpuND5000UC cpu = CreateRunner();

                // The instruction-side MMS fault input, and the code in the register TRAP_SAM
                // reads for that side (A,IMM,STS is operand select 91 -> Regs.Imm[11]).
                cpu.Regs.Access.InstructionMmsTrapPending = 1;
                cpu.Regs.Imm[11] = code;

                cpu.RaiseTrap(MmsUnit.TrapProtectionViolation);

                string reached = "ran the budget without reaching either arm";
                System.Text.StringBuilder trail = new System.Text.StringBuilder();
                trail.Append($"0o{System.Convert.ToString(cpu.State.Mpc, 8)}");
                int ticks = 0;
                for (; ticks < 400; ticks++)
                {
                    try
                    {
                        cpu.Tick();
                    }
                    catch (System.Exception ex)
                    {
                        reached = $"threw: {ex.Message}";
                        break;
                    }

                    if (ticks < 40)
                    {
                        trail.Append($" -> 0o{System.Convert.ToString(cpu.State.Mpc, 8)}");
                    }

                    ushort m = cpu.State.Mpc;
                    if (m == CallMon) { reached = "CALL_MON"; break; }
                    if (m == CallDom) { reached = "CALL_DOM"; break; }

                    // DELIBERATELY NOT breaking on 0o103/0o104/0o105. Those are not a hang: DUMMY
                    // (0o103) only self-loops while MSEXO holds, DUMMY_2 (0o104) falls to DUMMY_1,
                    // and DUMMY_1 (0o105) does T,RETURN + T,POP - it RETURNS to the caller. They are
                    // also the constant-pool sneak targets that words like ADR_ATRAP (0o17377,
                    // ABS_ADDR = 0o103) use to deposit a constant. Treating them as terminal is how
                    // a run that was still going gets reported as a dead end.
                    if (m == 0x42) { reached = "FATAL (Mpc=0o102)"; break; }
                    if (m == 0x41) { reached = "NOTHING self-loop (Mpc=0o101)"; break; }
                }

                TestContext.Out.WriteLine(
                    $"raised trap, AFLAG bit 8 set, IMM,STS={code} -> {reached}   ({ticks} ticks)");
                TestContext.Out.WriteLine($"    Mpc trail: {trail}");
                outcomes[index++] = reached;
            }

            Assert.That(outcomes[0], Is.EqualTo("CALL_MON"),
                "an instruction-side MMS trap carrying fault code 6 must reach CALL_MON through the "
                + "real microcode: trap vector -> TRAP_SAM -> TRAP_IFC -> TRAP_MONC");
            Assert.That(outcomes[1], Is.EqualTo("CALL_DOM"),
                "the same delivery carrying fault code 7 must reach CALL_DOM instead");
        }

        /// <summary>
        /// <see cref="CpuND5000UC.RaiseIndirectCapabilityFault"/> must set BOTH halves the microcode
        /// triage needs - the AFLAG source bit and the fault code in the matching status register -
        /// and must put the code in the low 4 bits that <c>SC7 = 0x0F</c> keeps.
        /// </summary>
        [Test]
        public void RaiseIndirectCapabilityFault_SetsTheAflagSourceBitAndTheStatusRegisterCode()
        {
            CpuND5000UC instr = CreateRunner();
            instr.Regs.Imm[11] = 0xFFFFFFF0;   // pre-existing high bits must survive
            instr.RaiseIndirectCapabilityFault(MmsFaultKind.IndirectOtherMachine, isInstruction: true);

            Assert.That(instr.Regs.Access.InstructionMmsTrapPending, Is.EqualTo(1),
                "an instruction-side fault must raise AFLAG bit 8, or TRAP_SAM skips to the data side");
            Assert.That(instr.Regs.Access.DataMmsTrapPending, Is.EqualTo(0));
            Assert.That(instr.Regs.Imm[11] & MmsUnit.FaultCodeMask,
                Is.EqualTo(MmsUnit.FaultCodeIndirectOtherMachine));
            Assert.That(instr.Regs.Imm[11] & 0xFFFFFFF0u, Is.EqualTo(0xFFFFFFF0u),
                "only the low 4 bits carry the code - the rest of the status register must be left alone");
            Assert.That((instr.Regs.Access.ReadAflag() >> AccessModule.InstructionMmsTrapBit) & 1u,
                Is.EqualTo(1u), "the bit must actually be visible to the microcode through AFLAG");

            CpuND5000UC data = CreateRunner();
            data.RaiseIndirectCapabilityFault(MmsFaultKind.IndirectWithinMachine, isInstruction: false);

            Assert.That(data.Regs.Access.DataMmsTrapPending, Is.EqualTo(1));
            Assert.That(data.Regs.Access.InstructionMmsTrapPending, Is.EqualTo(0));
            Assert.That(data.Regs.Dmm[11] & MmsUnit.FaultCodeMask,
                Is.EqualTo(MmsUnit.FaultCodeIndirectWithinMachine));
        }

        /// <summary>
        /// Reports what the full <c>TRAP_IFC</c> -&gt; <c>TRAP_MONC</c> path does, entering one word
        /// earlier so the microcode itself extracts the code into SC3.
        /// </summary>
        /// <remarks>
        /// Reported rather than asserted: entering <c>TRAP_IFC</c> mid-flow means the surrounding
        /// trap pipeline has not run, so a dead end here would say something about this entry state
        /// and not about the machine. The useful signal is the opposite - if it DOES reach the same
        /// arms, the extraction step works as decoded.
        /// </remarks>
        [Test]
        public void TrapIfc_ExtractionPath_IsReported()
        {
            int t6 = RunDispatcher(TrapIfc, 6, out string got6);
            int t7 = RunDispatcher(TrapIfc, 7, out string got7);

            TestContext.Out.WriteLine($"TRAP_IFC (0o12743) with SC14 AND SC7 = 6 -> {got6}   ({t6} ticks)");
            TestContext.Out.WriteLine($"TRAP_IFC (0o12743) with SC14 AND SC7 = 7 -> {got7}   ({t7} ticks)");
        }
    }
}
