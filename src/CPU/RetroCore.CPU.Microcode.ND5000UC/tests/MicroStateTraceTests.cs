//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Text;
using RetroCore.CPU.Microcode.ND5000UC.OctobusStub;
using NUnit.Framework;

namespace RetroCore.CPU.Microcode.ND5000UC.Tests
{
    /// <summary>
    /// Proves the microword STATE-CHANGE trace actually records the real B30 startup in enough
    /// detail to serve as a specification for the high-level (macrocode) CPU.
    ///
    /// The point of the trace (Ronny, 2026-08-24): we have no IMAP/OMAP PROMs, so we cannot read
    /// off how the real machine decodes anything. What we CAN do is watch the real microcode run
    /// and copy the behaviour. That only works if the log is complete and honest, so these tests
    /// check the properties that make it usable rather than just "it produced some output":
    /// addresses in octal, labels resolved from the real .LABE file, register deltas present, and
    /// nothing emitted for a halted CPU.
    /// </summary>
    [TestFixture]
    public class MicroStateTraceTests
    {
        /// <summary>Loads the real B30 control store into a fresh CPU with a stub ACCP.</summary>
        /// <param name="stub">The ACCP stub, pre-loaded with the boot handshake replies.</param>
        /// <returns>A CPU parked at the cold-reset vector.</returns>
        private static CpuND5000UC NewBootCpu(out StubAccpController stub)
        {
            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            cpu.Memory = new ArrayMicroMemory(256 * 1024);
            stub = new StubAccpController(cpu.Regs.Access);
            // CPU_READ interrogates the ACCP during startup - same handshake as BootTests.
            for (int i = 0; i < 8; i++)
            {
                stub.EnqueueAobReply(0, trap: false);
            }
            cpu.State.Mpc = 0;
            return cpu;
        }

        /// <summary>Path to the real label cross-reference shipped beside the control store.</summary>
        private static string LabePath => Path.Combine(
            TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.LABE");

        /// <summary>
        /// Traces the real cold boot and checks the log is a usable record: lines produced, control
        /// store addresses in octal, register deltas shown, and labels resolved from the .LABE file.
        /// </summary>
        [Test]
        public void Trace_OfRealColdBoot_RecordsAddressesLabelsAndRegisterDeltas()
        {
            CpuND5000UC cpu = NewBootCpu(out _);
            var sw = new StringWriter();
            using (var trace = new MicroStateTrace(sw, LabePath))
            {
                cpu.StateTrace = trace;
                for (int tick = 0; tick < 20000 && cpu.State.Stopped == 0; tick++)
                {
                    cpu.Tick();
                }
                cpu.StateTrace = null;
                trace.Flush();

                Assert.That(trace.Ticks, Is.GreaterThan(0), "the trace saw no ticks at all");
                Assert.That(trace.Lines, Is.GreaterThan(0),
                    "the real boot changed no register the trace watches - that cannot be right");
            }

            string log = sw.ToString();
            string[] lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries);

            // Show the reader what the instrument actually produces - this IS the deliverable.
            TestContext.Out.WriteLine($"----- first 60 of {lines.Length} trace lines -----");
            for (int i = 0; i < lines.Length && i < 60; i++)
            {
                TestContext.Out.WriteLine(lines[i].TrimEnd());
            }

            // Every line must carry an octal CS address.
            for (int i = 0; i < lines.Length && i < 200; i++)
            {
                Assert.That(lines[i], Does.Contain("CS="),
                    $"line {i} has no control-store address: {lines[i]}");
            }

            // At least one line must show a register delta - otherwise the diff is not working.
            Assert.That(log, Does.Contain("->"), "no register delta appears anywhere in the trace");

            // The label table must resolve the cold-start routine, which is what proves the .LABE
            // parse (octal, asterisk-marked defining address) is correct.
            //
            // THE LABEL IS INIT_SAMSON, NOT "INIT_ND5000". Fixed 2026-08-31: this asserted
            // INIT_ND5000, which does not exist in MICRO-5800-B30.LABE and never did - the file
            // has INIT, INIT_1..3, INIT_ADRP, INIT_CLRSTS, INIT_FROM17, INIT_REG, INIT_SAMSON
            // and INIT_SAM_1. INIT_SAMSON is the right one on its own evidence: the label table
            // shows it DEFINED at 014517 and REFERENCED from 000000, i.e. it is the cold-boot
            // entry, and the trace this test prints reaches it on tick 2 as
            // "CS=014517(INIT_SAMSON)".
            //
            // So the parse this test exists to prove was WORKING THE WHOLE TIME - MASTER_CLEAR,
            // INIT_SAMSON and INIT_SAMSON+1 all resolved. Only the expected NAME was wrong, which
            // made a working instrument look broken. A test that fails for a reason unrelated to
            // its subject teaches the reader to distrust the subject.
            Assert.That(log, Does.Contain("INIT_SAMSON"),
                "the .LABE label table did not resolve INIT_SAMSON (defined 014517, referenced "
                + "from 000000 = the cold-boot entry) - the boot trace should run through it");
        }

        /// <summary>
        /// THE REPLAY SPEC: traces a COMPLETE mailbox message cycle on the real microcode - IDLE
        /// finds work at the doorbell, walks to the message, dispatches MICFU 01 (3RMICV), answers
        /// it and returns to the poll loop - and writes the whole thing out as a state-change log.
        ///
        /// This is the artifact the macrocode (high-level) CPU has to reproduce. We have no IMAP/OMAP,
        /// so the only honest source for "what does the real machine do when a message arrives" is the
        /// real machine doing it. The assertions here are deliberately about the SHAPE of the run
        /// (it reached the answer, it passed through the message spine, the log records state changes)
        /// rather than pinning exact tick numbers, which would make the test brittle without making
        /// it more truthful.
        ///
        /// Setup mirrors MailboxIdleTests exactly - the comm block, the X500DF header at the
        /// image-baked 0x2000 base, and the message field offsets (N5STA at byte 4, MICFU at byte 12).
        /// </summary>
        [Test]
        public void Trace_OfAFullMailboxMessageCycle_IsTheMacrocodeReplaySpec()
        {
            const int IdleAddress = 0x29B8;   // octal 024670 - the IDLE mailbox poll loop
            const uint ExtBlock = 0x1000;     // per-CPU extension block
            const uint HeaderBase = 0x2000;   // X500DF global header - baked into START_MESS (CS 000026)
            const uint Message = 0x2800;      // the message itself
            const uint RingBase = 0x3000;     // X5FIF ring

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);

            // srf comm block: #CPUDF (0o2017) -> extension block, FIFOB (0o2002) -> ring base,
            // 0o2001 = ring capacity (zero here wraps X5FYL on every insert), 0o2006 = SYSPAR word 1.
            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            // X5BEX (word 0) = message address; X5ACT (halfword 5 = byte 0x0A) = 0 means WORK TO DO.
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);

            // Global header: queue lock free, X5HEN/X5FYL zero, X5MXF = ring capacity.
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);

            // The message: LINK = -1 (end of chain), N5STA = 1 (MSGN500), MICFU = 1 (3RMICV).
            // Note the byte offsets - N5STA at +4 and MICFU at +12 - which is the SAME anchor that
            // settled the ADACT direct-vs-(n-4) question on 2026-08-24.
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 12, 2, 1);

            cpu.State.Mpc = IdleAddress;

            var sw = new StringWriter();
            bool answered = false;
            using (var trace = new MicroStateTrace(sw, LabePath))
            {
                cpu.StateTrace = trace;
                try
                {
                    for (int tick = 0; tick < 40000 && cpu.State.Stopped == 0; tick++)
                    {
                        cpu.Tick();
                        // N5STA := 3 (ANSWER) and back in the poll loop = one complete cycle.
                        if (mem.Read(Message + 4, 2) == 3
                            && cpu.State.Mpc >= 0x29B8 && cpu.State.Mpc <= 0x29D3)
                        {
                            answered = true;
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    // An unimplemented microword names the next thing to build - keep the trace.
                    TestContext.Out.WriteLine($"RUN THREW: {ex.GetType().Name}: {ex.Message}");
                }
                cpu.StateTrace = null;
                trace.Flush();
                TestContext.Out.WriteLine($"ticks={trace.Ticks} lines={trace.Lines} answered={answered}");
            }

            string log = sw.ToString();
            string[] lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            TestContext.Out.WriteLine($"----- {lines.Length} trace lines for one 3RMICV message cycle -----");
            for (int i = 0; i < lines.Length; i++)
            {
                TestContext.Out.WriteLine(lines[i].TrimEnd());
            }

            Assert.That(answered, Is.True,
                "the real microcode did not complete a 3RMICV message cycle - see the trace above");
            Assert.That(lines.Length, Is.GreaterThan(0), "a completed message cycle produced no trace");
            // The message spine must appear: MSG_LINK* are the walk-to-the-message routines.
            Assert.That(log, Does.Contain("MSG_LINK"),
                "the trace never passed through the MSG_LINK message-walk spine");
        }

        /// <summary>
        /// THE CONTEXT-LOAD CONTRACT: traces a MSG_START (MICFU 0o23) so the exact "register magic"
        /// the microcode performs when a process is started is recorded rather than guessed.
        ///
        /// This is the piece the high-level CPU most needs and least has. Starting the swapper means
        /// the microcode loads a process context out of a PCB - and which register comes from which
        /// PCB offset is a contract nothing on the macrocode side can invent. So: seed the PCB with a
        /// DISTINCT marker per field, run the real microcode, and let the trace and the final register
        /// file say where each marker ended up. A marker that appears in a register is proof of that
        /// field's destination; a marker that appears nowhere is proof the field is NOT loaded here.
        ///
        /// PCB geometry (nd5000-microcode skill, verified): base = SRF17 * 256 + 0x800, where
        /// SRF17 = X5CPU + 1 (dispatch prologue 015211). With X5CPU = 0 the base is 0x900.
        /// Field offsets: +0x00 P, +0x04 L, +0x10.. X1-X4, +0x20.. A1-A4, +0x30.. E1-E4.
        /// </summary>
        [Test]
        public void Trace_OfMsgStartContextLoad_RecordsWhichRegisterComesFromWhichPcbOffset()
        {
            const int IdleAddress = 0x29B8;
            const uint ExtBlock = 0x1000;
            const uint HeaderBase = 0x2000;
            const uint Message = 0x2800;
            const uint RingBase = 0x3000;
            const uint PcbBase = 0x900;    // SRF17(=X5CPU+1=1) * 256 + 0x800

            CpuND5000UC cpu = new CpuND5000UC();
            cpu.Cs.LoadImage(Path.Combine(
                TestContext.CurrentContext.TestDirectory, "MC", "MICRO-5800-B30.DATA"));
            ArrayMicroMemory mem = new ArrayMicroMemory(256 * 1024);
            cpu.Memory = mem;
            _ = new StubAccpController(cpu.Regs.Access);

            cpu.Regs.Srf[0x40F] = ExtBlock;
            cpu.Regs.Srf[0x402] = RingBase;
            cpu.Regs.Srf[0x401] = 8;
            cpu.Regs.Srf[0x406] = 0;

            // Mailbox geography + a MSG_START message (MICFU 0o23, X5CPU = 0).
            mem.Write(ExtBlock + 0, 4, Message);
            mem.Write(ExtBlock + 0x0A, 2, 0);
            mem.Write(HeaderBase + 0, 4, 0);
            mem.Write(HeaderBase + 6, 2, 0);
            mem.Write(HeaderBase + 8, 2, 0);
            mem.Write(HeaderBase + 10, 2, 8);
            mem.Write(Message + 0, 4, 0xFFFFFFFF);
            mem.Write(Message + 4, 2, 1);
            mem.Write(Message + 8, 2, 0);
            mem.Write(Message + 12, 2, 0x13);

            // One distinct marker per PCB field. The low byte encodes the byte offset, so a value
            // seen in a register names the offset it came from with no bookkeeping.
            mem.Write(PcbBase + 0x00, 4, 0xC0DE0000);   // P
            mem.Write(PcbBase + 0x04, 4, 0xC0DE0004);   // L
            // B and R: the functional CpuND500's register-block order says 2=B, 3=R, i.e. bytes
            // 0x08 and 0x0C. They were NOT seeded in the first run, so they were untested rather
            // than absent - seed them so the head of the block is measured, not assumed.
            mem.Write(PcbBase + 0x08, 4, 0xC0DE0008);   // B (register-block index 2)
            mem.Write(PcbBase + 0x0C, 4, 0xC0DE000C);   // R (register-block index 3)
            for (uint i = 0; i < 4; i++)
            {
                mem.Write(PcbBase + 0x10 + i * 4, 4, 0xC0DE0010 + i * 4);   // X1-X4
                mem.Write(PcbBase + 0x20 + i * 4, 4, 0xC0DE0020 + i * 4);   // A1-A4
                mem.Write(PcbBase + 0x30 + i * 4, 4, 0xC0DE0030 + i * 4);   // E1-E4
            }
            // Indexes 16-24 of the ND-500 register block (ST1 ST2 PS TOS LL HL THA CED CAD) would sit
            // at +0x40..+0x60 if the block continued contiguously. They are seeded here to find out
            // whether MSG_START loads them AT ALL - the microword CPU has no named ST1/ST2/THA
            // registers (CED/CAD live in the PCB's DIT region at +0xCC/+0xCD, MmsUnit.cs:206/209), so
            // a WRF-only check could never see them. The scan below therefore sweeps the ENTIRE SRF
            // as well, so "did not land in WRF" is not mistaken for "was not loaded".
            for (uint i = 0; i < 9; i++)
            {
                mem.Write(PcbBase + 0x40 + i * 4, 4, 0xC0DE0040 + i * 4);
            }

            cpu.State.Mpc = IdleAddress;

            var sw = new StringWriter();
            bool answered = false;
            bool expectedEndOfMemory = false;
            using (var trace = new MicroStateTrace(sw, LabePath))
            {
                cpu.StateTrace = trace;
                try
                {
                    for (int tick = 0; tick < 40000 && cpu.State.Stopped == 0; tick++)
                    {
                        cpu.Tick();
                        if (mem.Read(Message + 4, 2) == 3)
                        {
                            answered = true;
                            break;
                        }
                    }
                }
                catch (IndexOutOfRangeException)
                {
                    // EXPECTED, and it must NOT be avoided by stopping early. Once the context is
                    // loaded, EXECUTE jumps to P - which here holds a MARKER, not a real address, so
                    // the fetch runs off the end of memory. MEASURED: P is loaded FIRST, so breaking
                    // out as soon as P holds its marker cuts the load short and only 3 of the 14
                    // markers ever land (tried 2026-08-24 - it looked tidier and silently destroyed
                    // the measurement). Running into the throw is what lets all 14 land.
                    // Only THIS exception type is tolerated; anything else propagates and fails.
                    expectedEndOfMemory = true;
                }
                cpu.StateTrace = null;
                trace.Flush();
                TestContext.Out.WriteLine($"ticks={trace.Ticks} lines={trace.Lines} answered={answered}");
            }

            // Where did each marker land? This table IS the context-load contract.
            TestContext.Out.WriteLine("---- marker -> register (the context-load contract) ----");
            int found = 0;
            for (int i = 0; i < 24; i++)
            {
                uint v = cpu.Regs.Wrf[i];
                if ((v & 0xFFFF0000u) == 0xC0DE0000u)
                {
                    TestContext.Out.WriteLine($"  WRF[{i}] {WrfName(i),-4} = {v:X8}  <- PCB+0x{v & 0xFFFF:X2}");
                    found++;
                }
            }
            if ((cpu.Regs.P & 0xFFFF0000u) == 0xC0DE0000u)
            {
                TestContext.Out.WriteLine($"  P            = {cpu.Regs.P:X8}  <- PCB+0x{cpu.Regs.P & 0xFFFF:X2}");
                found++;
            }
            if ((cpu.Regs.L & 0xFFFF0000u) == 0xC0DE0000u)
            {
                TestContext.Out.WriteLine($"  L            = {cpu.Regs.L:X8}  <- PCB+0x{cpu.Regs.L & 0xFFFF:X2}");
                found++;
            }
            // B and R complete the head of the ND-500 register block (indexes 2 and 3).
            if ((cpu.Regs.B & 0xFFFF0000u) == 0xC0DE0000u)
            {
                TestContext.Out.WriteLine($"  B            = {cpu.Regs.B:X8}  <- PCB+0x{cpu.Regs.B & 0xFFFF:X2}");
                found++;
            }
            else
            {
                TestContext.Out.WriteLine($"  B            = {cpu.Regs.B:X8}  (NOT loaded from the PCB)");
            }
            if ((cpu.Regs.R & 0xFFFF0000u) == 0xC0DE0000u)
            {
                TestContext.Out.WriteLine($"  R            = {cpu.Regs.R:X8}  <- PCB+0x{cpu.Regs.R & 0xFFFF:X2}");
                found++;
            }
            else
            {
                TestContext.Out.WriteLine($"  R            = {cpu.Regs.R:X8}  (NOT loaded from the PCB)");
            }
            TestContext.Out.WriteLine($"  markers landed: {found}");

            // FULL-STATE SWEEP for the +0x40.. markers (register-block indexes 16-24). Scanning all
            // 4096 SRF words as well as WRF means a marker that landed ANYWHERE in the microword
            // CPU's state is found; only then does "absent" mean "not loaded".
            TestContext.Out.WriteLine("---- indexes 16-24 (+0x40..+0x60): did they land anywhere? ----");
            int high = 0;
            for (uint off = 0x40; off <= 0x60; off += 4)
            {
                uint marker = 0xC0DE0000u + off;
                string where = "(nowhere)";
                for (int i = 0; i < 24 && where[0] == '('; i++)
                {
                    if (cpu.Regs.Wrf[i] == marker) where = $"WRF[{i}] {WrfName(i)}";
                }
                for (int i = 0; i < cpu.Regs.Srf.Length && where[0] == '('; i++)
                {
                    if (cpu.Regs.Srf[i] == marker) where = $"SRF 0o{Convert.ToString(i, 8)}";
                }
                if (cpu.Regs.P == marker) where = "P";
                if (cpu.Regs.L == marker) where = "L";
                if (cpu.Regs.B == marker) where = "B";
                if (cpu.Regs.R == marker) where = "R";
                if (where[0] != '(') high++;
                TestContext.Out.WriteLine($"  PCB+0x{off:X2} (block index {off / 4}) -> {where}");
            }
            TestContext.Out.WriteLine($"  of the 9 high-index markers, {high} landed somewhere in CPU state");

            string log = sw.ToString();
            string[] lines = log.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            TestContext.Out.WriteLine($"---- {lines.Length} trace lines; those touching the PCB or loading a marker ----");
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].Contains("C0DE") || lines[i].Contains("CNTXT") || lines[i].Contains("MSG_START"))
                {
                    TestContext.Out.WriteLine(lines[i].TrimEnd());
                }
            }

            Assert.That(lines.Length, Is.GreaterThan(0), "MSG_START produced no trace at all");
            TestContext.Out.WriteLine($"answered={answered} ranToEndOfMemory={expectedEndOfMemory}");

            // MEASURED 2026-08-24 on the real B30: all 14 context fields load, at the geometry the
            // skill documents - P@+0x00, L@+0x04, X1-X4@+0x10.., A1-A4@+0x20.., E1-E4@+0x30...
            // Pinned as a REGRESSION GUARD, not as an assumption: if a change to the context load
            // drops or moves a field, this is where it shows up, and the printed table above says
            // exactly which marker went missing.
            Assert.That(found, Is.GreaterThanOrEqualTo(14),
                "the MSG_START context load did not place the 14 known PCB markers (P, L, X1-X4, "
                + "A1-A4, E1-E4) - see the table above for which register/offset pair is missing. "
                + "B@+0x08 and R@+0x0C are reported separately and are NOT part of this floor until "
                + "measured - see the printed table for whether they load.");
        }

        /// <summary>WRF name in A/B-operand ENCODING order (see MicroStateTrace).</summary>
        private static string WrfName(int i)
        {
            string[] n =
            {
                "X1", "X2", "X3", "X4", "A1", "A2", "A3", "A4",
                "SC1", "SC2", "SC3", "SC4", "E1", "E2", "E3", "E4",
                "SC5", "SC6", "SC7", "SC10", "SC11", "SC12", "SC13", "SC14",
            };
            return i >= 0 && i < n.Length ? n[i] : i.ToString();
        }

        /// <summary>
        /// A halted CPU must produce no trace lines. Tick returns early when stopped, so a tracer
        /// that recorded anything here would be logging words that never executed.
        /// </summary>
        [Test]
        public void Trace_OfStoppedCpu_RecordsNothing()
        {
            CpuND5000UC cpu = NewBootCpu(out _);
            cpu.State.Stopped = 1;

            var sw = new StringWriter();
            using (var trace = new MicroStateTrace(sw))
            {
                cpu.StateTrace = trace;
                for (int i = 0; i < 100; i++)
                {
                    cpu.Tick();
                }
                cpu.StateTrace = null;
                Assert.That(trace.Ticks, Is.Zero, "a stopped CPU must not be traced");
                Assert.That(trace.Lines, Is.Zero, "a stopped CPU must not emit trace lines");
            }
            Assert.That(sw.ToString(), Is.Empty);
        }

        /// <summary>
        /// With no tracer attached the CPU must behave identically. This guards the instrument
        /// against the worst failure a diagnostic can have: changing the thing it measures.
        /// </summary>
        [Test]
        public void Trace_DoesNotChangeExecution()
        {
            CpuND5000UC untraced = NewBootCpu(out _);
            for (int i = 0; i < 5000 && untraced.State.Stopped == 0; i++)
            {
                untraced.Tick();
            }

            CpuND5000UC traced = NewBootCpu(out _);
            var sw = new StringWriter();
            using (var trace = new MicroStateTrace(sw))
            {
                traced.StateTrace = trace;
                for (int i = 0; i < 5000 && traced.State.Stopped == 0; i++)
                {
                    traced.Tick();
                }
                traced.StateTrace = null;
            }

            Assert.That(traced.State.Mpc, Is.EqualTo(untraced.State.Mpc),
                "tracing changed where the microprogram ended up");
            for (int i = 0; i < 24; i++)
            {
                Assert.That(traced.Regs.Wrf[i], Is.EqualTo(untraced.Regs.Wrf[i]),
                    $"tracing changed WRF[{i}]");
            }
            Assert.That(traced.Regs.P, Is.EqualTo(untraced.Regs.P), "tracing changed P");
        }
    }
}
