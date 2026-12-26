//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// CALL into a subroutine that overwrites its own return address before
    /// RETting. This is the textbook "self-modifying return" pattern real
    /// firmware uses for jump-table dispatch and trampolines. The tracker
    /// must:
    /// <list type="bullet">
    /// <item><description>handle the divergence cleanly — no crash, no IndexOutOfRangeException</description></item>
    /// <item><description>continue to respond to DAP stackTrace requests</description></item>
    /// <item><description>NOT silently render a frame that no longer matches the actual return target</description></item>
    /// </list>
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapCorruptedReturnTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Self-modifying-return program. After the CALL pushes the original
        // return-PC ($0006) onto the stack at $FFFD/$FFFE, SUB rewrites the
        // low byte from $06 to $07. RET then pulls $0007 and lands at the
        // REDIRECT slot instead of the original return site.
        //
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 10 00        CALL $0010         ; -> SUB; SP=$FFFD, mem[$FFFD]=$06, mem[$FFFE]=$00
        //   $0006  76              HLT                ; original landing — NEVER reached
        //   $0007  3E EE           MVI  A, $EE        ; REDIRECT landing — sentinel value
        //   $0009  76              HLT                ; test stops here
        //
        //   $0010  3E 07           MVI  A, $07        ; SUB: load redirect PCL
        //   $0012  32 FD FF        STA  $FFFD         ; overwrite the pushed PCL ($06 -> $07)
        //   $0015  C9              RET                ; pulls $0007 instead of $0006
        private static byte[] CorruptedReturnProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x07;
            p[0x12] = 0x32; p[0x13] = 0xFD; p[0x14] = 0xFF;
            p[0x15] = 0xC9;
            return p;
        }

        [Test]
        public void CorruptedReturnAddress_TrackerHandlesDivergenceCleanly()
        {
            DapTestReporter.BeginTest(Fixture, "Corrupted return address — RET diverts to a different PC than the CALL pushed",
                "Classic jump-table-dispatch / trampoline pattern: SUB rewrites the stored return PC, " +
                "RET pulls the rewritten address. The tracker recorded `returnPc=$0006` when the CALL " +
                "happened, but RET goes to `$0007` instead. The system must (a) not crash, (b) keep " +
                "responding to DAP stackTrace, (c) report a non-negative tracker depth, (d) eventually " +
                "drain the tracker (OnReturn pops the most recent frame regardless of the actual return PC).");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = CorruptedReturnProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapTestReporter.RecordProgramDisassembled(Fixture, prog, machine.Cpu.DebuggerDisassembler,
                new Dictionary<uint, string>
                {
                    [0x0000] = "MAIN",
                    [0x0007] = "REDIRECT",
                    [0x0010] = "SUB",
                });
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            machine.Cpu.ClearStopMode();

            // Run until HLT. CALL records returnPc=$0006 on the tracker; SUB
            // overwrites the on-stack address; RET goes to $0007 instead.
            // We must NOT crash and must end at $0007/$000A (the REDIRECT path).
            for (int i = 0; i < 50; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }

            // The probe value is the proof execution flowed through REDIRECT,
            // not through the original return-landing at $0006.
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0xEE),
                "REDIRECT path must have set A=$EE — proves the corrupted-return diverted control.");

            DapTestReporter.RecordStep(Fixture, machine,
                "After HLT at REDIRECT — A = $EE (sentinel). The CALL recorded returnPc=$0006 but "
                + "RET pulled $0007 from the rewritten stack. Tracker depth = " + tracker.Depth + ".");

            // The tracker's OnReturn is forgiving — when toPc doesn't match the
            // top frame's returnPc, it walks down looking for a match; if no
            // frame matches, it pops the top frame anyway (see CallStackTracker.OnReturn).
            // So after the RET into $0007, the tracker should have popped the
            // SUB frame even though the actual return PC differed.
            Assert.That(tracker.Depth, Is.EqualTo(0),
                "Tracker must have drained — OnReturn with mismatched toPc falls back to popping the top frame.");

            // DAP stackTrace must still respond cleanly.
            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True,
                "DAP stackTrace must succeed after corrupted-return — debugger must not crash on divergence.");
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.GreaterThanOrEqualTo(1));

            DapTestReporter.RecordDapStackTrace(Fixture, client);

            DapTestReporter.EndTest(Fixture,
                "Corrupted-return completed safely ✅, A=$EE (REDIRECT ran) ✅, tracker drained to 0 ✅, DAP stackTrace responsive ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        [Test]
        public void CorruptedReturn_TrackerSiliconDivergence_IsExplicitlyPinned()
        {
            // Per ADR 0003: when a guest rewrites a pushed return PC, the tracker
            // (CALL/RET event log) and the silicon stack (raw bytes at SP) diverge.
            // The earlier test proved we survive that divergence. This test pins
            // it head-on: WHILE inside SUB, AFTER the STA but BEFORE the RET, the
            // tracker's recorded returnPc and the silicon's about-to-pop bytes
            // disagree by exactly the corruption delta. That gap is the documented
            // limit of the pure-tracker contract — visibility is reserved for the
            // future frame-integrity marker described in ADR 0003.
            DapTestReporter.BeginTest(Fixture, "Corrupted return — tracker vs silicon divergence (pinned)",
                "Stop INSIDE SUB after `STA $FFFD` rewrites the pushed PCL but BEFORE RET. " +
                "Assert: tracker.GetStepOutTarget() still says $0006 (the original CALL-recorded " +
                "returnPc); silicon mem[$FFFD] now reads $07 (corrupted). The pure-tracker contract " +
                "intentionally leaves this gap visible only through this divergence — there is no " +
                "automatic sync. ADR 0003 documents the future frame-integrity marker.");

            Generic8080Machine machine = new Generic8080Machine();
            MutableSymbolProvider symbols = new MutableSymbolProvider();
            symbols.Add(0x0000, "MAIN");
            symbols.Add(0x0007, "REDIRECT");
            symbols.Add(0x0010, "SUB");
            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            byte[] prog = CorruptedReturnProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];
            machine.Cpu.ClearStopMode();

            // Step until PC == $0015 — the RET inside SUB, AFTER STA committed.
            for (int i = 0; i < 50; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.PC == 0x0015) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo((uint)0x0015),
                "Test setup must stop at SUB's RET ($0015), AFTER the STA $FFFD committed.");

            // What the tracker believes:
            uint? trackerReturnPc = tracker.GetStepOutTarget();
            Assert.That(trackerReturnPc.HasValue, Is.True, "Tracker holds one frame.");
            Assert.That(trackerReturnPc!.Value, Is.EqualTo((uint)0x0006),
                "Tracker's returnPc is what the CALL recorded ($0006) — pure-tracker is event-sourced.");

            // What the silicon will actually do:
            ushort sp = machine.Intel8080.Registers.State.SP;
            byte siliconLow = machine.Ram.Memory[sp];
            byte siliconHigh = machine.Ram.Memory[sp + 1];
            ushort siliconReturnPc = (ushort)(siliconLow | (siliconHigh << 8));
            Assert.That(sp, Is.EqualTo((ushort)0xFFFD));
            Assert.That(siliconLow, Is.EqualTo((byte)0x07),
                "Silicon mem[$FFFD] = $07 — corrupted by SUB's STA (was $06 at push time).");
            Assert.That(siliconReturnPc, Is.EqualTo((ushort)0x0007),
                "Silicon will actually resume at $0007 — divergence pinned.");

            // The divergence — the WHOLE POINT of this test.
            Assert.That(trackerReturnPc.Value, Is.Not.EqualTo((uint)siliconReturnPc),
                "Tracker ($0006) and silicon ($0007) DISAGREE by exactly the corruption delta. " +
                "This is the documented limit of the pure-tracker contract.");

            DapTestReporter.RecordStep(Fixture, machine,
                "Inside SUB at RET ($" + ((uint)machine.Intel8080.Registers.PC).ToString("X4") + "). "
                + "Tracker says returnPc = $" + trackerReturnPc.Value.ToString("X4") + "; "
                + "silicon mem[$" + sp.ToString("X4") + "..$" + (sp + 1).ToString("X4") + "] = $"
                + siliconLow.ToString("X2") + " $" + siliconHigh.ToString("X2")
                + " (silicon will resume at $" + siliconReturnPc.ToString("X4") + "). DIVERGENCE PINNED.");

            DapTestReporter.EndTest(Fixture,
                "tracker.returnPc = $0006 ✅, silicon-popped-PC = $0007 ✅, "
                + "explicit Not.EqualTo divergence proven ✅ — ADR 0003 limit pinned");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
        }
    }
}
