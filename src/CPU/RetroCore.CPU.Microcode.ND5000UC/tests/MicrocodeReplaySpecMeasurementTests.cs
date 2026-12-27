//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using RetroCore.CPU.Microcode.ND5000UC.Accp;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// MEASURES what the REAL B30 microcode does at the two events the macrocode CPU has to replay:
    ///
    ///   M1  CONTROL STORE LOADED -> the cold start (STARTMIC/INIT_ND5000) up to the IDLE mailbox poll.
    ///   M2  SWAPPER LOADED       -> the MSG_START (0o23) context load and the handover to EXECUTE.
    ///
    /// WHY, IN RONNY'S WORDS (2026-08-24): "you need to measure and log very detailed what the
    /// microcode does when control store and swapper is loaded so we can replay this correct (no
    /// guessing, no assumptions, MEASURED!) in the macro cpu."
    ///
    /// THE POINT IS THE ARTIFACT, NOT THE ASSERT. Each test writes a full interleaved trace file -
    /// every microword that changed anything, and EVERY guest memory access, in true execution order -
    /// and prints its absolute path. That file is the replay specification. The assertions here only
    /// guarantee the measurement HAPPENED and is non-empty; they deliberately do not encode what the
    /// microcode "should" do, because encoding an expectation is how a measurement gets replaced by an
    /// assumption. A counter still at zero is not a measurement (see the plan's rule 4), so each test
    /// asserts a non-zero line count before it claims anything.
    ///
    /// HOW TO READ THE TRACE - the three traps that have already produced wrong readings of it:
    ///
    ///  1. A DELTA SAYS WHEN STATE CHANGED, NOT ALWAYS WHICH WORD CHANGED IT. Pipelined loads commit
    ///     late: a `D,LC` write shows up Registers.LcLoadLatency ticks after the word that issued it,
    ///     on the line of a completely unrelated microword. MEASURED example in MicroStateTrace's own
    ///     summary: INIT_ND5000 @014517 writes D,LC at t=2 and the LC delta appears at t=5 on CS 000104.
    ///  2. THE EXUC SNEAK runs a SECOND body under the SAME Mpc, so its writes AND its memory accesses
    ///     carry the fetched word's address. Lines whose word has EXUC set say so explicitly.
    ///  3. ORDER WITHIN A TICK: memory lines are written as they happen, the state line only once the
    ///     word has finished. So a tick reads as "its memory accesses, then its register deltas".
    ///
    /// The trace is produced by <see cref="MicroStateTrace"/> (registers, and the SRF mailbox window)
    /// plus <see cref="TracingMicroMemory"/> (guest memory), sharing one writer so the two interleave.
    /// </summary>
    [TestFixture]
    public class MicrocodeReplaySpecMeasurementTests
    {
        /// <summary>IDLE mailbox-poll entry (octal 24670) - where a cold start must end up.</summary>
        private const int IdleAddress = 0x29B8;

        // Mailbox geography, identical to MailboxStartTests so the two measurements describe the same
        // machine. Duplicating these numbers with different values would make the traces incomparable.
        private const uint ExtBlock = 0x1000;
        private const uint HeaderBase = 0x2000;
        private const uint Message = 0x2800;
        private const uint RingBase = 0x3000;
        private const uint Program = 0x6000;

        /// <summary>Context block for context 1: SRF17*256 + 0x800 with SRF17 = X5CPU+1 = 1.</summary>
        private const uint ContextBlock = 0x900;

        /// <summary>Where the measurement artifacts are written. Absolute paths are printed by each
        /// test - Ronny's standing rule is that every file this project creates is named in full.</summary>
        private static string OutDir
        {
            get
            {
                string dir = Path.Combine(TestContext.CurrentContext.TestDirectory, "measurements");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>The microprogram cross-reference file, so trace lines carry label names
        /// ("INIT_ND5000+3") instead of bare octal.</summary>
        private static string LabelPath =>
            Path.Combine(TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.LABE");

        /// <summary>Loads the real B30 control store into a fresh CPU.</summary>
        private static CpuND5000UC NewCpuWithRealMicrocode()
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            return cpu;
        }

        // ─────────────────────────────────────────────────────────────────────────────────────
        // M1 - WHAT THE MICROCODE DOES ONCE THE CONTROL STORE IS LOADED
        //
        // On the real machine LOAD-CONTROL-STORE shifts the 16384 x 128-bit image in over the ACCP
        // (LOCSD/LOCSM) and STARTMIC then releases the micro clock at control-store address 0. There
        // is no microcode ROM, so address 0 is the FIRST thing the machine ever executes. Everything
        // the macrocode CPU must pretend to have done before it can accept a message is decided here:
        // SRF cleared, status/trap registers cleared, register-file constants installed, page-table
        // base registers programmed, the CPU_READ ACCP handshake, then park in the IDLE poll.
        //
        // The image load itself is NOT traced here and does not need to be: it is a shift register,
        // it changes no architectural state, and its result is simply "cs.LoadImage was done". What
        // has to be replayed is what runs AFTERWARDS, which is what this measures.
        // ─────────────────────────────────────────────────────────────────────────────────────
        [Test]
        public void M1_Measure_ControlStoreLoaded_ColdStart_ToIdle()
        {
            string tracePath = Path.Combine(OutDir, "M1-coldstart-to-idle.trace.txt");
            string summaryPath = Path.Combine(OutDir, "M1-coldstart-to-idle.summary.txt");

            CpuND5000UC cpu = NewCpuWithRealMicrocode();
            ArrayMicroMemory ram = new ArrayMicroMemory(256 * 1024);

            using (StreamWriter w = new StreamWriter(tracePath, false, Encoding.UTF8, 1 << 16))
            {
                w.WriteLine("# M1 - ND-5000 cold start after LOAD-CONTROL-STORE (real MICRO-5800-B30)");
                w.WriteLine("# Interleaved: 'MEM' lines are guest memory accesses, the others are");
                w.WriteLine("# microword state deltas. Both carry t=<tick> and CS=<octal>.");
                w.WriteLine("# READ THE FIXTURE SUMMARY FIRST - late-committing LC loads and EXUC");
                w.WriteLine("# sneaks both put a delta on a line that did not cause it.");
                w.WriteLine();

                MicroStateTrace trace = new MicroStateTrace(w, LabelPath);
                TracingMicroMemory mem = new TracingMicroMemory(ram, w, trace);
                cpu.Memory = mem;
                cpu.StateTrace = trace;

                StubAccpController stub = new StubAccpController(cpu.Regs.Access);
                // The startup CPU_READ interrogates the ACCP with a command/response handshake; give
                // it the same scripted zero replies BootTests uses, so this measures the microcode and
                // not our stub's improvisation.
                for (int i = 0; i < 8; i++)
                {
                    stub.EnqueueAobReply(0, trap: false);
                }

                cpu.State.Mpc = 0;   // the SAMSON reset vector

                bool reachedIdle = false;
                string ended = "ran to the tick budget without reaching IDLE";
                int ticks = 0;
                try
                {
                    for (; ticks < 200_000; ticks++)
                    {
                        // Stamp the CS BEFORE the tick: memory touched during the tick belongs to the
                        // word being fetched, and after Tick() the Mpc is already the NEXT address.
                        mem.CurrentCs = cpu.State.Mpc;
                        cpu.Tick();
                        if (cpu.State.Mpc == IdleAddress)
                        {
                            reachedIdle = true;
                            ended = "reached IDLE";
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // An unimplemented microword NAMES the next thing to implement - that is a result,
                    // not a failure to hide. Record it in the artifact and carry on to the summary.
                    ended = $"{ex.GetType().Name}: {ex.Message}";
                }

                w.WriteLine();
                w.WriteLine($"# END: {ended}");
                w.WriteLine($"# ticks={ticks} stateLines={trace.Lines} memAccesses={mem.Accesses} memLines={mem.Lines}");
                w.Flush();

                WriteArchitecturalSummary(summaryPath,
                    "M1 - architectural state the macrocode CPU must reproduce after STARTMIC",
                    cpu, ended, ticks, trace.Lines, mem.Accesses, reachedIdle ? "IDLE" : "(not IDLE)");

                TestContext.Out.WriteLine($"[M1] trace   : {tracePath}");
                TestContext.Out.WriteLine($"[M1] summary : {summaryPath}");
                TestContext.Out.WriteLine($"[M1] {ended}; ticks={ticks} stateLines={trace.Lines} memAccesses={mem.Accesses}");

                // MEASUREMENT-VALIDITY GATE, before any claim about the subject: a trace with no lines
                // measures nothing, and would otherwise pass silently as "no state changed".
                Assert.That(trace.Lines, Is.GreaterThan(0), "the state trace recorded NOTHING - the measurement is void, not the microcode silent");
                Assert.That(ticks, Is.GreaterThan(0), "no ticks ran");
                Assert.That(reachedIdle, Is.True, $"cold start must park in IDLE; {ended}");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────────────
        // M2 - WHAT THE MICROCODE DOES WHEN THE SWAPPER IS LOADED AND STARTED
        //
        // SINTRAN loads the swapper as process 0 and starts it with the mailbox pair 21B (3WREG, the
        // register image) then 23B (3START). On this microcode the START handler runs NEWCNTXT ->
        // CNTXTLOAD -> EXECUTE: it reads the context block and fills the architectural registers from
        // it, then begins fetching macro instructions at the loaded P.
        //
        // THE REPLAY SPEC IS THE READ ORDER. What the macrocode CPU has to reproduce is not just the
        // end state but WHICH context-block word feeds WHICH register AND IN WHAT ORDER - P is loaded
        // FIRST, which is exactly why an earlier probe that broke out of its loop on P's marker
        // dropped its own measurement from 14 markers to 3. So this test windows the memory trace on
        // the context block and prints the read sequence as a table.
        // ─────────────────────────────────────────────────────────────────────────────────────
        [Test]
        public void M2_Measure_SwapperStart_ContextLoad_ToExecute()
        {
            string tracePath = Path.Combine(OutDir, "M2-msgstart-contextload.trace.txt");
            string summaryPath = Path.Combine(OutDir, "M2-msgstart-contextload.summary.txt");

            ArrayMicroMemory ram = new ArrayMicroMemory(256 * 1024);

            // --- mailbox geography (same as MailboxStartTests) ---
            ram.Write(ExtBlock + 0, 4, Message);
            ram.Write(ExtBlock + 0x0A, 2, 0);
            ram.Write(HeaderBase + 0, 4, 0);
            ram.Write(HeaderBase + 6, 2, 0);
            ram.Write(HeaderBase + 8, 2, 0);
            ram.Write(HeaderBase + 10, 2, 8);
            ram.Write(Message + 0, 4, 0xFFFFFFFF); // LINK = -1
            ram.Write(Message + 4, 2, 1);          // N5STA = MSGN500
            ram.Write(Message + 8, 2, 0);          // X5CPU = 0 -> SRF17 = 1 -> context block 0x900
            ram.Write(Message + 12, 2, 0x13);      // MICFU = 0o23 START

            // --- the context block, seeded with a DISTINCT MARKER PER SLOT ---
            // Distinct markers are what make the trace self-interpreting: when a register ends up
            // holding 0xC0DE0010 there is no inference involved about which slot it came from. Zeros
            // would make every slot look alike and turn the reading back into guesswork.
            for (uint off = 0; off < 0x100; off += 4)
            {
                ram.Write(ContextBlock + off, 4, 0xC0DE0000u | off);
            }
            // ...except P, which must point at real code or EXECUTE has nothing to fetch.
            ram.Write(ContextBlock + 0x00, 4, Program);

            // --- the "loaded program": NOOPs, so EXECUTE runs without changing anything we measure ---
            for (uint i = 0; i < 0x100; i++)
            {
                ram.Write(Program + i, 1, 0x03);
            }

            CpuND5000UC cpu = NewCpuWithRealMicrocode();

            using (StreamWriter w = new StreamWriter(tracePath, false, Encoding.UTF8, 1 << 16))
            {
                w.WriteLine("# M2 - ND-5000 MSG_START (0o23) context load, real MICRO-5800-B30");
                w.WriteLine($"# context block at 0x{ContextBlock:X4}, every 4-byte slot seeded 0xC0DE00<offset>");
                w.WriteLine($"# except +0x00 (P) = 0x{Program:X8}, which must be executable code.");
                w.WriteLine("# A register holding 0xC0DE00nn came from context-block offset 0xnn - no inference.");
                w.WriteLine();

                MicroStateTrace trace = new MicroStateTrace(w, LabelPath);
                TracingMicroMemory mem = new TracingMicroMemory(ram, w, trace);
                cpu.Memory = mem;
                cpu.StateTrace = trace;
                _ = new StubAccpController(cpu.Regs.Access);

                cpu.Regs.Srf[0x40F] = ExtBlock;
                cpu.Regs.Srf[0x402] = RingBase;
                cpu.Regs.Srf[0x401] = 8;
                cpu.Regs.Srf[0x406] = 0;
                cpu.Regs.Srf[0x40B] = 0xFFFFFFFF; // SRF11 = no current process, so CNTXTSAVE is skipped

                // Record the context-block read ORDER separately from the trace text, so the summary
                // can print it as a table without re-parsing the file we just wrote.
                List<string> ctxReads = new List<string>();
                ContextReadRecorder recorder = new ContextReadRecorder(ContextBlock, 0x100, ctxReads, trace);
                mem.ReadObserver = recorder.Note;

                cpu.State.Mpc = IdleAddress;

                bool reachedProgram = false;
                string ended = "ran to the tick budget";
                int ticks = 0;
                try
                {
                    for (; ticks < 20_000; ticks++)
                    {
                        mem.CurrentCs = cpu.State.Mpc;
                        cpu.Tick();
                        if (cpu.Regs.P >= Program && cpu.Regs.P < Program + 0x100)
                        {
                            reachedProgram = true;
                            // Let a few macro instructions run so the handover to EXECUTE is in the
                            // trace too, then stop - the rest is just NOOPs.
                            if (cpu.Regs.P > Program + 3)
                            {
                                ended = "context loaded and EXECUTE reached the loaded program";
                                break;
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    ended = $"{ex.GetType().Name}: {ex.Message}";
                }

                w.WriteLine();
                w.WriteLine($"# END: {ended}");
                w.WriteLine($"# ticks={ticks} stateLines={trace.Lines} memAccesses={mem.Accesses}");
                w.Flush();

                // ── the replay table ───────────────────────────────────────────────────────────
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("M2 - CONTEXT-BLOCK READ ORDER (MEASURED, real B30 microcode)");
                sb.AppendLine("=============================================================");
                sb.AppendLine();
                sb.AppendLine($"Context block base: 0x{ContextBlock:X4}  (SRF17*256 + 0x800, SRF17 = X5CPU+1)");
                sb.AppendLine($"End state         : {ended}");
                sb.AppendLine($"Ticks             : {ticks}");
                sb.AppendLine();
                sb.AppendLine("Every read the microcode made inside the context block, in order. This is");
                sb.AppendLine("the ORDER the macrocode CPU must reproduce, not just the final values:");
                sb.AppendLine();
                sb.AppendLine("  #   tick    offset  width  value");
                for (int i = 0; i < ctxReads.Count; i++)
                {
                    sb.Append("  ").Append(i.ToString().PadLeft(3)).Append(' ').AppendLine(ctxReads[i]);
                }
                if (ctxReads.Count == 0)
                {
                    sb.AppendLine("  (NONE - see the validity gate below; this is a void measurement, not");
                    sb.AppendLine("   evidence that the microcode reads nothing.)");
                }
                sb.AppendLine();
                sb.AppendLine("FINAL ARCHITECTURAL STATE - a register showing 0xC0DE00nn was loaded from");
                sb.AppendLine("context-block offset 0xnn. Anything else did not come from the block.");
                sb.AppendLine();
                AppendRegisters(sb, cpu);
                File.WriteAllText(summaryPath, sb.ToString());

                TestContext.Out.WriteLine($"[M2] trace   : {tracePath}");
                TestContext.Out.WriteLine($"[M2] summary : {summaryPath}");
                TestContext.Out.WriteLine($"[M2] {ended}; ticks={ticks} contextReads={ctxReads.Count}");
                TestContext.Out.WriteLine(sb.ToString());

                Assert.That(trace.Lines, Is.GreaterThan(0), "the state trace recorded NOTHING - void measurement");
                Assert.That(ctxReads.Count, Is.GreaterThan(0),
                    "ZERO reads inside the context block - the measurement did not observe the context load, " +
                    "so nothing can be concluded about the load order");
                Assert.That(reachedProgram, Is.True,
                    $"context load must hand over to EXECUTE at the loaded P; {ended} (P=0x{cpu.Regs.P:X8})");
            }
        }

        // ─────────────────────────────────────────────────────────────────────────────────────
        // M3 - TRAP_SWAP: HOW THE MICROCODE ASKS THE SWAPPER TO PAGE SOMETHING IN
        //
        // On a page fault the microcode does TWO things (TRAP_PGF0 @013430):
        //   TRAP_GEN4 @013560 - stop the process with the trap record, AND
        //   TRAP_SWAP @024734 - build a message to the swapper in the START_MESS area and
        //                       re-enter the message chain.
        // MAILBOX-MICROCODE-PSEUDOCODE.md calls the second one "the microcode side of demand
        // paging" [V flow]. The RetroCore servicer implements the first and NOT the second, which
        // is why a domain's data segment never gets a PST entry: the swapper is never asked.
        //
        // The pseudocode does not give the message LAYOUT, so measure it rather than reconstruct
        // it. Enter TRAP_SWAP with the mailbox geography in place and record every write - the
        // write trace IS the specification (the technique the nd5000-microcode skill documents for
        // settling exactly this kind of question).
        //
        // START_MESS IS A PATCHED WORD, NOT A CONSTANT. The pseudocode warns that word 000026 is
        // patched at load time and that an emulator must take the base FROM THE CONTROL STORE
        // rather than hardcoding 0o20000. This test reads it out of the loaded image and prints
        // it, so the number is measured too.
        //
        // Entering mid-microcode may hit an unimplemented microword. That is a RESULT, not a
        // failure - it names the next thing to implement, and everything written before it is
        // still valid measurement. The test records where it stopped and why.
        // ─────────────────────────────────────────────────────────────────────────────────────
        [Test]
        public void M3_Measure_TrapSwap_SwapperRequestMessage()
        {
            const int TrapSwapEntry = 0x29DC;   // 0o24734
            string tracePath = Path.Combine(OutDir, "M3-trapswap.trace.txt");

            ArrayMicroMemory ram = new ArrayMicroMemory(256 * 1024);

            // Same mailbox geography as M2, so the three measurements describe one machine.
            ram.Write(ExtBlock + 0, 4, Message);
            ram.Write(ExtBlock + 0x0A, 2, 0);
            ram.Write(HeaderBase + 0, 4, 0);
            ram.Write(HeaderBase + 6, 2, 0);
            ram.Write(HeaderBase + 8, 2, 0);
            ram.Write(HeaderBase + 10, 2, 8);
            ram.Write(Message + 0, 4, 0xFFFFFFFF);
            ram.Write(Message + 4, 2, 1);
            ram.Write(Message + 8, 2, 0);
            ram.Write(Message + 12, 2, 0x13);

            CpuND5000UC cpu = NewCpuWithRealMicrocode();

            // The PATCHED base, read from the image - control-store word 0o26, whose low half is
            // where START_MESS points. Printed either way so a surprising value is visible rather
            // than silently assumed.
            var startMessWord = new Microword(cpu.Cs.Hi[0x16], cpu.Cs.Lo[0x16]);

            using (StreamWriter w = new StreamWriter(tracePath, false, Encoding.UTF8, 1 << 16))
            {
                w.WriteLine("# M3 - TRAP_SWAP (0o24734), the page-fault swapper request");
                w.WriteLine($"# control-store word 0o26 (START_MESS): hi=0x{cpu.Cs.Hi[0x16]:X16} lo=0x{cpu.Cs.Lo[0x16]:X16}");
                w.WriteLine($"# decoded: {startMessWord.Marg:X} (MARG) - the patched base lives in this word");
                w.WriteLine();

                MicroStateTrace trace = new MicroStateTrace(w, LabelPath);
                TracingMicroMemory mem = new TracingMicroMemory(ram, w, trace);
                cpu.Memory = mem;
                cpu.StateTrace = trace;
                _ = new StubAccpController(cpu.Regs.Access);

                cpu.Regs.Srf[0x40F] = ExtBlock;
                cpu.Regs.Srf[0x402] = RingBase;
                cpu.Regs.Srf[0x401] = 8;
                cpu.Regs.Srf[0x406] = 0;
                cpu.Regs.Srf[0x400] = Message;   // ADR_MESS - the faulting process's own message

                // VERBOSE. Entering a routine cold, the FIRST words are the ones that decide
                // whether it proceeds or bails, and those are exactly the words likely to change
                // no register - which the default (deltas-only) mode does not print. MEASURED:
                // without this the trace's first visible line was CS=000000 MASTER_CLEAR at t=4,
                // so it looked as though the entry address had been ignored, when in fact three
                // silent words had run and aborted into master clear.
                trace.Verbose = true;

                cpu.State.Mpc = TrapSwapEntry;

                // Record every WRITE separately so the message layout comes out as a table.
                List<string> writes = new List<string>();
                mem.WriteObserver = (addr, width, val) =>
                    writes.Add($"{(trace.Ticks + 1).ToString().PadLeft(6)}  @0x{addr:X8}  w{width}  0x{val:X8}");

                string ended = "ran to the tick budget";
                int ticks = 0;
                try
                {
                    for (; ticks < 4000; ticks++)
                    {
                        mem.CurrentCs = cpu.State.Mpc;
                        cpu.Tick();
                        // Entering cold, the routine can fall into MASTER_CLEAR (0) and then spend
                        // the whole budget clearing SRF, which buries the few words that matter.
                        // Stop there: reaching 0 IS the result - it means TRAP_SWAP declined.
                        if (cpu.State.Mpc == 0)
                        {
                            ended = $"fell into MASTER_CLEAR after {ticks + 1} ticks - TRAP_SWAP "
                                  + "declined with this state (it needs what a real fault sets up)";
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    ended = $"{ex.GetType().Name}: {ex.Message}";
                }

                w.WriteLine();
                w.WriteLine($"# END: {ended}  ticks={ticks} stateLines={trace.Lines} writes={writes.Count}");
                w.Flush();

                TestContext.Out.WriteLine($"[M3] trace: {tracePath}");
                TestContext.Out.WriteLine($"[M3] {ended}; ticks={ticks} writes={writes.Count}");
                TestContext.Out.WriteLine("[M3] EVERY WRITE, in order (this is the swapper-request layout):");
                for (int i = 0; i < writes.Count && i < 60; i++)
                {
                    TestContext.Out.WriteLine($"[M3]   {writes[i]}");
                }

                // Validity gate before any claim: a trace with no lines measured nothing.
                Assert.That(trace.Lines, Is.GreaterThan(0),
                    "the state trace recorded NOTHING entering TRAP_SWAP - void measurement");
            }
        }

        /// <summary>
        /// Notes reads that land inside a byte window, formatted as a table row. Kept as a tiny named
        /// type rather than a lambda closure so the window and the sink are visible at the call site.
        /// </summary>
        private sealed class ContextReadRecorder
        {
            private readonly uint _base;
            private readonly uint _length;
            private readonly List<string> _sink;
            private readonly MicroStateTrace _clock;

            /// <summary>Creates a recorder over [<paramref name="baseAddress"/>, +<paramref name="length"/>).</summary>
            /// <param name="baseAddress">Window start.</param>
            /// <param name="length">Window length in bytes.</param>
            /// <param name="sink">Where the formatted rows go.</param>
            /// <param name="clock">Supplies the tick number.</param>
            public ContextReadRecorder(uint baseAddress, uint length, List<string> sink, MicroStateTrace clock)
            {
                _base = baseAddress;
                _length = length;
                _sink = sink;
                _clock = clock;
            }

            /// <summary>Records one read if it falls in the window.</summary>
            /// <param name="address">Byte address read.</param>
            /// <param name="width">Access width in bytes.</param>
            /// <param name="value">Value returned.</param>
            public void Note(uint address, int width, uint value)
            {
                if (address < _base || address >= _base + _length)
                {
                    return;
                }
                _sink.Add($"{(_clock.Ticks + 1).ToString().PadLeft(6)}  +0x{address - _base:X2}    w{width}   0x{value:X8}");
            }
        }

        /// <summary>Writes the architectural-state summary file for a measurement.</summary>
        private static void WriteArchitecturalSummary(string path, string title, CpuND5000UC cpu,
            string ended, int ticks, long stateLines, long memAccesses, string endLabel)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(title);
            sb.AppendLine(new string('=', title.Length));
            sb.AppendLine();
            sb.AppendLine($"End           : {ended}");
            sb.AppendLine($"Ended at      : CS {Convert.ToString(cpu.State.Mpc, 8).PadLeft(6, '0')} ({endLabel})");
            sb.AppendLine($"Ticks         : {ticks}");
            sb.AppendLine($"State lines   : {stateLines}");
            sb.AppendLine($"Mem accesses  : {memAccesses}");
            sb.AppendLine();
            AppendRegisters(sb, cpu);
            File.WriteAllText(path, sb.ToString());
        }

        /// <summary>Dumps the architectural registers in the WRF ENCODING order the traces use.</summary>
        private static void AppendRegisters(StringBuilder sb, CpuND5000UC cpu)
        {
            string[] names =
            {
                "X1", "X2", "X3", "X4", "A1", "A2", "A3", "A4",
                "SC1", "SC2", "SC3", "SC4", "E1", "E2", "E3", "E4",
                "SC5", "SC6", "SC7", "SC10", "SC11", "SC12", "SC13", "SC14",
            };
            Registers r = cpu.Regs;
            sb.AppendLine("WRF (A/B-operand ENCODING order, NOT architectural order):");
            for (int i = 0; i < names.Length; i++)
            {
                sb.AppendLine($"  Wrf[{i,2}] {names[i],-5} = 0x{r.Wrf[i]:X8}");
            }
            sb.AppendLine();
            sb.AppendLine($"  P   = 0x{r.P:X8}    L   = 0x{r.L:X8}    B   = 0x{r.B:X8}    R   = 0x{r.R:X8}");
            sb.AppendLine($"  NPC = 0x{r.Npc:X8}  DPA = 0x{r.Dpa:X8}  LC  = 0x{r.Lc:X8}");
            sb.AppendLine($"  Q   = 0x{r.Q:X8}    IRL = 0x{r.Irl:X8}  MIB = 0x{r.Mib:X8}");
            sb.AppendLine($"  SP  = 0x{r.Sp:X8}   Y   = 0x{r.Y:X8}    S   = 0x{r.S:X8}");
            sb.AppendLine($"  flags main Z={r.Zro} S={r.Sgn} C={r.Cry} O={r.Ovfl} K={r.K}");
            sb.AppendLine($"  flags micro MZ={r.MZro} MS={r.MSgn} MC={r.MCry} MO={r.MOvfl}");
            sb.AppendLine();
            // The context load reads offsets that do NOT land in the WRF (measured: +0x40, +0x44,
            // +0x48, +0x5C, +0x60). These are where they go - status, limits and the address latches.
            // Without them the table above looks like the microcode reads words and throws them away.
            sb.AppendLine("Status / limit / address registers (the destinations for the context-block");
            sb.AppendLine("offsets that do not feed a WRF slot):");
            sb.AppendLine($"  MicSts  = 0x{r.MicSts:X8}  MicTe   = 0x{r.MicTe:X8}  MicVect = 0x{r.MicVect:X8}");
            sb.AppendLine($"  AluSts  = 0x{r.AluSts:X8}  AluTe   = 0x{r.AluTe:X8}");
            sb.AppendLine($"  IduSts  = 0x{r.IduSts:X8}  IduTe   = 0x{r.IduTe:X8}");
            sb.AppendLine($"  IduLL   = 0x{r.IduLl:X8}  IduHL   = 0x{r.IduHl:X8}  IduLIMC = 0x{r.IduLimc:X8}");
            sb.AppendLine($"  ILAR    = 0x{r.Ilar:X8}  DLAR    = 0x{r.Dlar:X8}  MOD     = 0x{r.Mod:X8}");
            // NOTE: the MMS unit's PstBase/PcbBase are NOT dumped here - CpuND5000UC holds MmsUnit in a
            // private field and this measurement is not worth widening a public surface for, least of
            // all in a file another session is currently editing. The trace file records the writes
            // to those registers, which is the measurement; this is only the convenience summary.
        }
    }
}
