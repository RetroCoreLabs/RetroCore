//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Debugger.Symbols;
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Real-world symbol environments are messy: stripped binaries, partial
    /// maps, overlapping entries. The DAP surface must render gracefully in
    /// all three cases for the 6809 — never crash, never produce empty frame
    /// names, never reject the stackTrace call.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapPartialSymbolsTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Two-deep JSR chain — MAIN -> SUB1 -> SUB2 — used by all variants.
        //   $F000  10 CE FF 00  LDS  #$FF00
        //   $F004  BD F0 20     JSR  $F020 (SUB1)
        //   $F007  20 FE        BRA  *
        //   $F020  BD F0 40     JSR  $F040 (SUB2)
        //   $F023  39           RTS
        //   $F040  20 FE        BRA  *               ; SUB2 idle
        private static byte[] TwoDeepCallChain()
        {
            byte[] p = new byte[0x42];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x20;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x20] = 0xBD; p[0x21] = 0xF0; p[0x22] = 0x40;
            p[0x23] = 0x39;
            p[0x40] = 0x20; p[0x41] = 0xFE;
            return p;
        }

        [Test]
        public void NoSymbols_StackTraceRendersHexAddresses_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — stripped binary (no symbols at all)",
                "When ISymbolProvider holds zero entries, every frame name must fall back to the bare " +
                "hex PC. The DAP stackTrace request must still return successfully and the IDE must " +
                "see well-formed (non-empty) frame names.");

            (Generic6809Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: new MutableSymbolProvider(), stopAtPc: 0xF040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3), "Frame 0 (inside SUB2) + 2 caller frames.");

            for (int i = 0; i < stack.StackFrames.Count; i++)
            {
                string name = stack.StackFrames[i].Name ?? string.Empty;
                Assert.That(name, Is.Not.Empty,
                    "Frame " + i + " must have a non-empty name even with no symbol provider entries.");
                Assert.That(name.StartsWith("0x") || name.StartsWith("$"),
                    "Frame " + i + " name must be a hex address fallback (got '" + name + "').");
            }

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture, "All 3 frames non-empty hex labels OK, stackTrace OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        [Test]
        public void PartialSymbols_OneFunctionNamed_OthersFallBackToHex()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — only SUB1 is named",
                "Real maps are often partial: SUB1 is named, MAIN and SUB2 aren't. DAP must render " +
                "SUB1's frame with its symbolic name and the other two with hex fallback or " +
                "nearest-preceding symbol + offset.");

            MutableSymbolProvider syms = new MutableSymbolProvider();
            syms.Add(0xF020, "SUB1");          // intentionally NO MAIN / NO SUB2

            (Generic6809Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: 0xF040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            // Frame 0 = currentPc $F040; nearest-preceding symbol is SUB1 → "SUB1+offset".
            // Frame 1 = callSitePc $F020 = SUB1 entry → exact "SUB1".
            // Frame 2 = callSitePc $F000 — no preceding symbol → hex fallback.
            string frame0 = stack.StackFrames[0].Name ?? string.Empty;
            string frame1 = stack.StackFrames[1].Name ?? string.Empty;
            string frame2 = stack.StackFrames[2].Name ?? string.Empty;

            Assert.That(frame0, Does.Contain("SUB1"),
                "Frame 0's PC ($F040) is past SUB1 ($F020), nearest-preceding symbol — resolves to SUB1+offset.");
            Assert.That(frame0, Does.Contain("+"),
                "Offset suffix required when PC isn't at the symbol's start.");
            Assert.That(frame1, Is.EqualTo("SUB1"),
                "Frame 1 (callSitePc = $F020 = SUB1's entry) resolves to exact name 'SUB1'.");
            Assert.That(frame2.StartsWith("0x") || frame2.StartsWith("$"),
                "Frame 2's caller PC ($F000) has no preceding symbol — hex fallback. Got: " + frame2);

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Frame 0 = '" + frame0 + "' (offset rendering) OK, Frame 1 = 'SUB1' (exact) OK, Frame 2 = '" + frame2 + "' (hex) OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        [Test]
        public void OverlappingSymbols_LastWriteWins_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — overlapping entries at the same address",
                "Real map files sometimes list multiple names for the same address (canonical + alias). " +
                "The MutableSymbolProvider must accept these without throwing — last write wins.");

            MutableSymbolProvider syms = new MutableSymbolProvider();
            syms.Add(0xF000, "MAIN");
            syms.Add(0xF020, "first_sub1_alias");
            syms.Add(0xF020, "SUB1");                  // last write wins
            syms.Add(0xF040, "SUB2");

            (Generic6809Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: 0xF040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            string sub1Frame = stack.StackFrames[1].Name ?? string.Empty;
            Assert.That(sub1Frame, Is.EqualTo("SUB1"),
                "Overlapping entries at $F020 resolve to the last-written name 'SUB1', not the alias.");
            Assert.That(sub1Frame, Does.Not.Contain("first_sub1_alias"),
                "The earlier alias must not appear in the rendered name.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Overlapping symbols at $F020 resolved to 'SUB1' (last write wins) OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        private static (Generic6809Machine, DapDebugSession, DapClient, CallStackTracker) BuildAndRun(
            MutableSymbolProvider symbols, uint stopAtPc)
        {
            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(TwoDeepCallChain());

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 50; i++)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == stopAtPc) break;
            }
            Assert.That((uint)machine.MC6809.Registers.PC, Is.EqualTo(stopAtPc), "the program must get to the stop address within 50 instructions");
            return (machine, session, client, tracker);
        }
    }
}
