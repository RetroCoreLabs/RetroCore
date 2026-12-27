using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Asks the real B30 microcode which entry legitimately ends a monitor call, instead of
    /// guessing an address to put <c>Mpc</c> on.
    /// </summary>
    /// <remarks>
    /// <para><b>Why this exists</b></para>
    /// Two live attempts to resume a MON-parked process by setting <c>Mpc</c> both died in an
    /// illegal-instruction dead end, at ~40 minutes per attempt:
    ///  - resuming with <c>Mpc</c> left inside the CALL: <c>CALL_1</c> (0o647) -&gt;
    ///    <c>ILL_OP_SPEC</c> (0o3136) -&gt; <c>DUMMY</c> (0o103). That was task #5.
    ///  - entering <c>IDLE</c> (0o24670) while a process context is parked -&gt; <c>DUMMY_2</c>
    ///    (0o104). That was the refuted task #17 attempt.
    /// <para>
    /// The cause is structural: <c>CpuND5000UC</c> intercepts the segment-31 <c>CALLG</c> in C# and
    /// sets <c>State.Stopped = 1</c>, which the microcode has no counterpart for. The real machine
    /// runs <c>CALL_MON</c> (0o3744) and leaves through <c>CALL_END9</c> (0o13635), which per the
    /// message-processing reference section 3.7 clears a status bit, calls <c>SET_IDLE</c>
    /// (0o17332), sets the answer code to 3 and falls into the <c>MSG_END</c> tail (0o17412) that
    /// writes N5STA and rings the doorbell. It sets an idle STATE and keeps executing - it never
    /// stops the CPU.
    /// </para>
    /// <para>
    /// The label cross-reference shows <c>SET_IDLE</c> and <c>IDLE</c> being referenced from PAIRED
    /// sites - 0o13147/0o13151 and 0o13463/0o13464 - so "go idle" is the pair, not <c>IDLE</c>
    /// alone. That is consistent with the DUMMY_2 death: jumping to <c>IDLE</c> skips whatever
    /// <c>SET_IDLE</c> establishes.
    /// </para>
    /// <para><b>RETRACTED 2026-09-07: THE "INVARIANCE" WAS THIS HARNESS, NOT THE MACHINE</b></para>
    /// This fixture used to report that all five candidates reached <c>DUMMY_2</c> (0o104) with the
    /// SAME tick counts - 4, 1, 2, 3, 6 - under three different machine states, and concluded from
    /// that invariance that the entry MECHANISM was missing rather than the entry address.
    /// <para>
    /// <b>That conclusion was wrong, and the cause was the terminal check right here.</b>
    /// <c>0o104</c> and <c>0o105</c> are NOT dead ends: <c>DUMMY_1</c> (0o105) is
    /// <c>T,RETURN, T,POP</c> - it RETURNS - and <c>DUMMY_2</c> (0o104) falls straight into it, so
    /// the pair is the ordinary return tail of a microcode subroutine call. They are also the
    /// constant-pool sneak targets that EXUC words use to deposit a constant. Breaking the run on
    /// first sight of either reported a perfectly healthy machine as dead, and did it at the same
    /// point every time - which is precisely what manufactured the "identical answer regardless of
    /// input" signature. Only <c>0o103</c> can genuinely hang, because it self-loops, and only
    /// while MSEXO holds - so it needs a repeat count, not a single sighting.
    /// </para>
    /// <para>
    /// With the check corrected, the five entries run their whole budget and end in DIFFERENT
    /// places (CALL_MON -&gt; 0o14522, CALL_END9 -&gt; 0o16554, SET_IDLE -&gt; 0o14522, IDLE -&gt;
    /// 0o15142, MSG_END -&gt; 0o17463). The invariance is gone.
    /// </para>
    /// <para>
    /// The "raise the trap rather than assign <c>Mpc</c>" instinct was still the right one, and it
    /// is now DONE and passing in <c>TrapMoncDispatchTests</c>: a real raised trap carrying
    /// AFLAG's instruction-MMS bit and fault code 6 walks the whole pipeline - trap vector -&gt;
    /// <c>TRAP_SAM</c> -&gt; <c>TRAP_IFC</c> -&gt; <c>TRAP_MONC</c> -&gt; <c>CALL_MON</c> - passing
    /// through 0o104/0o105 three times on the way, as ordinary subroutine returns.
    /// </para>
    /// <para>
    /// Kept as a standing warning: a probe's TERMINAL CONDITION is part of the experiment. An
    /// "everything dies the same way" result should prompt suspicion of the detector before any
    /// conclusion is drawn about the subject.
    /// </para>
    /// <para><b>What these probes do and do NOT prove</b></para>
    /// They enter each candidate on a bare machine and record where the microcode goes, using the
    /// "settle it by executing the routine" recipe from the nd5000-microcode skill. A probe entered
    /// with state the routine does not expect will itself land in a dead end - so a DUMMY result
    /// here is NOT proof the entry is wrong for the real case, only that it is wrong for THIS
    /// entry state. What is sound is the opposite: an entry that retires cleanly and reaches the
    /// message loop from a bare machine is a candidate worth trying live. These are reported, not
    /// asserted into pass/fail verdicts, because the bed cannot supply a real parked process.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MonParkEntryProbeTests
    {
        /// <summary><c>CALL_MON</c> - the instruction-fetch trap's MON arm.</summary>
        private const int CallMon = 0x7E4;    // octal 003744

        /// <summary><c>CALL_END9</c> - the documented normal exit of a monitor call.</summary>
        private const int CallEnd9 = 0x179D;  // octal 013635

        /// <summary><c>SET_IDLE</c> - what CALL_END9 calls before the answer.</summary>
        private const int SetIdle = 0x1EDA;   // octal 017332

        /// <summary><c>IDLE</c> - the poll loop, and the address the refuted attempt jumped to.</summary>
        private const int Idle = 0x29B8;      // octal 024670

        /// <summary><c>MSG_END</c> - the shared answer tail.</summary>
        private const int MsgEnd = 0x1F0A;    // octal 017412

        /// <summary>Extension-block byte address, as in <c>MailboxIdleTests</c>.</summary>
        private const uint ExtBlock = 0x1000;

        /// <summary>Message byte address, as in <c>MailboxIdleTests</c>.</summary>
        private const uint Message = 0x2800;

        /// <summary>X5FIF ring byte address (srf 0o2002), as in <c>MailboxIdleTests</c>.</summary>
        private const uint RingBase = 0x3000;

        /// <summary>
        /// Establishes the SRF comm block these routines read before any of them can run.
        /// </summary>
        /// <param name="cpu">
        /// The CPU to seed.
        /// </param>
        /// <param name="mem">
        /// Its memory, for the extension block.
        /// </param>
        /// <remarks>
        /// WITHOUT THIS EVERY ENTRY DIES IDENTICALLY. The first version of these probes skipped it,
        /// and all five candidates reached <c>DUMMY_2</c> with the SAME tick counts (4, 1, 2, 3, 6)
        /// whether entered on a bare machine or from a genuinely parked swapper - the giveaway that
        /// the deaths were the missing comm block, not the entry addresses and not the machine
        /// state. The nd5000-microcode skill's recipe names this setup explicitly; skipping it made
        /// the probe measure its own omission.
        /// <para>
        /// Values mirror <c>MailboxIdleTests</c>: <c>#CPUDF</c> (srf 0o2017) points at the extension
        /// block, <c>FIFOB</c> (srf 0o2002) holds the X5FIF ring base, srf 0o2001 caches the ring
        /// capacity X5MXF (zero there wraps X5FYL on every insert), SYSPAR word 1 (srf 0o2006) = 0.
        /// In the extension block, X5BEX (word 0) is the message address and X5ACT (byte 0x0A) = 0
        /// means work is available.
        /// </para>
        /// </remarks>
        private static void SeedCommBlock(CpuND5000UC cpu, IMicroMemory mem)
        {
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
        }

        private static CpuND5000UC CreateRunner()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(1024 * 1024);
            cpu.Memory = mem;
            SeedCommBlock(cpu, mem);
            return cpu;
        }

        /// <summary>
        /// Enters one microcode address and reports where it ends up.
        /// </summary>
        /// <param name="entry">
        /// The control-store address to set <c>Mpc</c> to.
        /// </param>
        /// <param name="name">
        /// The label, for the report.
        /// </param>
        /// <param name="maxTicks">
        /// Tick budget.
        /// </param>
        private static void Probe(int entry, string name, int maxTicks)
        {
            CpuND5000UC cpu = CreateRunner();
            cpu.State.Mpc = (ushort)entry;

            string outcome = $"ran {maxTicks} ticks";
            int dummySelfLoop = 0;
            int ticks = 0;
            for (; ticks < maxTicks; ticks++)
            {
                try
                {
                    cpu.Tick();
                }
                catch (System.Exception ex)
                {
                    outcome = $"threw: {ex.Message}";
                    break;
                }

                ushort m = cpu.State.Mpc;

                // CORRECTED 2026-09-07: 0o104 (DUMMY_2) and 0o105 (DUMMY_1) are NOT dead ends.
                // DUMMY_1 is "T,RETURN, T,POP" - it RETURNS - and DUMMY_2 falls into it, so the
                // pair is the ordinary return tail of a microcode subroutine call, and both are
                // constant-pool sneak targets besides. Breaking here reported a still-running
                // machine as dead, which is what produced this fixture's original "every entry
                // dies identically" result. Only 0o103 (DUMMY) can genuinely hang, because it
                // self-loops - and only while MSEXO holds, so it needs a repeat count, not a
                // single sighting.
                if (m == 0x43 && cpu.State.Mpc == 0x43)
                {
                    dummySelfLoop++;
                    if (dummySelfLoop > 8)
                    {
                        outcome = "stuck self-looping at DUMMY (Mpc=0o103)";
                        break;
                    }
                }
                else
                {
                    dummySelfLoop = 0;
                }
                if (m == 0x42)   // FATAL (octal 102)
                {
                    outcome = "reached FATAL (Mpc=0o102)";
                    break;
                }
            }

            TestContext.Out.WriteLine(
                $"{name,-10} entry=0o{System.Convert.ToString(entry, 8),-8} "
                + $"after {ticks,4} ticks: {outcome}, "
                + $"final Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)}");
        }

        /// <summary>
        /// Reports where each candidate monitor-call entry goes on a bare machine.
        /// </summary>
        [Test]
        public void CandidateMonParkEntries_ReportWhereTheMicrocodeGoes()
        {
            Probe(CallMon, "CALL_MON", 400);
            Probe(CallEnd9, "CALL_END9", 400);
            Probe(SetIdle, "SET_IDLE", 400);
            Probe(Idle, "IDLE", 400);
            Probe(MsgEnd, "MSG_END", 400);

            Assert.Pass("Reporting probe - read the output; see the remarks for what it can prove.");
        }

        /// <summary>
        /// Runs the real swapper until it takes a monitor call, so a probe starts from a machine
        /// that has genuinely parked rather than from a zeroed one.
        /// </summary>
        /// <returns>
        /// The CPU at the park, or <c>null</c> if it never reached a MON call.
        /// </returns>
        private static CpuND5000UC? RunSwapperToItsMonCall()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            byte[] pseg = File.ReadAllBytes(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "SWAPPER-K01.PSEG"));
            cpu.Memory = new SwapperParkOpcodeTests.SegmentMappedMemory(pseg);

            SwapperParkOpcodeTests.RecordingMonSink sink =
                new SwapperParkOpcodeTests.RecordingMonSink();
            cpu.MonitorCallSink = sink;
            SeedCommBlock(cpu, cpu.Memory!);

            cpu.Regs.K = 1;
            cpu.Regs.P = SwapperParkOpcodeTests.SwapperBase + SwapperParkOpcodeTests.ParkOffset;
            cpu.State.Mpc = SwapperParkOpcodeTests.NoopEntry;

            for (int i = 0; i < 40 && sink.Calls.Count == 0; i++)
            {
                try
                {
                    cpu.StepOneMacroInstruction();
                }
                catch (System.Exception)
                {
                    return null;
                }
            }

            return sink.Calls.Count > 0 ? cpu : null;
        }

        /// <summary>
        /// Enters each candidate FROM A REAL MON PARK and reports which ones survive.
        /// </summary>
        /// <remarks>
        /// This is the discriminating version of the probe above. That one entered every candidate
        /// on a zeroed machine and they ALL reached <c>DUMMY_2</c> within six ticks, which says
        /// nothing about the entries and everything about the bed - <c>DUMMY_2</c> is simply where
        /// the microcode goes when the state a routine assumes is absent.
        /// <para>
        /// Here the swapper has really run and really taken its <c>MON 377B</c>, so the machine
        /// carries the registers, SRF cells and message pointer a monitor call leaves behind. An
        /// entry that still dies from THIS state is genuinely unsuitable; one that retires and
        /// keeps executing is a candidate for the live seam.
        /// </para>
        /// <para>
        /// Still a report, not a verdict: this bed has no ND-100 answering the mailbox, so an entry
        /// that legitimately waits for one cannot be distinguished from one that is merely quiet.
        /// </para>
        /// </remarks>
        [Test]
        public void CandidateEntriesFromARealMonPark_ReportWhichSurvive()
        {
            int[] entries = { CallMon, CallEnd9, SetIdle, Idle, MsgEnd };
            string[] names = { "CALL_MON", "CALL_END9", "SET_IDLE", "IDLE", "MSG_END" };

            for (int e = 0; e < entries.Length; e++)
            {
                CpuND5000UC? cpu = RunSwapperToItsMonCall();
                if (cpu == null)
                {
                    TestContext.Out.WriteLine($"{names[e],-10} SKIPPED - the swapper never reached a MON call");
                    continue;
                }

                cpu.State.Stopped = 0;
                cpu.State.Mpc = (ushort)entries[e];

                string outcome = "still running";
                int dummySelfLoop = 0;
                int ticks = 0;
                for (; ticks < 600; ticks++)
                {
                    try
                    {
                        cpu.Tick();
                    }
                    catch (System.Exception ex)
                    {
                        outcome = "threw: " + ex.Message;
                        break;
                    }

                    ushort m = cpu.State.Mpc;

                    // CORRECTED 2026-09-07, same fix as Probe above: 0o104 (DUMMY_2) and 0o105
                    // (DUMMY_1) are the RETURN tail of a microcode subroutine call - DUMMY_1 is
                    // "T,RETURN, T,POP" - and are constant-pool sneak targets. Stopping on them
                    // reported a running machine as dead, which is exactly what produced this
                    // fixture's original "all five entries die identically" conclusion.
                    if (m == 0x43)
                    {
                        dummySelfLoop++;
                        if (dummySelfLoop > 8)
                        {
                            outcome = "stuck self-looping at DUMMY (Mpc=0o103)";
                            break;
                        }
                    }
                    else
                    {
                        dummySelfLoop = 0;
                    }

                    if (m == 0x42)
                    {
                        outcome = "FATAL (Mpc=0o102)";
                        break;
                    }
                }

                TestContext.Out.WriteLine(
                    $"{names[e],-10} entry=0o{System.Convert.ToString(entries[e], 8),-8} "
                    + $"after {ticks,4} ticks: {outcome}, "
                    + $"final Mpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)}");
            }

            Assert.Pass("Reporting probe - read the output.");
        }
    }
}
