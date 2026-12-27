//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Drives the REAL B30 mailbox servicer: IDLE poll on X5ACT, ACTIVATE chain walk from
    /// X5BEX, MICFU dispatch, and the 3RMICV (MICFU 01) version-read answer - against a
    /// hand-built mailbox in plain memory, with the stub ACCP observing the doorbell.
    /// </summary>
    /// <remarks>
    /// Layout per the decoded model (MAILBOX-MICROCODE-PSEUDOCODE.md sections 3.1a/3.10 +
    /// the O1 activation contract): srf[0o2017] = per-CPU extension-block base; block
    /// halfword 5 = X5ACT (IDLE spins while NONZERO, 0 = work); block word 0 = X5BEX chain
    /// head (message address, -1 = empty). Message offsets in halfwords: LINK@0 (word),
    /// N5STA@2, X5CPU@4, X5ACT@5, MICFU@6. 3RMICV answers version into HW7 and CPUPAR
    /// into HW10, sets N5STA := 3 and rings the doorbell.
    /// Address units (byte vs halfword vs word cells) are being pinned empirically here -
    /// this test IS the calibration instrument.
    /// </remarks>
    [TestFixture]
    public class MailboxIdleTests
    {
        private const int IdleAddress = 0x29B8;   // octal 024670
        private const uint ExtBlock = 0x1000;     // extension block byte address
        private const uint HeaderBase = 0x2000;   // X500DF global header - FIXED by the image:
                                                  // the START_MESS constant word (CS 000026)
                                                  // bakes LARG 0o20000 = byte 0x2000
        private const uint Message = 0x2800;      // message byte address
        private const uint RingBase = 0x3000;     // X5FIF ring byte address (srf 0o2002)

        /// <summary>
        /// Exploratory end-to-end mailbox cycle: IDLE finds work, walks to the message,
        /// dispatches MICFU 01 (3RMICV) and answers it. Any unimplemented feature throws
        /// with the mnemonic - the failure message is the work list.
        /// </summary>
        [Test]
        public void Idle_Activate_Rmicv_AnswersVersionMessage()
        {
            // Seeded through the shared builder so this test and the N5STA-discrimination
            // cases below cannot drift apart: one mailbox layout, one place to fix it.
            BuildMailbox(N5STA_MSGN500, MICFU_3RMICV,
                out CpuND5000UC cpu, out ArrayMicroMemory mem,
                out WriteTracingMemory traced, out StubAccpController stub);

            // Run the FULL cycle: answer (N5STA=3), GIVEINT doorbell frame (0x8001 with an
            // empty SYSPAR), ring insert, and return to the IDLE poll loop.
            bool answered = false;
            try
            {
                for (int tick = 0; tick < 40000; tick++)
                {
                    cpu.Tick();
                    if (mem.Read(Message + 4, 2) == 3 && ContainsToAccp(stub, 0x8001)
                        && cpu.State.Mpc >= 0x29B8 && cpu.State.Mpc <= 0x29D3)
                    {
                        answered = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                DumpDiagnostics(cpu, mem, stub);
                for (int i = 0; i < traced.Writes.Count; i++)
                {
                    TestContext.Out.WriteLine("W: " + traced.Writes[i]);
                }
                Assert.Fail($"Mailbox path failed at CS {Convert.ToString(cpu.State.Mpc, 8)}: {ex.GetType().Name}: {ex.Message}");
            }

            DumpDiagnostics(cpu, mem, stub);

            // 3RMICV answer: version halfword (0x2E9A for B30) into message HW7 (byte 14),
            // N5STA := 3 (ANSWER) at HW2 (byte 4), doorbell frame to the ACCP.
            Assert.That(answered, Is.True, "full cycle: answer + doorbell + return to IDLE");
            Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(3u), "N5STA must be ANSWER");
            Assert.That(mem.Read(Message + 14, 2), Is.EqualTo(0x2E9Au), "version halfword in HW7");
            Assert.That(mem.Read(Message, 4), Is.EqualTo(0xFFFFFFFFu), "LINK sentinel untouched");
            Assert.That(mem.Read(RingBase, 4), Is.EqualTo(Message), "X5FIF slot 0 := answered message");
            Assert.That(mem.Read(HeaderBase + 8, 2), Is.EqualTo(1u), "X5FYL advanced to 1");
        }

        /// <summary>
        /// Diagnostic wrapper: records every memory write with the issuing CS address.
        /// </summary>

        // ---------------------------------------------------------------------------------
        // N5STA discrimination - does the REAL B30 skip a node parked in an ND-100 swapper
        // state? Named constants because a bare 6 in a test body is unreadable and, worse,
        // reads as if it belonged to the ND-500 lifecycle when it does not.
        // ---------------------------------------------------------------------------------

        /// <summary>
        /// ND-500 lifecycle: a message addressed to the ND-500 and ready to service.
        /// </summary>
        private const uint N5STA_MSGN500 = 1;

        /// <summary>
        /// ND-500 lifecycle: the microcode's answer.
        /// </summary>
        private const uint N5STA_ANSWER = 3;

        /// <summary>
        /// ND-100-side swapper state SWPPI - a message posted TO the swapper.
        /// </summary>
        private const uint N5STA_SWPPING = 6;

        /// <summary>
        /// ND-100-side swapper state PSWWA - the swapper's own parked marker.
        /// </summary>
        private const uint N5STA_PSWWAIT = 7;

        /// <summary>
        /// MICFU 1 = 3RMICV, the version read the microcode is known to answer.
        /// </summary>
        private const uint MICFU_3RMICV = 1;

        /// <summary>
        /// MICFU 5 = 3SWMESS, the swapper message (3SWME=000005 in N500-SYMBOLS.SYMB).
        /// </summary>
        private const uint MICFU_3SWMESS = 5;

        /// <summary>
        /// Control-store address of the scan's decision word, MSG_LINK1 at octal 15143.
        /// </summary>
        private const int Msg_Link1 = 0x1A63;

        /// <summary>
        /// Tick budget. The positive case proves it is large enough, so a negative result
        /// cannot quietly be an impatient one.
        /// </summary>
        private const int TickBudget = 40000;

        /// <summary>
        /// The REAL B30 mailbox scan services a queue node ONLY when its <c>N5STA</c> is
        /// <c>MSGN500(1)</c>, and leaves a node parked in an ND-100 swapper state untouched.
        /// </summary>
        /// <param name="n5sta">
        /// Status to seed into the node's <c>N5STA</c> field.
        /// </param>
        /// <param name="micfu">
        /// Function code to seed into the node's <c>MICFU</c> field.
        /// </param>
        /// <param name="expectServiced">
        /// True when the microcode must answer the node, false when it must leave it alone.
        /// </param>
        /// <remarks>
        /// <para><b>What this pins down, and why it needed a test</b></para>
        /// A live octobus run parks a <c>3SWMESS</c> node at <c>SWPPING(6)</c> and never
        /// services it, which is why <c>place-domain</c> stalls. The obvious-looking repair is
        /// to make our servicer answer MICFU 5. This test says that repair would be WRONG: the
        /// real hardware does not answer it either, so ignoring it is CORRECT behaviour and the
        /// defect is elsewhere. Evidence: standoffs 185-190 in
        /// <c>OCTOBUS-SWAPPER-STANDOFF-2026-08-28.md</c>.
        ///
        /// <para><b>Why a negative alone would be worthless</b></para>
        /// "The node was not serviced" is unfalsifiable on its own - a harness that never
        /// started, a budget that was too small, and a microcode that deliberately skipped all
        /// look identical from outside. Two guards make it mean something:
        ///  - the <c>MSGN500</c> case runs the SAME harness and the SAME budget and must be
        ///    answered, so a silent no-op harness fails loudly instead of passing every case.
        ///  - every case asserts the scan actually EXECUTED its decision word <c>MSG_LINK1</c>
        ///    (octal 15143), so "it skipped the node" can never be confused with "it never
        ///    looked at the node".
        ///
        /// <para><b>Untouched, not merely unanswered</b></para>
        /// The negative cases assert <c>N5STA</c> AND <c>MICFU</c> still hold their seeded
        /// values. That separates "skipped" from "consumed and then not answered", which are
        /// different bugs needing different fixes.
        /// </remarks>
        [TestCase(N5STA_MSGN500, MICFU_3RMICV, true,
            TestName = "MailboxScan_MSGN500_with_3RMICV_IS_serviced_positive_control")]
        [TestCase(N5STA_SWPPING, MICFU_3SWMESS, false,
            TestName = "MailboxScan_SWPPING_with_3SWMESS_is_SKIPPED_the_measured_stall")]
        [TestCase(N5STA_SWPPING, MICFU_3RMICV, false,
            TestName = "MailboxScan_SWPPING_wins_over_an_otherwise_serviceable_MICFU")]
        [TestCase(N5STA_PSWWAIT, MICFU_3SWMESS, false,
            TestName = "MailboxScan_PSWWAIT_is_skipped_too")]
        public void MailboxScan_ServicesOnlyMsgn500Nodes(uint n5sta, uint micfu, bool expectServiced)
        {
            BuildMailbox(n5sta, micfu,
                out CpuND5000UC cpu, out ArrayMicroMemory mem,
                out WriteTracingMemory traced, out StubAccpController stub);

            bool reachedDecisionWord = false;
            bool answered = false;

            try
            {
                for (int tick = 0; tick < TickBudget; tick++)
                {
                    // Sampled BEFORE the tick: State.Mpc is the word about to execute.
                    if (cpu.State.Mpc == Msg_Link1)
                    {
                        reachedDecisionWord = true;
                    }

                    cpu.Tick();

                    if (mem.Read(Message + 4, 2) == N5STA_ANSWER)
                    {
                        answered = true;
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                DumpDiagnostics(cpu, mem, stub);
                for (int i = 0; i < traced.Writes.Count; i++)
                {
                    TestContext.Out.WriteLine("W: " + traced.Writes[i]);
                }
                Assert.Fail("Mailbox scan threw at CS "
                    + Convert.ToString(cpu.State.Mpc, 8) + ": "
                    + ex.GetType().Name + ": " + ex.Message);
            }

            DumpDiagnostics(cpu, mem, stub);

            // THE GUARD THAT MAKES A NEGATIVE MEAN ANYTHING: the scan must have reached the
            // word that tests N5STA. Without it, "not serviced" could be "never ran".
            Assert.That(reachedDecisionWord, Is.True,
                "MSG_LINK1 (octal 15143) never executed - the scan never inspected the node, "
                + "so this run says nothing about what it decides");

            if (expectServiced)
            {
                Assert.That(answered, Is.True,
                    "an MSGN500 node must be answered - if this fails, the harness or the tick "
                    + "budget is broken and the negative cases prove nothing");
                Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(N5STA_ANSWER),
                    "N5STA must be ANSWER(3)");
            }
            else
            {
                Assert.That(answered, Is.False, "a node not in MSGN500 must not be answered");
                // Untouched, not merely unanswered - those are different bugs.
                Assert.That(mem.Read(Message + 4, 2), Is.EqualTo(n5sta),
                    "N5STA must be left exactly as posted");
                Assert.That(mem.Read(Message + 12, 2), Is.EqualTo(micfu),
                    "MICFU must be left exactly as posted");
            }
        }

        /// <summary>
        /// The scan's decision word really does carry the immediate <c>1</c>, read from the
        /// loaded control store rather than from a rendered listing.
        /// </summary>
        /// <remarks>
        /// Guards the claim the discrimination test rests on, and fails loudly if the
        /// control-store image is ever swapped for another generation. Its neighbours carry
        /// zero in that field, which is what makes the constant specific to this word rather
        /// than a coincidence. Rendered microcode listings mis-render the MARG/ORCON overlay,
        /// so this reads the RAW word.
        /// </remarks>
        [Test]
        public void MailboxScan_DecisionWord_ComparesAgainstMsgn500()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            Assert.That(cpu.Cs.Lo[Msg_Link1] & 0xFFFF, Is.EqualTo((ulong)N5STA_MSGN500),
                "MSG_LINK1 (octal 15143) must hold the immediate 1 that N5STA is tested against");
            Assert.That(cpu.Cs.Lo[Msg_Link1 - 1] & 0xFFFF, Is.EqualTo(0UL),
                "the preceding word must not carry it - the constant is specific to MSG_LINK1");
            Assert.That(cpu.Cs.Lo[Msg_Link1 + 1] & 0xFFFF, Is.EqualTo(0UL),
                "nor the following word");
        }

        /// <summary>
        /// Builds the calibrated mailbox this fixture uses and seeds ONE message with the given
        /// status and function code.
        /// </summary>
        /// <param name="n5sta">
        /// Value for the node's <c>N5STA</c> field (halfword 2).
        /// </param>
        /// <param name="micfu">
        /// Value for the node's <c>MICFU</c> field (halfword 6).
        /// </param>
        /// <param name="cpu">
        /// Receives the CPU with the real B30 control store loaded and MPC at the IDLE poll.
        /// </param>
        /// <param name="mem">
        /// Receives the backing memory, for reading the node back after the run.
        /// </param>
        /// <param name="traced">
        /// Receives the write-recording wrapper, dumped only when a run throws.
        /// </param>
        /// <param name="stub">
        /// Receives the stub ACCP that observes the doorbell.
        /// </param>
        private static void BuildMailbox(
            uint n5sta,
            uint micfu,
            out CpuND5000UC cpu,
            out ArrayMicroMemory mem,
            out WriteTracingMemory traced,
            out StubAccpController stub)
        {
            cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            mem = new ArrayMicroMemory(256 * 1024);
            traced = new WriteTracingMemory(mem, cpu);
            cpu.Memory = traced;
            stub = new StubAccpController(cpu.Regs.Access);

            // srf comm block: #CPUDF (srf 0o2017) points at the extension block; FIFOB
            // (srf 0o2002) holds the X5FIF ring base; SYSPAR word 1 (srf 0o2006) = 0.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            // srf 0o2001 caches the ring capacity (X5MXF) - GIVEINT's FYL wrap-check reads it
            // via RF2 after ADR_FIFOB's RF2D post-decrement (empirically pinned: zero here
            // wraps X5FYL to 0 on every insert).
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            // Extension block: X5BEX (word 0) = message address; X5ACT (halfword 5, byte
            // offset 0x0A) = 0 -> work available.
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);

            // X500DF global header at the image-baked START_MESS base (0x2000): X5SEM
            // word@+0 = 0 (queue lock free), X5HEN HW@+6 = 0, X5FYL HW@+8 = 0, X5MXF
            // HW@+10 = ring capacity. LOCK_QUE reaches this base via the EXUC constant-word
            // trick on START_MESS (CS 000026), NOT via any srf cell.
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // The message: LINK = -1 (end of chain), then the two fields under test.
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, n5sta);
            mem.Write(Message + 12, 2, micfu);

            cpu.State.Mpc = IdleAddress;
        }

        private sealed class WriteTracingMemory : IMicroMemory
        {
            private readonly ArrayMicroMemory _inner;
            private readonly CpuND5000UC _cpu;

            public readonly System.Collections.Generic.List<string> Writes =
                new System.Collections.Generic.List<string>();

            public WriteTracingMemory(ArrayMicroMemory inner, CpuND5000UC cpu)
            {
                _inner = inner;
                _cpu = cpu;
            }

            public uint Read(uint byteAddress, int byteWidth)
            {
                return _inner.Read(byteAddress, byteWidth);
            }

            public void Write(uint byteAddress, int byteWidth, uint value)
            {
                Writes.Add(
                    $"CS {Convert.ToString(_cpu.State.Mpc, 8)}: [{byteAddress:X8}] w{byteWidth} := {value:X8}");
                _inner.Write(byteAddress, byteWidth, value);
            }
        }

        private static bool ContainsToAccp(StubAccpController stub, uint value)
        {
            for (int i = 0; i < stub.Log.Count; i++)
            {
                if (stub.Log[i].Direction == AccpDirection.ToAccp && stub.Log[i].Value == value)
                {
                    return true;
                }
            }
            return false;
        }

        private static void DumpDiagnostics(CpuND5000UC cpu, ArrayMicroMemory mem, StubAccpController stub)
        {
            TestContext.Out.WriteLine($"Final Mpc={Convert.ToString(cpu.State.Mpc, 8)}");
            TestContext.Out.WriteLine($"Ext block: X5BEX={mem.Read(ExtBlock, 4):X8} X5ACT={mem.Read(ExtBlock + 0x0A, 2):X4}");
            TestContext.Out.WriteLine(
                $"Message: LINK={mem.Read(Message, 4):X8} N5STA={mem.Read(Message + 4, 2):X4} MICFU={mem.Read(Message + 12, 2):X4} HW7={mem.Read(Message + 14, 2):X4} HW10={mem.Read(Message + 20, 2):X4}");
            TestContext.Out.WriteLine($"MicVect={cpu.Regs.MicVect:X8} Rfa1={cpu.Regs.Rfa1:X4} Rfa2={cpu.Regs.Rfa2:X4}");
            TestContext.Out.WriteLine(
                $"LatchedEa={cpu.Regs.LatchedEa:X8} EA0={cpu.Regs.Ea[0]:X8} EA1={cpu.Regs.Ea[1]:X8} EA2={cpu.Regs.Ea[2]:X8} EA3={cpu.Regs.Ea[3]:X8}");
            for (int i = 0; i < stub.Log.Count; i++)
            {
                TestContext.Out.WriteLine($"  {stub.Log[i].Direction} {stub.Log[i].Value:X8}");
            }
        }
    }
}
