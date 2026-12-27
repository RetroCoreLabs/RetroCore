//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs - https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// STEP 1 of the ENTT/RETT trap fixture: asks the real B30 what <c>ENTT</c> READS.
    /// </summary>
    /// <remarks>
    /// <para><b>Why the microcode is asked first, and not <c>Entt.cs</c></b></para>
    /// The two <c>*_CannotBeDriven_HardFail</c> tests assert that ENTT and RETT need
    /// in-trap-handler context "which the oracle cannot seed", and they list that context from the
    /// FUNCTIONAL implementation: <c>pcb.InsideTrapHandler</c>, <c>pcb.PendingTrapNumber</c>,
    /// <c>pcb.TrappingPC</c>, <c>pcb.ResumePC</c>, <c>regs.THA</c>. That list is an assumption about
    /// what the MICROWORD engine needs, and the two engines do not store this the same way at all -
    /// <c>CpuND5000UC</c> has no <c>InsideTrapHandler</c> property; the flag is a byte in the PCB in
    /// memory (<c>MmsUnit.PcbInsideTrapHandlerOffset = 0xBB</c>, <c>pcb_ith</c>).
    ///
    /// So building the fixture off the functional list would be seeding one engine from the other
    /// engine's model. The microcode is executable, so it can be asked directly - the same technique
    /// that settled <c>OCB_KICK03</c> when the carve note was self-contradictory.
    ///
    /// <para><b>Provenance of the entry address</b></para>
    /// From <c>MICRO-5800-B30.LABE</c>, the microprogram cross-reference table:
    /// <code>
    ///     ENTT   000673*        (and ENTT1 014042, ENTT2 014044, ENTT_REGS 014046,
    ///                            ENTT_DITS 014047, ENTT_STAH 014050, ENTT_CLRTS 014103,
    ///                            ENTT_TRRET 014124, ENTT_STARTE 014143)
    ///     RETT   000710*
    /// </code>
    /// which agrees with the generated dispatch map - <c>map[188] = DispatchEntry(443, ...)</c> and
    /// <c>map[131] = DispatchEntry(456, ...)</c>, and 443 decimal IS 000673 octal. Both instructions
    /// are therefore dispatched and implemented; "not drivable" was a statement about the ORACLE'S
    /// API, never about the machine.
    ///
    /// <para><b>This test PRINTS. It asserts only that the probe itself worked.</b></para>
    /// The read trace names the addresses the seed set has to cover. Asserting a frame layout here
    /// would be asserting the thing this test exists to discover.
    /// </remarks>
    [TestFixture]
    public class EnttReadTraceDiagTests
    {
        /// <summary>
        /// <c>ENTT</c> entry, 000673 octal, from the .LABE defining address.
        /// </summary>
        private const int EnttEntry = 0x1BB;   // 0o673 = 443 decimal

        /// <summary>
        /// <c>RETT</c> entry, 000710 octal.
        /// </summary>
        private const int RettEntry = 0x1C8;   // 0o710 = 456 decimal

        /// <summary>
        /// How many microword ticks to run before giving up.
        /// </summary>
        /// <remarks>
        /// Bounded on purpose. A routine entered without its context can loop, and an unbounded
        /// run turns a diagnostic into a hang. If the budget is exhausted the trace still prints -
        /// what it read before stopping is the useful part either way.
        /// </remarks>
        private const int TickBudget = 4096;

        /// <summary>
        /// Base register B used by <see cref="Trace(string, int, Action{ArrayMicroMemory})"/>.
        /// </summary>
        /// <remarks>
        /// Non-zero by default and deliberately unlike any other base in these probes, so a
        /// B-relative access is never confusable with a THA-relative or absolute one. The
        /// original traces ran with B = 0 and THA = 0, which made two different addressing
        /// models produce identical addresses.
        /// </remarks>
        private static uint TraceBaseB = 0x2000;

        /// <summary>
        /// Runs one routine from its control-store entry and prints every read and write.
        /// </summary>
        /// <param name="title">
        /// Routine name, for the report.
        /// </param>
        /// <param name="entry">
        /// Control-store entry address, decimal.
        /// </param>
        /// <returns>
        /// The number of distinct addresses the routine read.
        /// </returns>
        private static int Trace(string title, int entry)
        {
            return Trace(title, entry, null);
        }

        /// <summary>
        /// Runs one routine from its control-store entry under a caller-supplied PCB state.
        /// </summary>
        /// <param name="title">
        /// Routine name, for the report.
        /// </param>
        /// <param name="entry">
        /// Control-store entry address, decimal.
        /// </param>
        /// <param name="seedPcb">
        /// Lays down PCB bytes before the run, or null to run with memory all zero.
        /// </param>
        /// <returns>
        /// The number of reads the routine performed.
        /// </returns>
        private static int Trace(string title, int entry, Action<ArrayMicroMemory>? seedPcb)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            List<string> writes = new List<string>();
            ArrayMicroMemory inner = new ArrayMicroMemory(256 * 1024);
            RecordingMemory rec = new RecordingMemory(inner, cpu, writes);
            rec.RecordReads = true;
            cpu.Memory = rec;

            // With seedPcb null NOTHING is seeded, which is how the seed set was discovered:
            // every address touched comes from tables that are all zero, so the trace shows WHICH
            // cells the routine consults rather than confirming values we chose. With seedPcb set,
            // the same probe answers a different question - does the routine ACCEPT this state?
            seedPcb?.Invoke(inner);
            // B is set from the caller's convention below; a routine that restores from B
            // must be given a B that is distinguishable from every other candidate base.
            cpu.Regs.B = TraceBaseB;
            cpu.State.Mpc = (ushort)entry;

            string stopped = "budget exhausted";
            int ticks = 0;
            // Ring of the most recent control-store addresses. A parked routine repeats a
            // handful of addresses forever, and that is visible here and nowhere else.
            string[] ring = new string[12];
            try
            {
                for (; ticks < TickBudget; ticks++)
                {
                    ring[ticks % ring.Length] = "0o" + Convert.ToString(cpu.State.Mpc, 8);
                    cpu.Tick();
                }
            }
            catch (Exception ex)
            {
                // An unimplemented microword names the next thing to implement - it is a RESULT
                // here, not a failure, so it is reported rather than thrown.
                stopped = $"{ex.GetType().Name}: {ex.Message}";
            }

            List<string> tail = new List<string>();
            for (int i = 0; i < ring.Length; i++)
            {
                string entryText = ring[(ticks + i) % ring.Length];
                if (entryText != null)
                {
                    tail.Add(entryText);
                }
            }

            TestContext.Out.WriteLine($"----- {title} from CS 0o{Convert.ToString(entry, 8)} -----");
            TestContext.Out.WriteLine($"  ran {ticks} ticks, stopped: {stopped}");
            // WHERE it ended is the discriminator. "Budget exhausted" alone cannot tell a long
            // routine from a parked one; the final CS address can - 0o16555 is the DUMMY idle loop.
            TestContext.Out.WriteLine(
                $"  final CS = 0o{Convert.ToString(cpu.State.Mpc, 8)}  P = 0x{cpu.Regs.P:X8}");
            TestContext.Out.WriteLine($"  last CS addresses: {string.Join(" ", tail)}");

            HashSet<string> distinct = new HashSet<string>();
            TestContext.Out.WriteLine($"  READS ({rec.Reads.Count}):");
            for (int i = 0; i < rec.Reads.Count && i < 60; i++)
            {
                TestContext.Out.WriteLine("    " + rec.Reads[i]);
                distinct.Add(rec.Reads[i]);
            }

            TestContext.Out.WriteLine($"  WRITES ({writes.Count}):");
            for (int i = 0; i < writes.Count && i < 40; i++)
            {
                TestContext.Out.WriteLine("    " + writes[i]);
            }

            return rec.Reads.Count;
        }

        /// <summary>
        /// Asks the real B30 what ENTT and RETT consult.
        /// </summary>
        [Test]
        public void EnttAndRett_WhatTheRealMicrocodeReads()
        {
            int enttReads = Trace("ENTT", EnttEntry);
            int rettReads = Trace("RETT", RettEntry);

            // The ONLY assertion: the probe has to have observed something. A silent trace means
            // the harness never ran the routine, and an empty result would otherwise read as
            // "ENTT touches no memory" - a conclusion about the machine drawn from a broken
            // instrument. This is the check that separates the two.
            Assert.That(enttReads + rettReads, Is.GreaterThan(0),
                "the read probe recorded nothing at all for either routine - that is an instrument "
                + "failure, not a finding about ENTT/RETT");
        }

        /// <summary>
        /// THE POLARITY EXPERIMENT: does ENTT want <c>pcb_ith</c> SET or CLEAR?
        /// </summary>
        /// <remarks>
        /// <para><b>The question</b></para>
        /// <c>Entt.cs</c> (functional) refuses unless <c>pcb.InsideTrapHandler</c> is TRUE. Seeding
        /// the microword engine the same way makes ENTT park in the DUMMY idle loop at CS 0o16555 -
        /// the microcode's "not valid here" path. So one of two readings holds and they read
        /// equally fluently, which is the danger:
        ///  - <c>ith</c> SET means "a trap is being handled", and ENTT is called inside that.
        ///  - <c>ith</c> CLEAR means "not in a handler yet", and ENTT is what SETS it on entry.
        /// RETT clearing <c>ith</c> on the way out (standoff 140) is consistent with BOTH, so it
        /// cannot settle the question.
        ///
        /// <para><b>Why it is run as a PAIR, and printed rather than asserted</b></para>
        /// Running only the polarity that "works" would prove nothing: parking in DUMMY and
        /// completing are different outcomes only if the OTHER value produces the other outcome.
        /// The pair is the measurement. Asserting a winner here would be picking the value that
        /// makes the fixture green and calling it verified, which is the exact failure this
        /// experiment exists to avoid.
        /// </remarks>
        [Test]
        public void Entt_PcbIthPolarity_WhichValueDoesTheMicrocodeAccept()
        {
            // THA must be non-zero either way - a zero trap-handler address would give ENTT nowhere
            // to build its frame, and "parked because THA=0" would masquerade as "parked because of
            // the polarity". Holding it constant across the pair is what isolates the one bit.
            const uint Tha = 0x5000;

            int withSet = Trace("ENTT with pcb_ith = 1 (SET)", EnttEntry, mem =>
            {
                mem.Write(0xB6, 4, Tha);   // pcb_tha
                mem.Write(0xBB, 1, 1);     // pcb_ith SET
            });

            int withClear = Trace("ENTT with pcb_ith = 0 (CLEAR)", EnttEntry, mem =>
            {
                mem.Write(0xB6, 4, Tha);   // pcb_tha
                mem.Write(0xBB, 1, 0);     // pcb_ith CLEAR
            });

            TestContext.Out.WriteLine(
                $"  reads: ith=1 -> {withSet}, ith=0 -> {withClear}  "
                + "(read the 'stopped:' lines above - budget exhausted means it parked)");

            Assert.That(withSet + withClear, Is.GreaterThan(0),
                "neither polarity produced any read at all - that is an instrument failure, not a "
                + "finding about ENTT");
        }

        /// <summary>
        /// Does ENTT actually BUILD ITS FRAME when fetched as a real instruction?
        /// </summary>
        /// <remarks>
        /// <para><b>Why the earlier probes could not answer this</b></para>
        /// Both the read trace and the polarity pair enter at the microcode entry (CS 0o673) with
        /// no instruction in memory. ENTT takes TWO operands, so entering that way feeds it zeros
        /// that no real fetch would produce - and both polarities then ended in the SAME idle loop
        /// (0o16554 SCAN_ACCP onward) with P advanced. That outcome is the harness idling, not ENTT
        /// refusing, and it is identical whichever way the flag is set. **A probe that returns the
        /// same answer for both inputs has not measured the input.**
        ///
        /// <para><b>What this does instead</b></para>
        /// Mirrors the oracle exactly - real opcode bytes at a program address, P pointing at them,
        /// start from the NoopEntry prologue so the normal fetch runs - and then looks at whether
        /// anything was WRITTEN to the trap frame at THA+256. That is the question that matters: a
        /// frame at THA+256 means ENTT executed and did its job, whatever the retire detection
        /// afterwards thinks.
        /// </remarks>
        [Test]
        public void Entt_DrivenAsARealInstruction_DoesItWriteTheTrapFrame()
        {
            const uint Tha = 0x5000;
            const uint Program = 0x5000 + 0x2000;   // clear of the frame at THA+256
            const int NoopEntry = 130;              // the lone G,OOPS prologue microword

            // FOUR RUNS, not two. The ith pair alone already came back identical, so it cannot
            // be the gate on its own; PIA is the other candidate, because ENTT is a privileged
            // trap instruction and the ND-5000 gates privileged instructions on PIA (macrostatus
            // bit 1, sourced from pcb_pia at 0xC8) - the same gate that makes dctsb ISE-and-hang
            // when it is clear. Crossing the two inputs is what tells them apart: if every cell
            // of the matrix gives the same ISE, neither is the gate and the cause is elsewhere.
            // THIRD INPUT, and the history says it is the real one. Commit fa0864920 ("keep the
            // CALL/ENT* sequence interlock across a trap-and-restart") states that the interlock
            // SAVE happens in ENTT, and that losing it makes the retry "raise a false ISE" - the
            // exact 0x23 this probe records. ENTT is an ENT* instruction and is gated by the same
            // sequence interlock ENTSN needed pendingCallReturn for. The PCB bytes were never
            // going to satisfy it.
            foreach (bool withSeq in new[] { false, true })
            foreach (bool withPia in new[] { false, true })
            foreach (int ith in new[] { 1, 0 })
            {
                CpuND5000UC cpu = new CpuND5000UC();
                cpu.Cs.LoadImage(Path.Combine(
                    TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

                List<string> writes = new List<string>();
                ArrayMicroMemory inner = new ArrayMicroMemory(256 * 1024);
                cpu.Memory = new RecordingMemory(inner, cpu, writes);

                inner.Write(0xB6, 4, Tha);            // pcb_tha
                inner.Write(0xBB, 1, (uint)ith);      // pcb_ith under test
                if (withPia)
                {
                    // Sets pcb_pia for domain 0 the way the swapper harness does.
                    MmsUnit.SetDomainPia(inner, 0, 0);
                }

                // ENTT 0xBC, const:W local data size, const:W stack demand.
                byte[] code = { 0xBC, 0xCF, 0x00, 0x00, 0x00, 0x40, 0xCF, 0x00, 0x00, 0x01, 0x00 };
                for (int i = 0; i < code.Length; i++)
                {
                    inner.Write(Program + (uint)i, 1, code[i]);
                }

                cpu.State.Mpc = NoopEntry;
                cpu.Regs.P = Program;
                if (withSeq)
                {
                    // What a preceding CALL - or a trap dispatch - would have armed.
                    cpu.Regs.PendingCallReturn = Program + 0x40;
                    cpu.Regs.PendingCallArgCount = 0;
                }

                string stopped = "completed";
                try
                {
                    cpu.StepOneMacroInstruction();   // prime: fetch
                    cpu.StepOneMacroInstruction();   // retire
                }
                catch (Exception ex)
                {
                    stopped = $"{ex.GetType().Name}: {ex.Message}";
                }

                // The DISCRIMINATOR: did anything land in the trap frame at THA+256?
                int frameWrites = 0;
                for (int i = 0; i < writes.Count; i++)
                {
                    if (writes[i].Contains("[00005100]") || writes[i].Contains("[0000510")
                        || writes[i].Contains("[0000511") || writes[i].Contains("[0000512"))
                    {
                        frameWrites++;
                    }
                }

                TestContext.Out.WriteLine($"----- ENTT: ith={ith} pia={withPia} seq={withSeq} -----");
                TestContext.Out.WriteLine($"  stopped: {stopped}");
                TestContext.Out.WriteLine($"  total writes {writes.Count}, into the THA+256 frame: {frameWrites}");
                // [0x89C] carries the trap number of the record the microcode builds when it
                // refuses. 0x23 = 35 = ISE (Instruction Sequence Error), which is exactly what
                // Entt.cs documents for "not in trap handler context". Printing it by name turns
                // "it did not work" into "it refused, and here is what it called the refusal".
                TestContext.Out.WriteLine($"  trap-record number at [0000089C] = 0x{inner.Read(0x89C, 4):X}");
                if (withSeq && !withPia && ith == 1)
                {
                    // One representative dump. Four full dumps bury the matrix that is the point.
                    for (int i = 0; i < writes.Count && i < 20; i++)
                    {
                        TestContext.Out.WriteLine("    " + writes[i]);
                    }
                }
            }

            Assert.Pass("Diagnostic only - read the two runs above.");
        }

        /// <summary>
        /// Records the microword PATH through <c>ENTT</c>, so the word that refuses names itself.
        /// </summary>
        /// <remarks>
        /// <para><b>Why a path trace and not another write trace</b></para>
        /// The 2x2x2 matrix above varied three inputs and got the SAME refusal from all eight
        /// cells. A probe that returns one answer for every input has not measured the input - it
        /// has only shown that none of the three was the gate. The write trace cannot say which
        /// gate it was, because a refusal writes a trap record and nothing else; the addresses it
        /// touches are the same whatever refused.
        ///
        /// The microword ADDRESS sequence does say. Every branch in the B30 is a numbered control
        /// store word, so the first address that is NOT on ENTT's straight path IS the gate, by
        /// construction and without interpretation.
        ///
        /// <para><b>What the listing predicts, so the trace can contradict it</b></para>
        /// From the raw B30 listing, ENTT's dispatch path is a straight line into ENTT1:
        /// <code>
        ///   000673 ENTT    ... G,OPS READ ADACT ADDR=000674
        ///   000674          ... READ ADACT ADDR=000675
        ///   000675          ... T,JMP -> ENTT1 014042
        ///   014042 ENTT1   ALU,A+B A,BM10 B,SC6 D,DAC,DPA C,SEQ T,JMP COND,SAVC1 -> ENTT2 014044
        ///   014043          ... T,JMP -> TRAP_ISE          (the SAVC1-false arm)
        ///   014044 ENTT2   ... EXUC, no T,JMP, TBC,NEXT    (falls through to 014045)
        ///   014045          ... T,JMP -> ENTT_REGS 014046  (the frame build starts here)
        /// </code>
        /// So the prediction is: <b>SAVC1 false at 014042 sends ENTT to 014043 and out to
        /// TRAP_ISE</b>, and the frame at ENTT_REGS is never reached. If the trace shows 014043
        /// the gate is <c>COND,SAVC1</c>; if it shows something else, the listing reading above is
        /// wrong and this comment is what needs correcting.
        ///
        /// <para><b>And SAVC1 cannot be seeded, which is the point</b></para>
        /// <c>COND,SAVC1</c> reads <c>Regs.SavedCond1</c>, written only by a <c>CSAVE</c> microword.
        /// The one <c>CSAVE</c> that saves the ENTT condition is at 014040
        /// (<c>T,JMP CSAVE COND,ENTT</c>), which is NOT on the opcode-dispatch path - it is reached
        /// only from the trap machinery. And <c>COND,ENTT</c> (condition 62) is one of five
        /// conditions <c>Conditions.cs</c> still answers with a hard-coded <c>false</c>. So on this
        /// engine the ENTT gate can never be true by any amount of memory seeding.
        ///
        /// PRINTS. Asserts only that the probe ran and produced a path.
        /// </remarks>
        [Test]
        public void Entt_WhichMicrowordRefuses_PathTrace()
        {
            const uint Tha = 0x5000;
            const uint Program = 0x5000 + 0x2000;
            const int NoopEntry = 130;

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            ArrayMicroMemory inner = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = inner;
            inner.Write(0xB6, 4, Tha);        // pcb_tha
            inner.Write(0xBB, 1, 1);          // pcb_ith - "inside trap handler"
            MmsUnit.SetDomainPia(inner, 0, 0);

            byte[] code = { 0xBC, 0xCF, 0x00, 0x00, 0x00, 0x40, 0xCF, 0x00, 0x00, 0x01, 0x00 };
            for (int i = 0; i < code.Length; i++)
            {
                inner.Write(Program + (uint)i, 1, code[i]);
            }

            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;
            cpu.StepOneMacroInstruction();    // prime: the prologue G,OOPS fetches ENTT

            // Now tick one microword at a time and record where the sequencer goes. 64 words is far
            // more than the straight path needs and stops well before the ACCP idle loop turns the
            // log into scan noise.
            List<int> path = new List<int>();
            string stopped = "ran out the budget";
            for (int i = 0; i < 64; i++)
            {
                path.Add(cpu.State.Mpc);
                try
                {
                    cpu.Tick();
                }
                catch (Exception ex)
                {
                    stopped = $"{ex.GetType().Name}: {ex.Message}";
                    break;
                }
                if (cpu.Regs.GoopsFlag != 0)
                {
                    stopped = "retired at G,OOPS";
                    path.Add(cpu.State.Mpc);
                    break;
                }
            }

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < path.Count; i++)
            {
                if (i != 0)
                {
                    sb.Append(" -> ");
                }
                sb.Append(Convert.ToString(path[i], 8));
            }

            TestContext.Out.WriteLine("  ENTT microword path (OCTAL):");
            TestContext.Out.WriteLine("    " + sb.ToString());
            TestContext.Out.WriteLine($"  ended: {stopped}");
            TestContext.Out.WriteLine($"  SavedCond1 = {cpu.Regs.SavedCond1}, SavedCond2 = {cpu.Regs.SavedCond2}");

            Assert.That(path.Count, Is.GreaterThan(2), "the probe must actually step microwords");
        }

        /// <summary>
        /// Follows the trap machinery far enough to see whether it ever reaches TRAP_START, the
        /// only path that arms the ENTT gate.
        /// </summary>
        /// <remarks>
        /// <para><b>The question</b></para>
        /// <c>Entt_WhichMicrowordRefuses_PathTrace</c> settled that a plain ENTT refuses at 014042
        /// because <c>SavedCond1</c> is 0, and the only <c>CSAVE COND,ENTT</c> in the image is at
        /// 014040, on the trap-entry path. So the fixture has to ARRIVE, not seed. Before writing
        /// that fixture, this asks the machine what the arrival actually needs.
        ///
        /// <para><b>The stimulus is the ISE itself</b></para>
        /// A trap is a trap. The refused ENTT raises ISE, so the trap pipeline is already running
        /// - no second mechanism to get wrong. The earlier trace showed it reach
        /// <c>TRAP_FIND</c> 013152 (the handler search, called from eight sites) and wander off
        /// without ever touching 014016, the word that jumps to <c>TRAP_START</c> 014031.
        ///
        /// This one runs long enough to see the whole search and logs its READS, because a search
        /// decides on values it reads and the write trace cannot name the deciding cell. What it
        /// prints is the list of PCB/DIT bytes the arrival fixture will have to satisfy.
        ///
        /// PRINTS. Asserts only that the probe stepped.
        /// </remarks>
        [Test]
        public void TrapFind_DoesItEverReachTrapStart()
        {
            const uint Tha = 0x5000;
            const uint Program = 0x5000 + 0x2000;
            const int NoopEntry = 130;
            // OCTAL -> hex, checked with Convert.ToString(x, 8) round-trips below. The first
            // version of this probe had 0o14031 as 0x2C19 and 0o13152 as 0x16AA, both wrong;
            // 0x16AA is 0o13252, an address the search really does visit, so "reached TRAP_FIND"
            // came back true for the wrong word and the wrong reason. The path print is what
            // caught it - a boolean cannot be checked, an address list can.
            const int TrapStart = 0x1819;   // 0o14031 TRAP_START
            const int TrapToStart = 0x180E; // 0o14016, the word that jumps to it
            const int TrapFind = 0x166A;    // 0o13152 TRAP_FIND

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));

            List<string> writes = new List<string>();
            ArrayMicroMemory inner = new ArrayMicroMemory(256 * 1024);
            RecordingMemory rec = new RecordingMemory(inner, cpu, writes);
            cpu.Memory = rec;

            inner.Write(0xB6, 4, Tha);        // pcb_tha - where a handler would live
            inner.Write(0xBB, 1, 0);          // pcb_ith - NOT already inside a handler
            MmsUnit.SetDomainPia(inner, 0, 0);
            // THE OWN-TRAP-ENABLE WORDS, and why both are written wide open.
            // The first run of this probe (ote left at 0) logged the search reading [0000009A] r4
            // - pcb_ote2 - and then routing the trap to the ACCP/mailbox region (16554 SCAN_ACCP
            // and the 17xxx OCB words), i.e. "no local handler, report it to the ND-100". That is
            // the correct answer for a disabled trap, and it is also why TRAP_START was never
            // reached. Setting every enable bit asks the opposite question without having to know
            // the bit order first: if a wide-open enable word still does not reach TRAP_START,
            // then the enable is not the gate and the bit layout was never worth deriving.
            // ISE is trap 35 (0x23 in the record at [0000089C]), which is why the search read the
            // SECOND enable word; 0x96 is written too so the probe does not depend on that split
            // being read correctly.
            inner.Write(0x96, 4, 0xFFFFFFFF);   // pcb_ote1 - traps 0-31
            inner.Write(0x9A, 4, 0xFFFFFFFF);   // pcb_ote2 - traps 32-63

            byte[] code = { 0xBC, 0xCF, 0x00, 0x00, 0x00, 0x40, 0xCF, 0x00, 0x00, 0x01, 0x00 };
            for (int i = 0; i < code.Length; i++)
            {
                inner.Write(Program + (uint)i, 1, code[i]);
            }
            // THE TRAP HANDLER ENTRY TABLE, read straight off the machine.
            //
            // With the enables set, TRAP_START ran and its one read was
            //     CS 14032: [0000508C] r4 = 00000000
            // THA is 0x5000 and ISE is trap 35 (0x23, the number in the record at [0000089C]), and
            // 0x23 * 4 = 0x8C. So THA does not point AT a handler - it points at a table of handler
            // addresses, one 32-bit entry per trap number. 014032 READs the entry, 014033 moves it
            // to P (D,IAC,P) and tests it, and a zero entry falls out to TRAP_ERR 014017. That is
            // ND-05.020.01:3222's "THM, trap handler missing ... when no ENTT instruction ... is
            // found as a trap handler entry", from the other side.
            //
            // So: point the ISE slot at a handler, and put an ENTT there. 0x5400 is clear of both
            // the table (which ends below THA+0x9C for trap 38, the highest) and the frame the
            // handler builds at THA+256.
            const uint Handler = Tha + 0x400;
            inner.Write(Tha + 0x23 * 4, 4, Handler);
            for (int i = 0; i < code.Length; i++)
            {
                inner.Write(Handler + (uint)i, 1, code[i]);
            }

            cpu.State.Mpc = NoopEntry;
            cpu.Regs.P = Program;
            cpu.StepOneMacroInstruction();

            rec.RecordReads = true;
            List<int> path = new List<int>();
            bool sawFind = false;
            bool sawStart = false;
            string stopped = "budget";
            for (int i = 0; i < 3000; i++)
            {
                int mpc = cpu.State.Mpc;
                path.Add(mpc);
                if (mpc == TrapFind)
                {
                    sawFind = true;
                }
                if (mpc == TrapStart || mpc == TrapToStart)
                {
                    sawStart = true;
                }
                try
                {
                    cpu.Tick();
                }
                catch (Exception ex)
                {
                    stopped = $"{ex.GetType().Name}: {ex.Message}";
                    break;
                }
            }

            TestContext.Out.WriteLine($"  stepped {path.Count} microwords, ended: {stopped}");
            TestContext.Out.WriteLine($"  reached TRAP_FIND 013152 : {sawFind}");
            TestContext.Out.WriteLine($"  reached TRAP_START path  : {sawStart}");
            TestContext.Out.WriteLine($"  SavedCond1 = {cpu.Regs.SavedCond1}  InstrOpcode = 0x{cpu.Regs.InstrOpcode:X}");
            TestContext.Out.WriteLine($"  reached ENTT1 014042 : {path.Contains(0x1822)}   ENTT_REGS 014046 : {path.Contains(0x1826)}");

            // The distinct CS addresses visited, in first-visit order - the shape of the search
            // without 3000 lines of loop.
            List<int> distinct = new List<int>();
            for (int i = 0; i < path.Count; i++)
            {
                if (!distinct.Contains(path[i]))
                {
                    distinct.Add(path[i]);
                }
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < distinct.Count; i++)
            {
                if (i != 0)
                {
                    sb.Append(' ');
                }
                sb.Append(Convert.ToString(distinct[i], 8));
            }
            // The straight-line window around the arrival, in execution order. The distinct-set
            // print above shows WHICH words ran; only the ordered slice shows which ARM each
            // branch took, and that is the whole question at 014037/014040/014042.
            int at = path.IndexOf(TrapStart);
            if (at >= 0)
            {
                System.Text.StringBuilder win = new System.Text.StringBuilder();
                for (int i = at; i < path.Count && i < at + 40; i++)
                {
                    if (i != at)
                    {
                        win.Append(" -> ");
                    }
                    win.Append(Convert.ToString(path[i], 8));
                }
                TestContext.Out.WriteLine("  from TRAP_START, 40 words in order:");
                TestContext.Out.WriteLine("    " + win.ToString());
            }
            TestContext.Out.WriteLine($"  {distinct.Count} distinct CS addresses visited:");
            TestContext.Out.WriteLine("    " + sb.ToString());

            // Only the reads issued from the TRAP_START block. The full log is 258 entries and
            // most of it is the ACCP idle scan re-reading the same two cells - noise that would
            // spend the whole print budget (the bounded-evidence-log trap: filter at the point of
            // measurement, not afterwards).
            TestContext.Out.WriteLine($"  reads ({rec.Reads.Count} total); those issued from 014031-014046:");
            for (int i = 0; i < rec.Reads.Count; i++)
            {
                if (rec.Reads[i].StartsWith("CS 1403") || rec.Reads[i].StartsWith("CS 1404"))
                {
                    TestContext.Out.WriteLine("    " + rec.Reads[i]);
                }
            }
            TestContext.Out.WriteLine("  first 24 reads overall:");
            for (int i = 0; i < rec.Reads.Count && i < 24; i++)
            {
                TestContext.Out.WriteLine("    " + rec.Reads[i]);
            }

            Assert.That(path.Count, Is.GreaterThan(10), "the probe must actually step microwords");
        }

        /// <summary>
        /// Which base does RETT restore from - B, or THA+256?
        /// </summary>
        /// <remarks>
        /// <para><b>Why this needs asking at all</b></para>
        /// The first read trace showed RETT reading a contiguous block at 0x14, 0x18, 0x1C ... 0x40
        /// and it was tempting to call that "the frame at B+20 onward", matching the ENTT layout
        /// comment in <c>Entt.cs</c> (B+20 = arg1 trapping P, B+24 = arg2 resume P).
        ///
        /// **But that trace ran with B = 0 AND THA = 0.** Two candidate bases both being zero makes
        /// their predictions identical, so the trace could not distinguish "B-relative" from
        /// "THA+256-relative" - it only looked like it could. Seeding a frame at the wrong base
        /// would then produce a RETT that restores garbage, and the failure would look like a RETT
        /// defect rather than a fixture one.
        ///
        /// <para><b>The discriminator</b></para>
        /// Give B and THA DIFFERENT values and read the addresses back. B-relative reads land near
        /// 0x2000; THA+256-relative reads land near 0x5100. There is no third possibility worth
        /// entertaining, and the two are 12 KB apart, so one run settles it.
        /// </remarks>
        [Test]
        public void Rett_WhichBaseDoesItRestoreFrom()
        {
            const uint FrameB = 0x2000;
            const uint Tha = 0x5000;      // frame would be at 0x5100 if THA-relative

            int reads = Trace($"RETT with B=0x{FrameB:X} THA=0x{Tha:X}", RettEntry, mem =>
            {
                mem.Write(0xB6, 4, Tha);    // pcb_tha
                mem.Write(0xBB, 1, 1);      // pcb_ith - in a handler
            });

            TestContext.Out.WriteLine(
                "  READ THE ADDRESSES ABOVE: near 0x00002000 => B-relative; "
                + "near 0x00005100 => THA+256-relative; near 0x00000000 => neither, and the base "
                + "comes from somewhere this harness has not set.");

            Assert.That(reads, Is.GreaterThan(0),
                "RETT performed no reads at all - instrument failure, not a finding");
        }
    }
}
