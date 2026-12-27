using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Asks whether the microcode's own monitor-call EXIT reaches the idle poll and re-arms the
    /// doorbell - the thing the live machine never does, and the measured root cause of the
    /// place-domain timeout.
    /// </summary>
    /// <remarks>
    /// <para><b>The live defect this is chasing</b></para>
    /// In run602 (valid pack, microword round) SINTRAN posts <c>place-domain</c> work and answers
    /// <c>ND-500(0) timeout</c>. The extension blocks explain it:
    /// <code>
    /// extblk[0] (CPU 1) X5ACT=0000 QUEUE NON-EMPTY   &lt;- doorbell rung, work waiting
    /// extblk[1..3]      X5ACT=FFFF                   &lt;- control: idle CPUs untouched
    /// stopMode=mpc=0o647                             &lt;- parked in the C# seam, NOT in IDLE
    /// </code>
    /// <c>X5ACT</c> is <c>-1</c> at init, <c>0</c> means WORK PENDING, and the microcode's IDLE loop
    /// polls it and RE-ARMS it to <c>1</c>. A lingering <c>0</c> therefore means nobody polled -
    /// because the CPU is parked at <c>0o647</c> inside the C# monitor-call seam instead of spinning
    /// in <c>IDLE</c> (0o24670).
    /// <para><b>What these tests measure</b></para>
    /// The re-arming write to <c>X5ACT</c> (extension block byte offset 0x0A) is the decisive
    /// observable: it is exactly what SINTRAN is waiting to see and exactly what never happens live.
    /// So the memory is wrapped in a recorder and the question is simply "did anything write 1 to
    /// that halfword". Reported, not asserted, because entering a routine mid-flow cannot prove the
    /// negative - only a positive result carries information here.
    /// <para><b>READ THIS BEFORE CONCLUDING ANYTHING FROM A "NO WRITE" ROW</b></para>
    /// <c>CALL_END9</c> reports <c>reachedIDLE=False</c> here and that is a limitation of THIS BED,
    /// not a property of the machine. It stops at <c>0o17453</c>, which is <c>MSG_NEXTL2</c> - a
    /// step in the message QUEUE-WALK (<c>MSG_NEXTL</c> -&gt; <c>MSG_NEXTL2</c> -&gt;
    /// <c>MSG_NEXT</c>), not a terminus. The bed seeds one message and never terminates the chain
    /// with the <c>-1</c> sentinel, so the walk has nowhere to finish. The real answer tail reaches
    /// idle on BOTH of its exits, after <c>UNLOCK_QUE</c>:
    /// <code>
    /// 017434  JMP UNLOCK_QUE
    /// 017435  JMP IDLE          ; MSG_END_1 path
    /// 017451  JMP UNLOCK_QUE
    /// 017452  JMP IDLE          ; MSG_QUE_END1 path
    /// </code>
    /// So the exit ROUTE is not the defect. The defect is that the live seam sets
    /// <c>State.Stopped = 1</c>, so the CPU never ticks far enough to walk this tail at all.
    /// <para><b>AND THE QUEUE SENTINEL DID NOT RESCUE IT - THIS BED CANNOT SETTLE CALL_END9</b></para>
    /// The chain was then terminated properly (<c>LINK = -1</c> at <c>Message+0</c> plus the X500DF
    /// header), copying <c>MailboxIdleTests.BuildMailbox</c>. That fixed the <c>IDLE</c> row - it now
    /// reports <c>reachedIDLE=True</c> - and <c>CALL_END9</c> STILL stops at <c>0o17453</c> with no
    /// re-arm. That is the expected outcome, not a new mystery: <c>CALL_END9</c> is the exit of a
    /// monitor call and assumes a parked process context (its own message via <c>ADR_MESS</c>, the
    /// microcode return stack, the condition latches). Entering it cold supplies none of that.
    /// <para>
    /// This is the "microcode entry points are not interchangeable" rule biting again - the same one
    /// that made <c>MonParkEntryProbeTests</c> a non-experiment. <b>A cold <c>Mpc :=</c> cannot
    /// validate this path, so stop trying to.</b> What a unit bed CAN prove is the part above:
    /// <c>IDLE</c> consumes the doorbell and re-arms it. The rest has to be validated live, by
    /// letting the CPU keep running after the answer instead of stopping.
    /// </para>
    /// </remarks>
    [TestFixture]
    public class MonExitToIdleTests
    {
        /// <summary><c>CALL_END9</c> - the documented normal exit of a monitor call.</summary>
        private const int CallEnd9 = 0x179D;   // octal 013635

        /// <summary><c>SET_IDLE</c> - what CALL_END9 calls before the answer.</summary>
        private const int SetIdle = 0x1EDA;    // octal 017332

        /// <summary><c>IDLE</c> - the poll loop that reads and re-arms X5ACT.</summary>
        private const int Idle = 0x29B8;       // octal 024670

        private const uint ExtBlock = 0x1000;

        /// <summary>X500DF global queue header. This base is FIXED BY THE CONTROL-STORE IMAGE -
        /// LOCK_QUE reaches it through the EXUC constant-word trick on <c>START_MESS</c> (CS 000026),
        /// not through any SRF cell, so it cannot be moved.</summary>
        private const uint HeaderBase = 0x2000;

        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;

        /// <summary>Extension-block byte offset of the X5ACT doorbell halfword.</summary>
        private const uint X5ActOffset = 0x0A;

        /// <summary>
        /// Records every guest write so the X5ACT re-arm can be seen, and passes everything else
        /// straight through.
        /// </summary>
        private sealed class RecordingMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;

            /// <summary>Every write, as (address, width, value).</summary>
            public readonly List<(uint Addr, int Width, uint Value)> Writes = new();

            public RecordingMemory(ArrayMicroMemory inner) { _inner = inner; }

            public uint Read(uint byteAddress, int byteWidth) => _inner.Read(byteAddress, byteWidth);

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                Writes.Add((byteAddress, byteWidth, value));
                _inner.Write(byteAddress, byteWidth, value);
            }
        }

        private static CpuND5000UC CreateRunner(out RecordingMemory mem)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            ArrayMicroMemory inner = new ArrayMicroMemory(1024 * 1024);
            mem = new RecordingMemory(inner);
            cpu.Memory = mem;

            // The comm block the idle/mailbox routines read, same values as MailboxIdleTests.
            cpu.Regs.Srf[0x40F] = ExtBlock;   // #CPUDF -> extension block
            cpu.Regs.Srf[0x402] = RingBase;   // FIFOB  -> X5FIF ring base
            cpu.Regs.Srf[0x401] = 8;          // X5MXF   ring capacity
            cpu.Regs.Srf[0x406] = 0;          // SYSPAR word 1

            mem.Write(ExtBlock + 0, 4, Message);
            // X5ACT = 0 -> WORK PENDING. This is the state SINTRAN leaves behind, and the state the
            // live machine never clears. If the microcode reaches IDLE it must re-arm this to 1.
            mem.Write(ExtBlock + X5ActOffset, 2, 0);

            // X500DF global queue header: X5SEM word@+0 = 0 (queue lock free), X5HEN HW@+6 = 0,
            // X5FYL HW@+8 = 0, X5MXF HW@+10 = ring capacity. Values from the known-good bed in
            // MailboxIdleTests.BuildMailbox.
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // THE MESSAGE'S LINK = -1, THE END-OF-CHAIN SENTINEL. Omitting this is what made the
            // first version of this fixture report "CALL_END9 never reaches IDLE": the answer tail
            // walks the message queue (MSG_NEXTL -> MSG_NEXTL2 -> MSG_NEXT) and, with no terminator,
            // the walk had nowhere to finish, so the run was still walking when the budget expired.
            // That was the BED, not the machine - the store jumps to IDLE at 017435 and 017452.
            mem.Write(Message + 0, 4, 0xFFFFFFFF);

            return cpu;
        }

        /// <summary>
        /// Enters one address and reports where it went and whether it re-armed the doorbell.
        /// </summary>
        /// <param name="entry">Control-store address to enter at.</param>
        /// <param name="name">Label, for the report.</param>
        private static void ProbeExit(int entry, string name)
        {
            CpuND5000UC cpu = CreateRunner(out RecordingMemory mem);
            int writesBefore = mem.Writes.Count;
            cpu.State.Mpc = (ushort)entry;

            bool reachedSetIdle = false, reachedIdle = false;
            int sameMpc = 0;
            ushort prev = cpu.State.Mpc;
            string stop = "ran the budget";

            for (int t = 0; t < 4000; t++)
            {
                try { cpu.Tick(); }
                catch (System.Exception ex) { stop = "threw: " + ex.Message; break; }

                ushort m = cpu.State.Mpc;
                sameMpc = m == prev ? sameMpc + 1 : 1;
                prev = m;

                if (m == SetIdle) reachedSetIdle = true;
                if (m == Idle) reachedIdle = true;

                MicroOutcome outcome = MicrocodeOutcomes.Classify(m, sameMpc);
                if (outcome == MicroOutcome.SelfLoopHang || outcome == MicroOutcome.Fatal)
                {
                    stop = $"{outcome} at {MicrocodeOutcomes.LabelFor(m)}";
                    break;
                }
            }

            // The decisive observable: did anything write a NON-ZERO value to X5ACT?
            string rearm = "NO WRITE to X5ACT";
            for (int i = writesBefore; i < mem.Writes.Count; i++)
            {
                if (mem.Writes[i].Addr == ExtBlock + X5ActOffset)
                {
                    rearm = $"X5ACT := 0x{mem.Writes[i].Value:X4}";
                }
            }

            TestContext.Out.WriteLine(
                $"{name,-10} entry=0o{System.Convert.ToString(entry, 8),-8} "
                + $"reachedSET_IDLE={reachedSetIdle} reachedIDLE={reachedIdle} "
                + $"finalMpc=0o{System.Convert.ToString(cpu.State.Mpc, 8)} [{stop}] -> {rearm}");
        }

        /// <summary>
        /// Reports, for each candidate monitor-call exit, whether it reaches the idle poll and
        /// re-arms the doorbell that SINTRAN is waiting on.
        /// </summary>
        [Test]
        public void MonitorCallExits_ReportWhetherTheyReachIdleAndRearmTheDoorbell()
        {
            ProbeExit(CallEnd9, "CALL_END9");
            ProbeExit(SetIdle, "SET_IDLE");
            ProbeExit(Idle, "IDLE");
        }

        /// <summary>
        /// The control: entering <c>IDLE</c> with the doorbell already rung must re-arm it. If this
        /// does NOT re-arm, the bed is wrong and nothing else in this fixture means anything.
        /// </summary>
        /// <remarks>
        /// This is the guard that keeps the fixture honest. Without a known-good positive case, a
        /// row of "NO WRITE to X5ACT" results would be indistinguishable from a broken harness -
        /// which is exactly the mistake that produced the retracted "all five entries die
        /// identically" finding.
        /// </remarks>
        [Test]
        public void Idle_WithWorkPending_RearmsTheDoorbell()
        {
            CpuND5000UC cpu = CreateRunner(out RecordingMemory mem);
            cpu.State.Mpc = Idle;

            bool rearmed = false;
            for (int t = 0; t < 4000 && !rearmed; t++)
            {
                try { cpu.Tick(); }
                catch (System.Exception) { break; }

                for (int i = 0; i < mem.Writes.Count; i++)
                {
                    if (mem.Writes[i].Addr == ExtBlock + X5ActOffset && mem.Writes[i].Value != 0)
                    {
                        rearmed = true;
                        break;
                    }
                }
            }

            uint x5act = mem.Read(ExtBlock + X5ActOffset, 2);
            TestContext.Out.WriteLine(
                $"control: entered IDLE with X5ACT=0 -> rearmWriteSeen={rearmed} finalX5ACT=0x{x5act:X4}");

            Assert.That(rearmed, Is.True,
                "IDLE must consume the doorbell and re-arm X5ACT - if this fails the bed is wrong, "
                + "not the machine, and every other result in this fixture is meaningless");
        }
    }
}
