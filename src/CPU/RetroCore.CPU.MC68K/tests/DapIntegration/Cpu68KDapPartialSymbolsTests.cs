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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Real-world symbol environments are messy: stripped binaries with zero
    /// symbols, partial maps that name some functions and not others, and
    /// overlapping entries (canonical name + alias at the same address). The
    /// DAP surface must render gracefully in all three cases — never crash,
    /// never produce empty frame names, never reject the stackTrace call.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapPartialSymbolsTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Two-deep JSR chain — MAIN→SUB1→SUB2 — used by all three variants.
        //   $1000  4E B9 00 00 10 20   JSR  ($1020).L           ; MAIN -> SUB1
        //   $1006  60 FE               BRA  *
        //   $1020  4E B9 00 00 10 40   JSR  ($1040).L           ; SUB1 -> SUB2
        //   $1026  4E 75               RTS
        //   $1040  60 FE               BRA  *                    ; SUB2 idle — pause here
        private static byte[] TwoDeepCallChain()
        {
            byte[] p = new byte[0x42];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x20;
            p[0x06] = 0x60; p[0x07] = 0xFE;
            p[0x20] = 0x4E; p[0x21] = 0xB9; p[0x22] = 0x00; p[0x23] = 0x00; p[0x24] = 0x10; p[0x25] = 0x40;
            p[0x26] = 0x4E; p[0x27] = 0x75;
            p[0x40] = 0x60; p[0x41] = 0xFE;
            return p;
        }

        [Test]
        public void NoSymbols_StackTraceRendersHexAddresses_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — stripped binary (no symbols at all)",
                "When ISymbolProvider holds zero entries, every frame name must fall back to the bare " +
                "hex PC. The DAP stackTrace request must still return successfully and the IDE must " +
                "see well-formed (non-empty) frame names.");

            (Generic68KMachine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: new MutableSymbolProvider(), stopAtPc: Origin + 0x40u);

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
                "Real maps are often partial: SUB1 is named, MAIN and SUB2 aren't. The DAP must render " +
                "SUB1's frame with its symbolic name and the other two with hex fallback labels (or " +
                "with the nearest-preceding symbol + offset for SUB2's PC).");

            MutableSymbolProvider syms = new MutableSymbolProvider();
            syms.Add(Origin + 0x20u, "SUB1");                              // intentionally NO MAIN / NO SUB2

            (Generic68KMachine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: Origin + 0x40u);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            // Frame 0 = currentPc $1040; nearest-preceding symbol is SUB1 → "SUB1+0x20".
            // Frame 1 = callSitePc $1020 = SUB1 entry → exact "SUB1".
            // Frame 2 = callSitePc $1000 — no preceding symbol → hex fallback.
            string frame0 = stack.StackFrames[0].Name ?? string.Empty;
            string frame1 = stack.StackFrames[1].Name ?? string.Empty;
            string frame2 = stack.StackFrames[2].Name ?? string.Empty;

            Assert.That(frame0, Does.Contain("SUB1"),
                "Frame 0's PC ($1040) is past SUB1 ($1020), nearest-preceding symbol — resolves to SUB1+offset.");
            Assert.That(frame0, Does.Contain("+"),
                "Offset suffix required when PC isn't at the symbol's start.");
            Assert.That(frame1, Is.EqualTo("SUB1"),
                "Frame 1 (callSitePc = $1020 = SUB1's entry) resolves to exact name 'SUB1'.");
            Assert.That(frame2.StartsWith("0x") || frame2.StartsWith("$"),
                "Frame 2's caller PC ($1000) has no preceding symbol — hex fallback. Got: " + frame2);

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Frame 0 = '" + frame0 + "' (offset rendering) OK, "
                + "Frame 1 = 'SUB1' (exact) OK, Frame 2 = '" + frame2 + "' (hex) OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        [Test]
        public void OverlappingSymbols_LastWriteWins_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — overlapping entries at the same address",
                "Real map files sometimes list multiple names for the same address (canonical + alias, " +
                "or duplicate stab entries). The MutableSymbolProvider must accept these without " +
                "throwing — last write wins — and the DAP surface must render exactly one name per frame.");

            MutableSymbolProvider syms = new MutableSymbolProvider();
            syms.Add(Origin, "MAIN");
            syms.Add(Origin + 0x20u, "first_sub1_alias");
            syms.Add(Origin + 0x20u, "SUB1");                  // last write wins
            syms.Add(Origin + 0x40u, "SUB2");

            (Generic68KMachine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: Origin + 0x40u);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            string sub1Frame = stack.StackFrames[1].Name ?? string.Empty;
            Assert.That(sub1Frame, Is.EqualTo("SUB1"),
                "Overlapping entries at $1020 resolve to the last-written name 'SUB1', not the alias.");
            Assert.That(sub1Frame, Does.Not.Contain("first_sub1_alias"),
                "The earlier alias must not appear in the rendered name.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Overlapping symbols at $1020 resolved to 'SUB1' (last write wins) OK, "
                + "no duplicate names in frames OK");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        private static (Generic68KMachine, DapDebugSession, DapClient, CallStackTracker) BuildAndRun(
            MutableSymbolProvider symbols, uint stopAtPc)
        {
            Generic68KMachine machine = new Generic68KMachine();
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
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == stopAtPc) break;
            }
            Assert.That(machine.MC68K.Registers.PC, Is.EqualTo(stopAtPc), "the program must get to the stop address within 50 instructions");
            return (machine, session, client, tracker);
        }
    }
}
