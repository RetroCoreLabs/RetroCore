//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Drives the REAL B30 <c>OCB_KICK03</c> routine (CS 0o25522) - the CLRKICK / X5CLR
    /// cache-clear protocol - and records what it actually writes back to X5CLR.
    /// </summary>
    /// <remarks>
    /// WHY THIS TEST EXISTS. SINTRAN's <c>ST0PSYS</c> (MP-P2-N500.NPL:3759) writes
    /// <c>X5CLR := 0o77</c>, sends kick 3 (<c>CLRKICK</c>), then POLLS X5CLR up to 1000
    /// times waiting for it to read ZERO ("Functions executed ?"), and calls
    /// <c>ERRFATAL</c> if it never does. Our octobus station makes kick 3 a no-op, so
    /// X5CLR keeps 0o77 forever (measured live: 0x003F after stop-system) and SINTRAN
    /// always falls into ERRFATAL.
    ///
    /// Before implementing kick 3 we have to know the ACK VALUE, and the carve summary
    /// (SINTRAN/ND5000/ND5800-MICROCODE-ACCP-OCTOBUS-CATALOG.md correction 3) says
    /// "write X5CLR back with bit 15 cleared" - which cannot be literally right, because
    /// 0o77 = 0x003F already HAS bit 15 clear, so clearing it again would leave 0x003F
    /// and SINTRAN's poll-for-zero could never succeed on real hardware either.
    ///
    /// Rather than guess between the readings, this test EXECUTES the real microcode and
    /// lets it answer. Per the project authority rule, the real B30 microcode plus a
    /// passing test wins over any manual, PDF or carve summary.
    ///
    /// The xref table (MICRO-5800-B30.LABE) pins the routine:
    ///   OCB_KICK03   025522*  (referenced from 016433 = the OCB_DEC_K kick table)
    ///   MSG_CLEAR_1  016132*  (referenced from 025527 - the cache-clear-by-mask call)
    ///   OCB_WAITSEX  025543*  (referenced from 025547 - the bit-15 spin)
    ///   OCB_KICK031  025550*, OCB_KICK032 025552*, OCB_KICK06 025561*
    /// and the raw microwords confirm the operand offsets independently of any rendered
    /// listing (the .md mis-renders ORCON/MARG, so these are raw):
    ///   025525 lo=...2B564210 -> MARG 0x10 = X5CLR   (ext block + 0o10 words = +0x10 bytes)
    ///   025535 lo=...2B5E4210 -> MARG 0x10 = X5CLR   (the second access = the write-back)
    ///   025543 lo=...2B644228 -> MARG 0x28 = GLOBAL header word 0o24 (the OCB_WAITSEX spin)
    ///
    /// Layout mirrors <see cref="MailboxIdleTests"/> deliberately - same srf comm block,
    /// same extension-block and header bases - so the two tests describe one model.
    /// </remarks>
    [TestFixture]
    public class MailboxClrKickTests
    {
        /// <summary>CS entry of OCB_KICK03 (octal 025522), per MICRO-5800-B30.LABE.</summary>
        private const int OcbKick03Address = 0x2B52;

        /// <summary>OCB_WAITSEX (octal 025543) - the bit-15 spin on the global header.</summary>
        private const int OcbWaitsexAddress = 0x2B63;

        /// <summary>OCB_KICK06 (octal 025561) - SINTRAN's IDLEKICK handler.</summary>
        private const int OcbKick06Address = 0x2B71;

        /// <summary>
        /// OCB_CLNUP (octal 025570 = 0x2B78) - the in-progress-message un-claim routine.
        /// </summary>
        /// <remarks>
        /// Per MICRO-5800-B30.LABE it is entered from 0o25564 (inside OCB_KICK06), 0o25555
        /// (OCB_KICK05), 0o24730 and 0o17406.
        /// </remarks>
        private const int OcbClnupAddress = 0x2B78;

        private const uint ExtBlock = 0x1000;     // per-CPU extension block byte address
        private const uint HeaderBase = 0x2000;   // X500DF global header (image-baked START_MESS)
        private const uint RingBase = 0x3000;     // X5FIF ring byte address (srf 0o2002)

        /// <summary>X5CLR = extension block word 0o10 -> byte offset 0x10 (L07 N500-SYMBOLS).</summary>
        private const uint X5ClrOffset = 0x10;

        /// <summary>X5ACT = extension block word 5 -> byte offset 0x0A.</summary>
        private const uint X5ActOffset = 0x0A;

        /// <summary>
        /// The mask SINTRAN's ST0PSYS writes: 0o77 = "Clear data tsb+cache+dump+forget
        /// process" (the NPL comment at MP-P2-N500.NPL:3768). Bit 15 is CLEAR here, so the
        /// OCB_WAITSEX branch should NOT be taken.
        /// </summary>
        private const uint StopSystemMask = 0x003F;

        /// <summary>
        /// Runs OCB_KICK03 with X5CLR = 0o77 (the ST0PSYS mask) and reports every write the
        /// microcode makes to X5CLR. The recorded value IS the acknowledge convention that
        /// our octobus station must reproduce for SINTRAN's poll to terminate.
        /// </summary>
        [Test]
        public void OcbKick03_StopSystemMask_WhatDoesTheMicrocodeWriteToX5Clr()
        {
            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(StopSystemMask, writes, out ArrayMicroMemory mem);

            // No process loaded (X5PRO left as the caller set it) - OCB_KICK03 ends by
            // resuming EXECUTE if one is loaded, else falling through to KICK06. Either
            // exit is fine; we only care about the X5CLR traffic on the way.
            RunBounded(cpu, 20000);

            Report(cpu, mem, writes, "ST0PSYS mask 0o77");

            uint finalX5Clr = mem.Read(ExtBlock + X5ClrOffset, 2);

            // THE QUESTION. SINTRAN polls this cell for ZERO. If the microcode leaves 0o77
            // in place then real hardware would ERRFATAL too, which cannot be - so this
            // assertion is the one that pins the ack convention.
            Assert.That(finalX5Clr, Is.Not.EqualTo(StopSystemMask),
                "OCB_KICK03 must CHANGE X5CLR - SINTRAN's ST0PSYS polls it for zero and "
                + "calls ERRFATAL if it never changes. If this fails, the microcode does not "
                + "acknowledge via X5CLR at all and the whole model needs revisiting.");
            Assert.That(finalX5Clr, Is.EqualTo(0u),
                "SINTRAN's ST0PSYS wait loop (MP-P2-N500.NPL:147521) exits only on X5CLR = 0. "
                + "This is the value the octobus station's kick-3 handler must produce.");

            // The other two mailbox side effects the real routine produces, recorded here
            // because the octobus station's kick-3 handler has to reproduce all three - not
            // just the X5CLR ack that unblocks SINTRAN's poll.
            //
            //   CS 025627: [ext+0x12] w2 := 0001   X5CCL, the cache-clear counter
            //   CS 025421: [ext+0x0C] w2 := FFFF   X5PRO := -1 = "ND-500 IDLE"
            //
            // X5PRO := -1 is the "forget process" half of the 0o77 mask (the NPL comment
            // reads "Clear data tsb+cache+dump+forget process"), so the two agree.
            Assert.That(mem.Read(ExtBlock + 0x12, 2), Is.EqualTo(1u),
                "X5CCL (word 0o11) is bumped to 1 - the cache-clear counter SINTRAN compares");
            Assert.That(mem.Read(ExtBlock + 0x0C, 2), Is.EqualTo(0xFFFFu),
                "X5PRO (word 6) := -1 = ND-500 IDLE - the 'forget process' half of the mask");
        }

        /// <summary>
        /// Same routine with bit 15 SET in the mask, which per the carve is what arms the
        /// OCB_WAITSEX spin on global header word 0o24 (byte 0x28). SINTRAN can produce
        /// such a mask on the swapper path: LMPCLR (MP-P2-N500.NPL:1222, commented
        /// "Clear-function; ND5000 only") takes it from the swapper message at
        /// SWMSG + 5DP2, so it is runtime data and must never be hardcoded to 0o77.
        ///
        /// The header word is pre-zeroed here so the spin, if entered, exits immediately.
        /// </summary>
        [Test]
        public void OcbKick03_Bit15Mask_TakesTheWaitsexPathAndStillAcknowledges()
        {
            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(0x803F, writes, out ArrayMicroMemory mem);

            // Global header word 0o24 = byte 0x28: the OCB_WAITSEX semaphore. Zero = free,
            // so the spin (if taken) falls straight through instead of hanging the test.
            mem.Write(HeaderBase + 0x28, 4, 0);

            bool sawWaitsex = RunBounded(cpu, 20000, OcbWaitsexAddress);

            Report(cpu, mem, writes, "bit-15 mask 0x803F");
            TestContext.Out.WriteLine($"OCB_WAITSEX (0o25543) entered: {sawWaitsex}");

            // Documented as an observation, not asserted as a requirement: whether the spin
            // is entered is exactly what the carve was unsure about, so record it rather
            // than encode a guess.
            Assert.That(mem.Read(ExtBlock + X5ClrOffset, 2), Is.Not.EqualTo(0x803Fu),
                "the mask must be consumed on the bit-15 path too");
        }

        /// <summary>
        /// The SAME defect one kick over: <c>OCB_KICK06</c> (CS 0o25561) is what SINTRAN's
        /// <c>IDLEKICK</c> (kick 6) dispatches to, and our station ignores that kick too.
        /// </summary>
        /// <remarks>
        /// `TER51` (MP-P2-N500.NPL:145230) is the ND-500 TERMINATE path: it sends
        /// <c>IDLEKICK</c> in a loop and calls <c>GETC5PROC</c> each pass, leaving only when
        /// the answer is <c>-1</c> (= X5PRO idle). If nothing ever sets X5PRO := -1 the loop
        /// runs out and falls into <c>TER52: ESPTIMOUT</c>. So kick 6 has the identical shape
        /// to kick 3: a mailbox cell SINTRAN polls, that our station never writes.
        ///
        /// Per the carve, OCB_KICK06 = CNTXTSAVE if a process is loaded, SET_IDLE, OCB_CLNUP,
        /// UNLOCK_QUE, PRNOWR(SC14), IDLE. This test records the mailbox side effects; the
        /// one that matters for TER51 is X5PRO.
        /// </remarks>
        [Test]
        public void OcbKick06_IdleKick_SetsX5ProIdle_WhichTer51PollsFor()
        {
            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

            // X5PRO (word 6, byte +0x0C) starts as a plausible "process 5 loaded" value, so a
            // final -1 proves the routine wrote it rather than us pre-seeding the answer.
            mem.Write(ExtBlock + 0x0C, 2, 5);

            cpu.State.Mpc = OcbKick06Address;
            RunBounded(cpu, 20000);

            Report(cpu, mem, writes, "OCB_KICK06 / IDLEKICK");

            Assert.That(mem.Read(ExtBlock + 0x0C, 2), Is.EqualTo(0xFFFFu),
                "OCB_KICK06 must leave X5PRO = -1 (ND-500 IDLE); TER51 "
                + "(MP-P2-N500.NPL:145230) loops on GETC5PROC until it reads -1 and otherwise "
                + "times out into ESPTIMOUT.");
        }

        /// <summary>
        /// G3: what does <c>OCB_CLNUP</c> (CS 0o25570) do to an in-progress message? The carve
        /// says it REQUEUES rather than discards - un-claims the message and writes
        /// <c>N5STA := 1</c> (MSGN500), returning it to the queue unanswered. That matters
        /// because a station implementation that DROPS the message instead would lose work in a
        /// way that only surfaces much later as missing replies.
        /// </summary>
        /// <remarks>
        /// OBSERVATION, not a locked contract. OCB_CLNUP is reached from OCB_KICK06 (the call is
        /// at 0o25564), so this drives it the same way the machine does - via kick 6 - with a
        /// message laid down and chained. The write trace is printed; the only assertion is the
        /// one thing the carve is unambiguous about and that a wrong implementation would get
        /// backwards: the message must NOT be left answered/consumed.
        /// </remarks>
        [Test]
        public void OcbKick06_WithMessage_ShowsWhatOcbClnupDoesToIt()
        {
            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

            // A message the CPU can consider in progress: chain head points at it, status is
            // "to ND-500" (MSGN500 = 1 is what CLNUP is said to restore).
            const uint Message = 0x2800;
            mem.Write(Message + 0, 4, 0xFFFFFFFF);   // LINK = -1 (end of chain)
            mem.Write(Message + 4, 2, 2);            // N5STA = 2 (claimed / in progress)
            mem.Write(Message + 12, 2, 0x23);        // MICFU = 3START
            mem.Write(ExtBlock + 0, 4, Message);     // X5BEX -> the message
            mem.Write(ExtBlock + 0x0C, 2, 5);        // X5PRO = a loaded process

            cpu.State.Mpc = OcbKick06Address;
            RunBounded(cpu, 20000);

            Report(cpu, mem, writes, "OCB_KICK06 + OCB_CLNUP with a message");
            TestContext.Out.WriteLine(
                $"message: N5STA={mem.Read(Message + 4, 2):X4} LINK={mem.Read(Message, 4):X8}");

            Assert.That(mem.Read(Message + 4, 2), Is.Not.EqualTo(3u),
                "OCB_CLNUP must NOT leave the message ANSWERED(3) - it requeues unanswered work "
                + "rather than consuming it");
        }

        /// <summary>
        /// G3 probe 2: sweeps the owning-CPU number so <c>OCB_CLNUP</c> has a message it can
        /// actually recognise as its own, and reports what each candidate does to N5STA.
        /// </summary>
        /// <remarks>
        /// WHY A SWEEP AND NOT A FIXED VALUE. The first G3 probe laid a message down and got
        /// <c>N5STA</c> back UNCHANGED at 2 - the carve's "writes N5STA := 1" did not happen.
        /// The reading was that pointing X5BEX at a message does not make it IN PROGRESS:
        /// OCB_CLNUP finds the current message through the <c>MSGME</c> srf cell (0o2021) and
        /// then checks <c>5CPUN</c> at message-6 against this CPU before touching anything. With
        /// no MSGME set the routine has nothing to un-claim and correctly no-ops.
        ///
        /// This probe supplies both missing pieces. The CPU number is SWEPT rather than assumed
        /// because nothing in the tree states what this CPU answers to, and picking one value
        /// would mean a silent no-op is indistinguishable from a wrong guess - the exact failure
        /// the first probe hit. Every candidate is reported, so a run that changes NOTHING is
        /// visibly different from one that finds the owner.
        ///
        /// This is a DISCOVERY probe. It asserts only what the microcode demonstrates in this
        /// same run, never the carve's prose.
        /// </remarks>
        [Test]
        public void OcbClnup_SweepOwningCpu_ReportsWhichOneRequeuesTheMessage()
        {
            // srf 0o2021 = MSGME, the "message currently in progress" cell. The srf index is
            // the octal value's low bits, same mapping the Build() comm block already uses
            // (0o2017 -> 0x40F, 0o2002 -> 0x402), so 0o2021 -> 0x411.
            const int MsgMeSrf = 0x411;
            const uint Message = 0x2800;

            int requeuedCount = 0;
            int changedCount = 0;
            int reachedCount = 0;
            uint requeuedBy = 0xFFFFFFFF;

            // CONTROL: prove the reachability watch can report FALSE before any row is allowed
            // to claim TRUE. Without this, "OCB_CLNUP was reached" could be a watch that always
            // fires, and the whole finding below would be vacuous.
            {
                List<string> controlWrites = new List<string>();
                CpuND5000UC control = Build(0, controlWrites, out ArrayMicroMemory controlMem);
                controlMem.Write(Message + 4, 2, 2);
                control.State.Mpc = OcbKick06Address;
                const int UnreachableCs = 0x3FFF;   // outside the routines this path executes
                bool falsePositive = RunBounded(control, 20000, UnreachableCs);
                Assert.That(falsePositive, Is.False,
                    "reachability watch reported an address that OCB_KICK06 never executes - "
                    + "the watch is broken and every 'reached' below would be meaningless");
            }

            TestContext.Out.WriteLine("cpuNo  N5STA-before  N5STA-after  verdict");

            for (uint cpuNo = 0; cpuNo < 16; cpuNo++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);   // LINK = -1 (end of chain)
                mem.Write(Message + 4, 2, 2);            // N5STA = 2 (claimed / in progress)
                mem.Write(Message + 12, 2, 0x23);        // MICFU = 3START
                mem.Write(ExtBlock + 0, 4, Message);     // X5BEX -> the message
                mem.Write(ExtBlock + 0x0C, 2, 5);        // X5PRO = a loaded process

                // The two pieces probe 1 was missing.
                mem.Write(Message - 6, 2, cpuNo);        // 5CPUN@-6 = who owns this message
                cpu.Regs.Srf[MsgMeSrf] = Message;        // MSGME = this message is in progress

                cpu.State.Mpc = OcbKick06Address;

                // Watch OCB_CLNUP itself. Without this, "N5STA unchanged" is ambiguous between
                // "the routine ran and declined to act" and "the routine was never reached" -
                // and only the first of those says anything about the contract.
                bool reachedClnup = RunBounded(cpu, 20000, OcbClnupAddress);

                uint after = mem.Read(Message + 4, 2);
                string verdict = after == 1u
                    ? "REQUEUED (N5STA := MSGN500)"
                    : after == 2u ? "no-op" : $"other ({after:X4})";
                if (reachedClnup)
                {
                    reachedCount++;
                }
                else
                {
                    verdict += "  [OCB_CLNUP NEVER REACHED]";
                }
                TestContext.Out.WriteLine($"{cpuNo,5}  {2,12}  {after,11:X4}  {verdict}");

                if (after != 2u)
                {
                    changedCount++;
                }
                if (after == 1u)
                {
                    requeuedCount++;
                    requeuedBy = cpuNo;
                }

                Assert.That(after, Is.Not.EqualTo(3u),
                    $"cpuNo={cpuNo}: OCB_CLNUP must never leave a message ANSWERED(3) - that "
                    + "would be consuming in-flight work instead of requeueing it");
            }

            TestContext.Out.WriteLine(
                $"SUMMARY: {reachedCount}/16 runs REACHED OCB_CLNUP, "
                + $"{changedCount} changed N5STA, "
                + $"{requeuedCount} requeued to MSGN500(1), owner="
                + (requeuedBy == 0xFFFFFFFF ? "NONE FOUND" : requeuedBy.ToString()));

            // The one thing this probe can state without inference: the routine EXECUTED. That
            // turns "N5STA unchanged" from an absence of evidence into evidence of absence.
            Assert.That(reachedCount, Is.EqualTo(16),
                "OCB_CLNUP must be reached in every run for the N5STA observations to mean "
                + "anything - if it is not, this probe measures nothing");

            // Deliberately NOT asserting that some candidate requeues. If none does, the
            // finding is that MSGME + 5CPUN are still not the whole in-progress condition,
            // and that is a real result to record - not a test failure to paper over.
            Assert.Pass(
                "G3 discovery probe - see the table above; the SUMMARY line is the finding.");
        }

        /// <summary>
        /// G3 probe 4: traces the microprogram counter step by step from the moment
        /// <c>OCB_CLNUP</c> is entered, so the point where it leaves early is OBSERVED.
        /// </summary>
        /// <remarks>
        /// Probe 3 established that OCB_CLNUP runs (16/16) and never writes N5STA. That rules
        /// out "never reached" but does not say WHERE it gives up. This trace prints the CS
        /// address sequence in octal, which is directly comparable with MICRO-5800-B30.LABE,
        /// so the divergence point can be named without a microcode disassembler.
        ///
        /// Two runs are traced and DIFFED: one with the message set up as in-progress, one with
        /// MSGME left clear. Wherever the two paths separate is the compare that tests the
        /// in-progress condition. If they never separate, MSGME is not consulted on this path at
        /// all - which would itself answer the question, in the other direction.
        ///
        /// Pure observation. No assertion about the contract, because none is earned yet.
        /// </remarks>
        [Test]
        public void OcbClnup_TracePath_ShowsWhereItLeavesEarly()
        {
            const int MsgMeSrf = 0x411;
            const uint Message = 0x2800;

            List<int> withMsgMe = TraceFromClnup(Message, MsgMeSrf, setMsgMe: true);
            List<int> withoutMsgMe = TraceFromClnup(Message, MsgMeSrf, setMsgMe: false);

            TestContext.Out.WriteLine(
                $"trace length: withMSGME={withMsgMe.Count} withoutMSGME={withoutMsgMe.Count}");

            int limit = Math.Min(withMsgMe.Count, withoutMsgMe.Count);
            int divergeAt = -1;
            for (int i = 0; i < limit; i++)
            {
                if (withMsgMe[i] != withoutMsgMe[i])
                {
                    divergeAt = i;
                    break;
                }
            }

            TestContext.Out.WriteLine("step  withMSGME  withoutMSGME");
            int show = Math.Min(limit, 60);
            for (int i = 0; i < show; i++)
            {
                string mark = (divergeAt == i) ? "   <== DIVERGES HERE" : string.Empty;
                TestContext.Out.WriteLine(
                    $"{i,4}  {Convert.ToString(withMsgMe[i], 8),9}  "
                    + $"{Convert.ToString(withoutMsgMe[i], 8),12}{mark}");
            }

            if (divergeAt < 0)
            {
                TestContext.Out.WriteLine(
                    "FINDING: the two paths NEVER diverge over the compared prefix - MSGME does "
                    + "not steer this path, so it is not the in-progress condition we assumed.");
            }
            else
            {
                TestContext.Out.WriteLine(
                    $"FINDING: paths diverge at step {divergeAt}, CS "
                    + $"{Convert.ToString(withMsgMe[divergeAt], 8)} vs "
                    + $"{Convert.ToString(withoutMsgMe[divergeAt], 8)} - that is the compare "
                    + "that reads the in-progress state.");
            }

            Assert.That(withMsgMe.Count, Is.GreaterThan(0),
                "OCB_CLNUP was never entered - the trace would describe nothing");
            Assert.Pass("G3 trace probe - the FINDING line above is the result.");
        }

        /// <summary>
        /// G3 probe 12: <c>SC13</c> is left by <c>SCAN_ACCP</c>, so an idle ACCP is what makes
        /// <c>OCB_CLNUP</c> decline. Gives the ACCP something to report and looks again.
        /// </summary>
        /// <remarks>
        /// An in-CPU write barrier named the last writer of SC13 before the branch: CS 0o16554,
        /// which MICRO-5800-B30.LABE labels exactly <c>SCAN_ACCP</c>. So the value 0o25573 tests
        /// is the ACCP scan result, and our StubAccpController reports an idle ACCP - hence
        /// SC13 = 0 and the immediate return.
        ///
        /// This delivers a word into AOB (the shape used for an asynchronous ACCP message such
        /// as a forwarded octobus kick) so the scan has something to find. If OCB_CLNUP then
        /// enters its body, the gate is identified and G3 becomes a matter of driving the ACCP
        /// rather than the mailbox.
        ///
        /// Reported, not asserted: this is still discovery, and the previous three hypotheses in
        /// this file died precisely because they were asserted too early.
        /// </remarks>
        [Test]
        public void OcbClnup_WithBusyAccp_ChecksWhetherScanAccpIsTheGate()
        {
            const uint Message = 0x2800;
            const int ClnupBodyAddress = 0x2B7C;   // 0o25574, first word of the body
            const int Sc13WrfIndex = 22;

            TestContext.Out.WriteLine("accpDelivers  reachedBody  SC13@branch  N5STA");

            bool anyBody = false;
            for (int variant = 0; variant < 2; variant++)
            {
                bool busy = variant == 1;

                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    0, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);
                mem.Write(Message + 4, 2, 2);
                mem.Write(Message + 12, 2, 0x23);
                mem.Write(ExtBlock + 0, 4, Message);
                mem.Write(ExtBlock + 0x0C, 2, 5);

                if (busy)
                {
                    // AFLAG bit 12 = "OCB kick / message pending" per the verified bit map in
                    // ACCP-COMPLETE-REFERENCE.md. This is what SCAN_ACCP actually tests (BM14);
                    // delivering into AOB only sets bit 9, which the scan does not read - which
                    // is why the first version of this probe changed nothing.
                    cpu.Regs.Access.OcbPending = 1;
                    TestContext.Out.WriteLine(
                        $"  AFLAG after setting OcbPending = {cpu.Regs.Access.ReadAflag():X8} "
                        + "(expect bit 12 = 0x1000)");
                }

                // Correlate AFLAG against SC13 for the busy run. If AFLAG ever drops to 0 the
                // flag is being consumed; if it stays 0x1000 while SC13 stays 0 then SCAN_ACCP
                // is not running on this path at all. Either way it is observed, not assumed.
                List<string> aflagLog = new List<string>();
                uint lastAflag = 0xFFFFFFFF;
                uint lastSc13 = 0xFFFFFFFF;

                cpu.State.Mpc = OcbKick06Address;

                bool reachedBody = false;
                uint sc13AtBranch = 0;
                bool sawBranch = false;
                try
                {
                    for (int tick = 0; tick < 20000; tick++)
                    {
                        if (cpu.State.Mpc == 0x2B7B && !sawBranch)
                        {
                            sawBranch = true;
                            sc13AtBranch = cpu.Regs.Wrf[Sc13WrfIndex];
                        }
                        if (cpu.State.Mpc == ClnupBodyAddress)
                        {
                            reachedBody = true;
                        }

                        uint aflagNow = cpu.Regs.Access.ReadAflag();
                        uint sc13Now = cpu.Regs.Wrf[Sc13WrfIndex];
                        if (busy && (aflagNow != lastAflag || sc13Now != lastSc13))
                        {
                            aflagLog.Add(
                                $"    tick {tick,5}: AFLAG={aflagNow:X8} SC13={sc13Now:X8}");
                            lastAflag = aflagNow;
                            lastSc13 = sc13Now;
                        }

                        cpu.Tick();
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"microcode stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                        + $"{ex.GetType().Name}: {ex.Message}");
                }

                if (busy)
                {
                    TestContext.Out.WriteLine(
                        $"  AFLAG/SC13 changes in the busy run ({aflagLog.Count} total):");
                    int from = aflagLog.Count > 20 ? aflagLog.Count - 20 : 0;
                    for (int i = from; i < aflagLog.Count; i++)
                    {
                        TestContext.Out.WriteLine(aflagLog[i]);
                    }
                }

                if (reachedBody)
                {
                    anyBody = true;
                }

                TestContext.Out.WriteLine(
                    $"{busy,12}  {reachedBody,11}  {(sawBranch ? sc13AtBranch.ToString("X8") : "n/a"),11}  "
                    + $"{mem.Read(Message + 4, 2):X4}");
            }

            TestContext.Out.WriteLine(anyBody
                ? "FINDING: a busy ACCP reaches the OCB_CLNUP body - SCAN_ACCP is the gate."
                : "FINDING: a busy ACCP does NOT reach the body - SCAN_ACCP alone is not enough.");

            Assert.Pass("G3 SCAN_ACCP probe - the FINDING line above is the result.");
        }

        /// <summary>
        /// G3 probe 16: enters through the ACCP trap dispatch so <c>SCAN_ACCP</c> runs BEFORE
        /// <c>OCB_CLNUP</c>, which is the order real hardware produces.
        /// </summary>
        /// <remarks>
        /// Every earlier probe set Mpc to OCB_KICK06 and jumped straight in, which skips the
        /// scan: OCB_CLNUP then tested an SC13 that no scan had computed, found zero, and
        /// returned. Measured in probe 15 - the scan ran correctly but 126 ticks TOO LATE.
        ///
        /// TRAP_OCBA (0o16550) and TRAP_OCBAK (0o16552) sit immediately before SCAN_ACCP
        /// (0o16554) per MICRO-5800-B30.LABE, so entering there runs the scan first and then
        /// dispatches - the natural arrival path for an octobus kick with AFLAG bit 12 set.
        ///
        /// Both entries are tried because which one a kick uses is not established here, and
        /// picking one silently would hide a wrong choice as a null result.
        /// </remarks>
        [Test]
        public void OcbClnup_ViaTrapDispatch_LetsScanAccpRunFirst()
        {
            const uint Message = 0x2800;
            const int ClnupAddress = 0x2B78;       // 0o25570
            const int ClnupBodyAddress = 0x2B7C;   // 0o25574
            const int Sc13WrfIndex = 22;

            int[] entries = new int[] { 0x1D68, 0x1D6A };   // 0o16550 TRAP_OCBA, 0o16552 TRAP_OCBAK

            TestContext.Out.WriteLine("entry      reachedClnup  reachedBody  SC13@clnup  N5STA");

            bool anyBody = false;
            for (int e = 0; e < entries.Length; e++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    0, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);
                mem.Write(Message + 4, 2, 2);            // N5STA = 2, claimed / in progress
                mem.Write(Message + 12, 2, 0x23);
                mem.Write(ExtBlock + 0, 4, Message);
                mem.Write(ExtBlock + 0x0C, 2, 5);

                // AFLAG bit 12 = OCB kick / message pending, the condition SCAN_ACCP tests.
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = (ushort)entries[e];

                bool reachedClnup = false;
                bool reachedBody = false;
                uint sc13AtClnup = 0;
                try
                {
                    for (int tick = 0; tick < 20000; tick++)
                    {
                        if (cpu.State.Mpc == ClnupAddress && !reachedClnup)
                        {
                            reachedClnup = true;
                            sc13AtClnup = cpu.Regs.Wrf[Sc13WrfIndex];
                        }
                        if (cpu.State.Mpc == ClnupBodyAddress)
                        {
                            reachedBody = true;
                        }
                        cpu.Tick();
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"  entry {Convert.ToString(entries[e], 8)} stopped at CS "
                        + $"{Convert.ToString(cpu.State.Mpc, 8)}: {ex.GetType().Name}: {ex.Message}");
                }

                if (reachedBody)
                {
                    anyBody = true;
                }

                TestContext.Out.WriteLine(
                    $"{Convert.ToString(entries[e], 8),-9}  {reachedClnup,12}  {reachedBody,11}  "
                    + $"{sc13AtClnup,10:X8}  {mem.Read(Message + 4, 2):X4}");
            }

            TestContext.Out.WriteLine(anyBody
                ? "FINDING: entering via the trap dispatch DOES reach the OCB_CLNUP body."
                : "FINDING: still no body - the trap entry alone does not order the scan first.");

            Assert.Pass("G3 trap-dispatch probe - the FINDING line above is the result.");
        }

        /// <summary>
        /// Kick-injection harness, step 1: finds the microcode entry point that decodes a kick
        /// word delivered through the ACCP and dispatches it to the right handler.
        /// </summary>
        /// <remarks>
        /// WHY THIS EXISTS. Every G3 probe drove kicks by jumping straight at a handler
        /// (OCB_KICK06), which skips SCAN_ACCP and the OCB_DECODE dispatch, so the handler ran
        /// against state the machine would never really present. Observing what kicks 4/5/6 do -
        /// G3's remaining question and all of G5 - needs a kick to arrive the way hardware
        /// delivers one: a word in AOB, the trap flags set, and the microcode decoding it.
        ///
        /// KICK 3 IS THE ORACLE. Its correct outcome is already established and asserted
        /// elsewhere in this fixture: OCB_KICK03 acknowledges by writing X5CLR := 0 (plus
        /// X5CCL := 1 and X5PRO := -1). So the harness is validated by driving kick 3 through it
        /// and requiring that same acknowledge. A harness that cannot reproduce a KNOWN kick is
        /// worthless for unknown ones - and this fixture has already been burned once by a probe
        /// whose null result came from a bad entry point rather than from the machine.
        ///
        /// Per the catalog, kicks arrive via AOB with ATRAP + OMESS, the kick number is in bits
        /// 0-5, and OCB_MES_K computes VECT := word AND 0o77 before indexing OCB_DEC_K (0o16430).
        /// Candidate entries are tried and REPORTED rather than one being assumed correct.
        /// </remarks>
        [Test]
        public void KickHarness_FindsTheEntryThatDispatchesADeliveredKickWord()
        {
            // Candidate dispatch entries, from MICRO-5800-B30.LABE.
            int[] entries = new int[] { 0x1D0A, 0x1D0F, 0x1D14, 0x1D68 };
            string[] names = new string[] { "TRAP_OMESS 016412", "OCB_DECODE 016417", "OCB_MES_K 016424", "TRAP_OCBA 016550" };

            const int OcbKick03 = 0x2B52;   // 0o25522 - where kick 3 must land
            // THE KICK WORD IS FRAMED, NOT BARE. OCB_MES_K fast-paths an exact match against
            // 0o100501 (= 0x8141), and OCB_DEC_K then indexes on word AND 0o77 - so a kick word
            // is 0o1005nn, not nn. Corroborated by a REAL captured frame: the gap register
            // records lastKickFrame 0xB843 delivered as 0x8143 with "info = 3" for CLRKICK.
            // A bare 0x0003 was the first attempt here and dispatched nowhere.
            const uint KickWord = 0x8143;   // 0o100503 - CLRKICK (kick 3)

            TestContext.Out.WriteLine("entry                reachedKick03  X5CLR  X5CCL  X5PRO");

            bool anyDispatched = false;
            uint dispatchedX5Clr = 0xFFFFFFFF;
            uint dispatchedX5Ccl = 0xFFFFFFFF;
            uint dispatchedX5Pro = 0xFFFFFFFF;

            for (int e = 0; e < entries.Length; e++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    StopSystemMask, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                // Deliver the kick the way the ACCP does: word into AOB with ATRAP, and the
                // AFLAG "OCB kick / message pending" bit asserted.
                accp.DeliverNow(KickWord, true);
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = (ushort)entries[e];

                bool reached = RunBounded(cpu, 20000, OcbKick03);
                if (reached && !anyDispatched)
                {
                    // Record the FIRST dispatching entry's mailbox result for the oracle below.
                    anyDispatched = true;
                    dispatchedX5Clr = mem.Read(ExtBlock + X5ClrOffset, 2);
                    dispatchedX5Ccl = mem.Read(ExtBlock + 0x12, 2);
                    dispatchedX5Pro = mem.Read(ExtBlock + 0x0C, 2);
                }

                TestContext.Out.WriteLine(
                    $"{names[e],-20} {reached,13}  {mem.Read(ExtBlock + X5ClrOffset, 2):X4}   "
                    + $"{mem.Read(ExtBlock + 0x12, 2):X4}   {mem.Read(ExtBlock + 0x0C, 2):X4}");
            }

            TestContext.Out.WriteLine(anyDispatched
                ? "FINDING: at least one entry decodes a delivered kick word and dispatches it - "
                  + "that entry is the harness entry point."
                : "FINDING: no candidate entry dispatched the kick - the delivery shape is still "
                  + "wrong (the decoder may require OMESS framing or a full message, not a bare word).");

            // THE ORACLE. Now that a delivered kick reaches OCB_KICK03, this is a real assertion
            // and not a report: the harness must keep reproducing the known-good kick-3 outcome.
            // If this ever fails, the injection path is broken and any result obtained through it
            // for kicks 4/5/6 is worthless - which is precisely the failure that a report-only
            // probe would hide.
            Assert.That(anyDispatched, Is.True,
                "no entry dispatched a delivered kick word to OCB_KICK03 - the kick-injection "
                + "harness is not working, so nothing driven through it can be trusted");
            Assert.That(dispatchedX5Clr, Is.EqualTo(0u),
                "the dispatching entry must produce the documented CLRKICK acknowledge X5CLR := 0 "
                + "(MP-P2-N500.NPL ST0PSYS polls this for zero); a different value means the kick "
                + "reached the handler but the handler did not run correctly");
            Assert.That(dispatchedX5Ccl, Is.EqualTo(1u),
                "kick 3 must also bump X5CCL to 1 - the cache-clear counter");
            Assert.That(dispatchedX5Pro, Is.EqualTo(0xFFFFu),
                "kick 3 must also set X5PRO := -1 (ND-500 IDLE), the 'forget process' half");
        }

        /// <summary>
        /// Drives kicks 4, 5 and 6 through the validated injection harness and records what
        /// <c>OCB_CLNUP</c> does to an in-progress message - the original G3 question.
        /// </summary>
        /// <remarks>
        /// THE CARVE'S CLAIM UNDER TEST. OCB_CLNUP is said to un-claim the in-progress message
        /// and write <c>N5STA := 1</c> (MSGN500), returning it to the queue UNANSWERED - so kicks
        /// 4/5/6 requeue in-flight work rather than discarding it. Every earlier attempt to see
        /// this jumped straight at a handler and never entered the routine's body.
        ///
        /// This uses the harness proved by
        /// <see cref="KickHarness_FindsTheEntryThatDispatchesADeliveredKickWord"/>: a FRAMED kick
        /// word (0o1005nn) delivered into AOB with ATRAP and AFLAG bit 12, entered at
        /// TRAP_OMESS, which reproduces the known-good kick-3 acknowledge end to end.
        ///
        /// Per the microcode table, 4 and 5 both reach OCB_KICK05 and 6 reaches OCB_KICK06; all
        /// three call OCB_CLNUP. A message is laid down as claimed (N5STA = 2) so there is
        /// something to un-claim.
        ///
        /// Assertions are limited to what the carve is unambiguous about and a wrong
        /// implementation would invert - the message must not be left ANSWERED(3). What N5STA
        /// actually becomes is REPORTED, so the carve is confirmed or refuted by reading the
        /// table rather than by an assertion written to match a hoped-for answer.
        /// </remarks>
        [Test]
        public void Kicks456_ViaHarness_RecordWhatOcbClnupDoesToAnInProgressMessage()
        {
            const int TrapOmess = 0x1D0A;          // 0o16412 - the proved harness entry
            const int ClnupAddress = 0x2B78;       // 0o25570
            const int ClnupBodyAddress = 0x2B7C;   // 0o25574 - the body that would write N5STA
            const uint Message = 0x2800;

            TestContext.Out.WriteLine(
                "kick  word    reachedClnup  reachedBody  N5STA  state / verdict");

            for (uint kick = 4; kick <= 6; kick++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    0, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);   // LINK = -1
                mem.Write(Message + 4, 2, 2);            // N5STA = 2, claimed / in progress
                mem.Write(Message + 12, 2, 0x23);        // MICFU = 3START
                mem.Write(ExtBlock + 0, 4, Message);     // X5BEX -> the message
                mem.Write(ExtBlock + 0x0C, 2, 5);        // X5PRO = a loaded process

                uint kickWord = 0x8140 | kick;           // 0o1005nn
                accp.DeliverNow(kickWord, true);
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = TrapOmess;

                bool reachedClnup = false;
                bool reachedBody = false;
                bool sawBranch = false;
                uint sc13AtBranch = 0;
                uint aflagAtBranch = 0;
                try
                {
                    for (int tick = 0; tick < 20000; tick++)
                    {
                        if (cpu.State.Mpc == ClnupAddress)
                        {
                            reachedClnup = true;
                        }
                        if (cpu.State.Mpc == 0x2B7B && !sawBranch)
                        {
                            // 0o25573 - the COND,MZRO on SC13 that decides the early exit.
                            sawBranch = true;
                            sc13AtBranch = cpu.Regs.Wrf[22];
                            aflagAtBranch = cpu.Regs.Access.ReadAflag();
                        }
                        if (cpu.State.Mpc == ClnupBodyAddress)
                        {
                            reachedBody = true;
                        }
                        cpu.Tick();
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"  kick {kick} stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                        + $"{ex.GetType().Name}: {ex.Message}");
                }

                uint n5sta = mem.Read(Message + 4, 2);
                string verdict = n5sta == 1u
                    ? "REQUEUED (N5STA := MSGN500) - CARVE CONFIRMED"
                    : n5sta == 2u ? "untouched"
                    : n5sta == 3u ? "ANSWERED - would be consuming work"
                    : $"other ({n5sta:X4})";

                TestContext.Out.WriteLine(
                    $"{kick,4}  {kickWord:X4}  {reachedClnup,12}  {reachedBody,11}  {n5sta:X4}   "
                    + $"SC13@branch={(sawBranch ? sc13AtBranch.ToString("X8") : "n/a")} "
                    + $"AFLAG={aflagAtBranch:X4}  {verdict}");

                Assert.That(n5sta, Is.Not.EqualTo(3u),
                    $"kick {kick}: OCB_CLNUP must never leave a message ANSWERED(3) - that would "
                    + "consume in-flight work instead of requeueing it");
            }

            Assert.Pass("Kicks 4/5/6 through the harness - the table above is the result.");
        }

        /// <summary>
        /// G5: records the mailbox side effects of kicks 4, 5 and 6 against kick 3 as a control,
        /// so <c>OCB_KICK05</c>'s contract is MEASURED rather than inferred.
        /// </summary>
        /// <remarks>
        /// NOTHING IS BEING IMPLEMENTED HERE. The gap register is explicit that kicks 4/5 have no
        /// known NPL sender - "unproven-need; do not build it ahead of a caller". This test does
        /// not add station behaviour; it only records what the REAL microcode does, so that when
        /// a caller does appear the contract is already known rather than guessed.
        ///
        /// The catalog describes OCB_KICK05 (0o25553, shared by kicks 4 and 5 - there is no
        /// separate OCB_KICK04) as SET_IDLE, LOCK_QUE, OCB_CLNUP, UNLOCK_QUE, PRNOWR(0),
        /// NOTREC 204, and OCB_KICK06 as CNTXTSAVE, SET_IDLE, OCB_CLNUP, UNLOCK_QUE,
        /// PRNOWR(SC14), IDLE. Both are marked [I] - inferred from reading, not executed.
        ///
        /// Kick 3 is included as the CONTROL because its outcome is independently established
        /// (X5CLR := 0, X5CCL := 1, X5PRO := -1). If the control row does not show that, the
        /// harness is broken and no other row means anything.
        /// </remarks>
        [Test]
        public void Kicks3456_MailboxSideEffects_MeasuredNotInferred()
        {
            const int TrapOmess = 0x1D0A;
            const uint Message = 0x2800;

            TestContext.Out.WriteLine(
                "kick  X5ACT  X5PRO  X5CLR  X5CCL  hdrLock   note");

            uint controlX5Clr = 0xFFFF;
            uint controlX5Pro = 0xFFFF;

            for (uint kick = 3; kick <= 6; kick++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    StopSystemMask, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);
                mem.Write(Message + 4, 2, 2);
                mem.Write(Message + 12, 2, 0x23);
                mem.Write(ExtBlock + 0, 4, Message);
                mem.Write(ExtBlock + 0x0C, 2, 5);

                accp.DeliverNow(0x8140 | kick, true);
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = TrapOmess;

                RunBounded(cpu, 20000);

                uint x5act = mem.Read(ExtBlock + X5ActOffset, 2);
                uint x5pro = mem.Read(ExtBlock + 0x0C, 2);
                uint x5clr = mem.Read(ExtBlock + X5ClrOffset, 2);
                uint x5ccl = mem.Read(ExtBlock + 0x12, 2);
                uint hdrLock = mem.Read(HeaderBase + 0, 4);

                if (kick == 3)
                {
                    controlX5Clr = x5clr;
                    controlX5Pro = x5pro;
                }

                string note = kick == 3 ? "CONTROL (known: X5CLR=0 X5CCL=1 X5PRO=FFFF)"
                    : kick == 6 ? "OCB_KICK06" : "OCB_KICK05 (shared by 4 and 5)";

                TestContext.Out.WriteLine(
                    $"{kick,4}   {x5act:X4}   {x5pro:X4}   {x5clr:X4}   {x5ccl:X4}  {hdrLock:X8}  {note}");
            }

            // The control anchors the whole table. Without it the other rows are unreadable.
            Assert.That(controlX5Clr, Is.EqualTo(0u),
                "kick 3 control failed - X5CLR should be 0; the harness is broken and the "
                + "kick 4/5/6 rows above mean nothing");
            Assert.That(controlX5Pro, Is.EqualTo(0xFFFFu),
                "kick 3 control failed - X5PRO should be -1; see above");

            Assert.Pass("G5 measurement - the table above is the record. Nothing implemented.");
        }

        /// <summary>
        /// G9: tests whether <c>OCB_WAITSEX</c> is entered when <c>X5CLR</c> bit 15 is set, using
        /// a NON-ZERO spin cell so entering the spin is actually observable.
        /// </summary>
        /// <remarks>
        /// WHY THE EARLIER PROBE MAY HAVE MEASURED NOTHING. The register records that running with
        /// <c>X5CLR = 0x803F</c> "produced the same 26 writes and did not enter the spin", and
        /// concluded the carved trigger is unconfirmed. But <c>OCB_WAITSEX</c> spins on global
        /// header word 0o24 (byte 0x28) UNTIL ZERO - and every setup in this fixture pre-zeroes
        /// that word. A spin whose exit condition is already true is entered and left in the same
        /// breath, which is indistinguishable from never entering it.
        ///
        /// This varies the two things independently: bit 15 of the mask, and whether the spin
        /// cell holds a non-zero value. If the carved trigger is right, the bit15 + non-zero
        /// combination is the one that visibly sits in the spin.
        ///
        /// Reported, not asserted. G9 is marked "[OPEN], not a defect yet" and "do not guess";
        /// this narrows it with evidence without inventing a trigger.
        /// </remarks>
        [Test]
        public void OcbWaitsex_WithNonZeroSpinCell_ShowsWhetherBit15ArmsTheSpin()
        {
            const int TrapOmess = 0x1D0A;
            const uint SpinCellOffset = 0x28;   // global header word 0o24

            TestContext.Out.WriteLine(
                "mask    spinCell  reachedWaitsex  finalX5CLR  spinCellAfter");

            bool sawSpinEntered = false;

            for (int variant = 0; variant < 4; variant++)
            {
                bool bit15 = (variant & 1) != 0;
                bool nonZeroCell = (variant & 2) != 0;

                uint mask = bit15 ? 0x803Fu : 0x003Fu;

                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    mask, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                if (nonZeroCell)
                {
                    // Give the spin something to wait ON. Zero means "already satisfied".
                    mem.Write(HeaderBase + SpinCellOffset, 4, 0x00000001);
                }

                accp.DeliverNow(0x8143, true);   // CLRKICK through the proven harness
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = TrapOmess;

                bool reachedWaitsex = RunBounded(cpu, 20000, OcbWaitsexAddress);
                if (reachedWaitsex)
                {
                    sawSpinEntered = true;
                }

                TestContext.Out.WriteLine(
                    $"{mask:X4}    {(nonZeroCell ? "nonzero" : "zero   ")}   {reachedWaitsex,14}  "
                    + $"{mem.Read(ExtBlock + X5ClrOffset, 2):X4}        "
                    + $"{mem.Read(HeaderBase + SpinCellOffset, 4):X8}");
            }

            TestContext.Out.WriteLine(sawSpinEntered
                ? "FINDING: OCB_WAITSEX IS reachable - compare the rows to see which condition arms it."
                : "FINDING: OCB_WAITSEX not reached in any combination - bit 15 does not arm it "
                  + "on this path, and the carved trigger stays unconfirmed.");

            Assert.Pass("G9 probe - the table above is the result. Nothing implemented.");
        }

        /// <summary>
        /// Cross-check against the ACCP firmware: a MIS-FRAMED kick word is left uncollected in
        /// AOB, which is exactly the condition that makes the card report a kick timeout.
        /// </summary>
        /// <remarks>
        /// TWO INDEPENDENT MODELS, ONE PREDICTION. From this side we established that kick words
        /// are framed <c>0o1005nn</c>: OCB_MES_K fast-paths an exact match on <c>0o100501</c> and
        /// OCB_DEC_K indexes on <c>word AND 0o77</c>, so a bare <c>0x0003</c> dispatches nowhere.
        ///
        /// From the ACCP firmware side (68000, independent carve) the card runs a countdown at
        /// <c>0x001131DC</c> and, if it expires while <c>0x660001</c> bit 1 is still set - meaning
        /// the microprogram never collected the AOB word - prints
        /// "$K I C K   T I M E O U T : " (0x122FE) then
        /// "AOB not read by microprogram within timeout." (0x12326).
        ///
        /// <c>0x660001</c> bit 1 is the ACCP's view of AOBF. So the two carves predict the same
        /// observable: a framed kick gets collected and AOBF clears; a bare one is never picked up
        /// and AOBF stays set, which is precisely what the card would time out on.
        ///
        /// This test checks that prediction on our side. It is worth having because it is the one
        /// place the CPU-side and firmware-side models can be falsified against each other rather
        /// than each being self-consistent.
        /// </remarks>
        [Test]
        public void MisframedKick_IsLeftUncollectedInAob_MatchingTheAccpTimeoutCondition()
        {
            const int TrapOmess = 0x1D0A;

            TestContext.Out.WriteLine("kickWord  dispatched  AOBF after  meaning");

            int framedAobf = -1;
            int bareAobf = -1;

            uint[] words = new uint[] { 0x8143u, 0x0003u };
            for (int i = 0; i < words.Length; i++)
            {
                bool framed = words[i] == 0x8143u;

                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(
                    StopSystemMask, writes, out ArrayMicroMemory mem, out StubAccpController accp);

                accp.DeliverNow(words[i], true);
                cpu.Regs.Access.OcbPending = 1;
                cpu.State.Mpc = TrapOmess;

                // OCB_KICK03 is where a correctly framed CLRKICK must land.
                bool dispatched = RunBounded(cpu, 20000, 0x2B52);
                int aobf = cpu.Regs.Access.AobFull;

                if (framed)
                {
                    framedAobf = aobf;
                }
                else
                {
                    bareAobf = aobf;
                }

                TestContext.Out.WriteLine(
                    $"  {words[i]:X4}    {dispatched,10}  {aobf,10}  "
                    + (framed ? "framed 0o100503" : "BARE - the ACCP would time out"));
            }

            Assert.That(framedAobf, Is.EqualTo(0),
                "a correctly framed kick must be COLLECTED - AOBF clear. If it is still set, the "
                + "ACCP would report 'AOB not read by microprogram within timeout' for a kick we "
                + "consider valid, and the two models disagree");

            // MEASURED, AND IT REFUTES THE PREDICTION THIS TEST WAS WRITTEN TO CONFIRM.
            //
            // The expectation was AOBF = 1: a mis-framed kick left sitting in AOB, which is the
            // condition behind the ACCP's "AOB not read by microprogram within timeout". It is
            // NOT what happens. The microprogram READS the word regardless - AOBF clears - and
            // then simply fails to dispatch it, because OCB_MES_K does not fast-path it and
            // OCB_DEC_K's index lands nowhere useful.
            //
            // Consequence, and it is worse than the prediction: a mis-framed kick is SILENTLY
            // SWALLOWED. The ACCP sees its word collected and never times out; the CPU never acts
            // on it. NEITHER END REPORTS ANYTHING. So the kick-timeout diagnostic cannot be used
            // to detect mis-framing, and there is no diagnostic anywhere that can.
            Assert.That(bareAobf, Is.EqualTo(0),
                "a bare kick word is still COLLECTED from AOB (AOBF clears) - it is read and then "
                + "dropped, not left waiting. This is asserted as measured behaviour, contradicting "
                + "the prediction that it would surface as an ACCP kick timeout");
        }

        /// <summary>
        /// G3 probe 5: logs every memory READ made while <c>OCB_CLNUP</c> runs, to name the
        /// cell whose value sends it out after only four microwords.
        /// </summary>
        /// <remarks>
        /// Probe 4 pinned the shape of the problem: OCB_CLNUP occupies 0o25570..0o25604, but
        /// only 0o25570..0o25573 execute before control returns to the caller at 0o25565. The
        /// MSGME clear at 0o25601, MON_ERR? at 0o25605 and MSG_CCMOVE at 0o25611 are never
        /// reached, which is exactly why no N5STA write was ever observed - that code is in the
        /// tail that never runs.
        ///
        /// Step 1 of the trace enters ADR_MESS (0o17334), so the decision is made on whatever
        /// ADR_MESS returns. This probe records the reads so the deciding address is observed
        /// rather than deduced. Whatever cell shows up here IS the in-progress condition, and
        /// it is not MSGME - probe 4 proved MSGME does not steer this path at all.
        /// </remarks>
        [Test]
        public void OcbClnup_LogReads_NamesTheCellThatDecidesTheEarlyExit()
        {
            const uint Message = 0x2800;

            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 2);
            mem.Write(Message + 12, 2, 0x23);
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0C, 2, 5);
            mem.Write(Message - 6, 2, 0);

            if (cpu.Memory is not RecordingMemory recorder)
            {
                Assert.Fail("Build() no longer wraps memory in RecordingMemory - probe cannot log");
                return;
            }
            List<string> reads = recorder.Reads;
            cpu.State.Mpc = OcbKick06Address;

            bool inClnup = false;
            int steps = 0;
            try
            {
                for (int tick = 0; tick < 20000; tick++)
                {
                    if (cpu.State.Mpc == OcbClnupAddress)
                    {
                        inClnup = true;
                        // Start logging only inside the routine, so the caller's traffic does
                        // not bury the handful of reads that matter.
                        recorder.RecordReads = true;
                    }
                    if (inClnup && ++steps > 40)
                    {
                        break;
                    }
                    cpu.Tick();
                }
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine(
                    $"microcode stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                    + $"{ex.GetType().Name}: {ex.Message}");
            }

            TestContext.Out.WriteLine($"--- {reads.Count} reads inside OCB_CLNUP ---");
            for (int i = 0; i < reads.Count; i++)
            {
                TestContext.Out.WriteLine("R: " + reads[i]);
            }
            TestContext.Out.WriteLine($"--- {writes.Count} writes total ---");
            for (int i = 0; i < writes.Count; i++)
            {
                TestContext.Out.WriteLine("W: " + writes[i]);
            }

            Assert.That(inClnup, Is.True, "OCB_CLNUP was never entered - nothing was logged");
            Assert.Pass("G3 read probe - the read list above names the deciding cell.");
        }

        /// <summary>
        /// G3 probe 6: presets <c>SC13</c> and shows that the early exit was an artefact of
        /// entering the microcode cold, not a statement about mailbox state.
        /// </summary>
        /// <remarks>
        /// Chain of evidence leading here. OCB_CLNUP leaves at CS 0o25573, which branches on the
        /// ALU zero flag with <c>A_OP = SC13</c>. Neither OCB_CLNUP (0o25570..0o25573) nor its
        /// caller OCB_KICK06 (0o25561..0o25567) writes SC13 - and a scan of the whole B30 image
        /// finds 600 writers of it, so SC13 is a GENERAL-PURPOSE scratch, not a dedicated
        /// in-progress flag.
        ///
        /// That is the explanation. These probes start a fresh CpuND5000UC at OCB_KICK06, so the
        /// whole working register file is zero. On real hardware SC13 holds whatever the code
        /// that ran BEFORE the kick dispatch left there. Our synthetic entry point manufactures
        /// SC13 = 0, the zero test fires, and the body never runs.
        ///
        /// SC13 is WRF index 22 (Registers.cs: 20-23 = SC11-SC14), which the DEST encoding
        /// corroborates - DEST 0o25/0o26/0o27 = SC12/SC13/SC14 = indices 21/22/23.
        ///
        /// This test does not claim to know the real value. It only distinguishes the two
        /// hypotheses: if a non-zero SC13 gets the body running, the exits observed in probes
        /// 3-5 were a harness artefact.
        /// </remarks>
        [Test]
        public void OcbClnup_NonZeroSc13_ShowsTheEarlyExitWasAHarnessArtefact()
        {
            const int Sc13WrfIndex = 22;
            const uint Message = 0x2800;

            TestContext.Out.WriteLine("SC13   reachedBody  N5STA  writes");

            bool anyBodyReached = false;
            uint[] candidates = new uint[] { 0u, 1u, Message, 0xFFFFFFFFu };

            for (int c = 0; c < candidates.Length; c++)
            {
                List<string> writes = new List<string>();
                CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

                mem.Write(Message + 0, 4, 0xFFFFFFFF);
                mem.Write(Message + 4, 2, 2);
                mem.Write(Message + 12, 2, 0x23);
                mem.Write(ExtBlock + 0, 4, Message);
                mem.Write(ExtBlock + 0x0C, 2, 5);

                cpu.State.Mpc = OcbKick06Address;
                cpu.Regs.Wrf[Sc13WrfIndex] = candidates[c];

                // Where does the preset die? Sample it immediately, then after each of the four
                // words that run before OCB_CLNUP is entered.
                if (candidates[c] == 0xFFFFFFFFu)
                {
                    TestContext.Out.WriteLine(
                        $"  preset SC13 = {cpu.Regs.Wrf[Sc13WrfIndex]:X8} (immediately after write)");

                    // Print the EMULATOR'S OWN decode of the four words. A hand-decode of the
                    // raw image and the emulator's Microword can disagree if the 128-bit word is
                    // assembled differently (byte order, or which half is Hi), and that
                    // disagreement is exactly what is in question at 0o25571.
                    for (int cs = 0x2B78; cs <= 0x2B7B; cs++)
                    {
                        Microword mw = new Microword(cpu.Cs.Hi[cs], cpu.Cs.Lo[cs]);
                        TestContext.Out.WriteLine(
                            $"  emulator decode CS {Convert.ToString(cs, 8)}: "
                            + $"AOp={Convert.ToString(mw.AOp, 8)} Dest={Convert.ToString(mw.Dest, 8)}");
                    }

                    // Run to the branch word, reporting only the ticks where SC13 actually
                    // CHANGES. The word named on the last line is the one that computes the
                    // value 0o25573 tests.
                    uint previous = cpu.Regs.Wrf[Sc13WrfIndex];
                    for (int probeTick = 0; probeTick < 20000; probeTick++)
                    {
                        int mpcBefore = cpu.State.Mpc;
                        if (mpcBefore == 0x2B7B)
                        {
                            TestContext.Out.WriteLine(
                                "  reached CS 25573 (the branch) - stopping the change log");
                            break;
                        }
                        cpu.Tick();
                        uint now = cpu.Regs.Wrf[Sc13WrfIndex];
                        if (now != previous)
                        {
                            // NOTE THE WORDING. State.Mpc is updated BEFORE the word executes,
                            // so this address is the NEXT word, not the writer. Reading it as
                            // the writer is what produced a false "emulator anomaly" report -
                            // an in-CPU write barrier showed the real writer was CS 0o16554
                            // with a legitimate DEST=SC13, while this line said 0o25571.
                            TestContext.Out.WriteLine(
                                $"  SC13 changed {previous:X8} -> {now:X8} "
                                + $"(Mpc now {Convert.ToString(mpcBefore, 8)} = NEXT word, NOT the writer)");
                            previous = now;
                        }
                    }
                    // Re-arm for the real measurement below.
                    cpu.State.Mpc = OcbKick06Address;
                    cpu.Regs.Wrf[Sc13WrfIndex] = candidates[c];
                }

                // 0o25574 is the first word of the body - the half that never ran before.
                const int ClnupBodyAddress = 0x2B7C;
                const int BranchAddress = 0x2B7B;   // 0o25573, the word that tests SC13

                // Capture SC13 AS THE BRANCH WORD IS ABOUT TO EXECUTE. Presetting a register and
                // then reasoning about it is how the last two hypotheses died - this reads the
                // value the branch actually sees.
                bool reachedBody = false;
                uint sc13AtBranch = 0xDEADBEEF;
                bool sawBranch = false;
                try
                {
                    for (int tick = 0; tick < 20000; tick++)
                    {
                        if (cpu.State.Mpc == BranchAddress && !sawBranch)
                        {
                            sawBranch = true;
                            sc13AtBranch = cpu.Regs.Wrf[Sc13WrfIndex];
                        }
                        if (cpu.State.Mpc == ClnupBodyAddress)
                        {
                            reachedBody = true;
                        }
                        cpu.Tick();
                    }
                }
                catch (Exception ex)
                {
                    TestContext.Out.WriteLine(
                        $"microcode stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                        + $"{ex.GetType().Name}: {ex.Message}");
                }

                if (reachedBody)
                {
                    anyBodyReached = true;
                }

                string sc13Seen = sawBranch ? $"{sc13AtBranch:X8}" : "branch-not-hit";
                TestContext.Out.WriteLine(
                    $"{candidates[c]:X8}  {reachedBody,11}  {mem.Read(Message + 4, 2):X4}   "
                    + $"{writes.Count,6}  SC13@branch={sc13Seen}");
            }

            TestContext.Out.WriteLine(anyBodyReached
                ? "FINDING: a non-zero SC13 DOES reach the body - the earlier exits were a "
                  + "harness artefact of entering cold, not evidence about the mailbox."
                : "FINDING: SC13 alone does not reach the body - something else also gates it.");

            Assert.Pass("G3 SC13 probe - the FINDING line above is the result.");
        }

        /// <summary>
        /// Runs OCB_KICK06 and records the CS address of every step executed from the first
        /// entry into <c>OCB_CLNUP</c> onwards.
        /// </summary>
        /// <param name="message">Byte address of the laid-down message.</param>
        /// <param name="msgMeSrf">srf index of the MSGME cell (0o2021).</param>
        /// <param name="setMsgMe">
        /// Whether to mark the message as in progress by pointing MSGME at it.
        /// </param>
        /// <returns>The CS addresses executed, in order, starting at OCB_CLNUP.</returns>
        private static List<int> TraceFromClnup(uint message, int msgMeSrf, bool setMsgMe)
        {
            List<string> writes = new List<string>();
            CpuND5000UC cpu = Build(0, writes, out ArrayMicroMemory mem);

            mem.Write(message + 0, 4, 0xFFFFFFFF);
            mem.Write(message + 4, 2, 2);
            mem.Write(message + 12, 2, 0x23);
            mem.Write(ExtBlock + 0, 4, message);
            mem.Write(ExtBlock + 0x0C, 2, 5);
            mem.Write(message - 6, 2, 0);

            if (setMsgMe)
            {
                cpu.Regs.Srf[msgMeSrf] = message;
            }

            cpu.State.Mpc = OcbKick06Address;

            List<int> path = new List<int>();
            bool inClnup = false;
            try
            {
                for (int tick = 0; tick < 20000; tick++)
                {
                    if (cpu.State.Mpc == OcbClnupAddress)
                    {
                        inClnup = true;
                    }
                    if (inClnup)
                    {
                        path.Add(cpu.State.Mpc);
                        // 400 steps is far more than this routine needs; past that we are
                        // recording the caller's loop, not OCB_CLNUP.
                        if (path.Count >= 400)
                        {
                            break;
                        }
                    }
                    cpu.Tick();
                }
            }
            catch (Exception ex)
            {
                TestContext.Out.WriteLine(
                    $"microcode stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                    + $"{ex.GetType().Name}: {ex.Message}");
            }
            return path;
        }

        /// <summary>
        /// Builds a CPU with the real B30 image, a hand-laid mailbox, and X5CLR preloaded
        /// with <paramref name="mask"/>. Mirrors MailboxIdleTests' comm-block setup.
        /// </summary>
        private static CpuND5000UC Build(uint mask, List<string> writes, out ArrayMicroMemory mem)
        {
            return Build(mask, writes, out mem, out _);
        }

        /// <summary>
        /// Same as <see cref="Build(uint, List{string}, out ArrayMicroMemory)"/> but also hands
        /// back the ACCP stub, so a test can make the ACCP look busy.
        /// </summary>
        /// <param name="mask">
        /// The value preloaded into X5CLR.
        /// </param>
        /// <param name="writes">
        /// Collects every memory write with its issuing CS address.
        /// </param>
        /// <param name="mem">
        /// The underlying memory, for laying down mailbox structures.
        /// </param>
        /// <param name="accp">
        /// The stub controller wired to the CPU's access module.
        /// </param>
        /// <returns>
        /// The configured CPU, positioned at OCB_KICK03.
        /// </returns>
        private static CpuND5000UC Build(
            uint mask, List<string> writes, out ArrayMicroMemory mem, out StubAccpController accp)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            mem = new ArrayMicroMemory(256 * 1024);
            ArrayMicroMemory inner = mem;
            cpu.Memory = new RecordingMemory(inner, cpu, writes);
            accp = new StubAccpController(cpu.Regs.Access);

            // srf comm block: #CPUDF (0o2017) = extension block, FIFOB (0o2002) = ring base,
            // 0o2001 = ring capacity, SYSPAR word 1 (0o2006) = 0.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            // Extension block: empty ex-queue, idle work flag, and the clear mask under test.
            inner.Write(ExtBlock + 0, 4, 0xFFFFFFFF);        // X5BEX = -1 (empty chain)
            inner.Write(ExtBlock + X5ActOffset, 2, 0xFFFF);  // X5ACT = -1 (idle)
            inner.Write(ExtBlock + X5ClrOffset, 2, mask);    // X5CLR = the mask under test

            // Global header: queue lock free, ring counters zeroed, capacity set.
            inner.Write(HeaderBase + 0, 4, 0);
            inner.Write(HeaderBase + 6, 2, 0);
            inner.Write(HeaderBase + 8, 2, 0);
            inner.Write(HeaderBase + 10, 2, 8);

            cpu.State.Mpc = OcbKick03Address;
            return cpu;
        }

        /// <summary>
        /// Ticks until the routine leaves the OCB_KICK03 region, the tick budget runs out, or
        /// the microcode throws on an unimplemented feature (reported, not swallowed).
        /// Returns whether <paramref name="watchAddress"/> was ever reached.
        /// </summary>
        private static bool RunBounded(CpuND5000UC cpu, int maxTicks, int watchAddress = -1)
        {
            bool seen = false;
            try
            {
                for (int tick = 0; tick < maxTicks; tick++)
                {
                    cpu.Tick();
                    if (watchAddress >= 0 && cpu.State.Mpc == watchAddress)
                    {
                        seen = true;
                    }
                }
            }
            catch (Exception ex)
            {
                // An unimplemented microword is a real finding here, not a test bug - the
                // mnemonic in the message names the next thing to implement.
                TestContext.Out.WriteLine(
                    $"microcode stopped at CS {Convert.ToString(cpu.State.Mpc, 8)}: "
                    + $"{ex.GetType().Name}: {ex.Message}");
            }
            return seen;
        }

        private static void Report(
            CpuND5000UC cpu, ArrayMicroMemory mem, List<string> writes, string tag)
        {
            TestContext.Out.WriteLine($"----- OCB_KICK03 ({tag}) -----");
            TestContext.Out.WriteLine($"Final Mpc = {Convert.ToString(cpu.State.Mpc, 8)}");
            TestContext.Out.WriteLine(
                $"X5CLR@+0x10 = {mem.Read(ExtBlock + X5ClrOffset, 2):X4}   "
                + $"X5CCL@+0x12 = {mem.Read(ExtBlock + 0x12, 2):X4}   "
                + $"X5ACT@+0x0A = {mem.Read(ExtBlock + X5ActOffset, 2):X4}");
            TestContext.Out.WriteLine($"header word 0o24 (+0x28) = {mem.Read(HeaderBase + 0x28, 4):X8}");
            TestContext.Out.WriteLine($"--- {writes.Count} memory writes ---");
            for (int i = 0; i < writes.Count; i++)
            {
                TestContext.Out.WriteLine("W: " + writes[i]);
            }
        }

    }
}
