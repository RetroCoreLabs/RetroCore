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
    /// Real-world symbol environments are messy: stripped binaries with
    /// zero symbols, partial maps that name some functions and not others,
    /// and overlapping/colliding entries (e.g. an alias plus the canonical
    /// name pointing at the same address). The DAP surface must render
    /// gracefully in all three cases — never crash, never produce empty
    /// frame names that confuse the IDE, never reject the stackTrace call.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapPartialSymbolsTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Two-deep CALL chain — MAIN→SUB1→SUB2 — used by all three variants.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  CD 20 00        CALL $0020
        //   $0006  76              HLT
        //   $0020  CD 40 00        CALL $0040
        //   $0023  C9              RET
        //   $0040  76              HLT                  ; pause here for stackTrace
        private static byte[] TwoDeepCallChain()
        {
            byte[] p = new byte[0x42];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x20; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x20] = 0xCD; p[0x21] = 0x40; p[0x22] = 0x00;
            p[0x23] = 0xC9;
            p[0x40] = 0x76;
            return p;
        }

        [Test]
        public void NoSymbols_StackTraceRendersHexAddresses_NoCrash()
        {
            DapTestReporter.BeginTest(Fixture, "Partial symbols — stripped binary (no symbols at all)",
                "When ISymbolProvider holds zero entries, every frame name must fall back to the bare " +
                "hex PC. The DAP `stackTrace` request must still return successfully and the IDE must " +
                "see well-formed (non-empty) frame names.");

            (Generic8080Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: new MutableSymbolProvider(), stopAtPc: 0x0040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3), "Frame 0 (inside SUB2) + 2 caller frames.");

            for (int i = 0; i < stack.StackFrames.Count; i++)
            {
                string name = stack.StackFrames[i].Name ?? string.Empty;
                Assert.That(name, Is.Not.Empty,
                    "Frame " + i + " must have a non-empty name even with no symbol provider entries.");
                // Stripped-binary frames render as bare hex PC — e.g. "0x40".
                Assert.That(name.StartsWith("0x") || name.StartsWith("$"),
                    "Frame " + i + " name must be a hex address fallback (got '" + name + "').");
            }

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture, "All 3 frames non-empty hex labels ✅, stackTrace OK ✅");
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
                "SUB1's frame with its symbolic name and the other two with hex fallback labels.");

            MutableSymbolProvider syms = new MutableSymbolProvider();
            syms.Add(0x0020, "SUB1");                              // intentionally NO MAIN / NO SUB2

            (Generic8080Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: 0x0040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            // Frames in innermost-first order:
            //   [0] SUB2 (currentPc = $0040, no symbol at/before — hex fallback)
            //         NOTE: nearest-preceding lookup returns SUB1 ($0020) — so
            //         this resolves as "SUB1+0x20" because SUB1 IS preceding.
            //         That's the documented contract: partial symbols stretch
            //         their reach via nearest-preceding lookup.
            //   [1] SUB1 (callSitePc = $0020 — resolves exactly as "SUB1")
            //   [2] MAIN (callSitePc = $0003 — no symbol at/before — hex)
            string frame0 = stack.StackFrames[0].Name ?? string.Empty;
            string frame1 = stack.StackFrames[1].Name ?? string.Empty;
            string frame2 = stack.StackFrames[2].Name ?? string.Empty;

            Assert.That(frame0, Does.Contain("SUB1"),
                "Frame 0's PC ($0040) is past SUB1 ($0020) and SUB1 is the nearest-preceding symbol, " +
                "so the name resolves to 'SUB1+0x20'.");
            Assert.That(frame0, Does.Contain("+"),
                "Offset suffix is required when PC isn't at the symbol's start.");
            Assert.That(frame1, Is.EqualTo("SUB1"),
                "Frame 1 (callSitePc = $0020 = SUB1's entry) resolves to exact name 'SUB1'.");
            Assert.That(frame2.StartsWith("0x") || frame2.StartsWith("$"),
                "Frame 2's caller PC ($0003) has no preceding symbol — hex fallback. Got: " + frame2);

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Frame 0 = '" + frame0 + "' (offset rendering) ✅, "
                + "Frame 1 = 'SUB1' (exact) ✅, "
                + "Frame 2 = '" + frame2 + "' (hex fallback) ✅");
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
            syms.Add(0x0000, "MAIN");
            syms.Add(0x0020, "first_sub1_alias");
            syms.Add(0x0020, "SUB1");                  // last write wins for name resolution
            syms.Add(0x0040, "SUB2");

            (Generic8080Machine machine, DapDebugSession session, DapClient client, CallStackTracker tracker) =
                BuildAndRun(symbols: syms, stopAtPc: 0x0040);

            DapResponse stRaw = client.SendRequest(DapCommands.StackTrace, new StackTraceRequest { ThreadId = 1 });
            Assert.That(stRaw.Success, Is.True);
            StackTraceResponseBody stack = DapClient.DeserializeBody<StackTraceResponseBody>(stRaw);
            Assert.That(stack.StackFrames.Count, Is.EqualTo(3));

            string sub1Frame = stack.StackFrames[1].Name ?? string.Empty;
            Assert.That(sub1Frame, Is.EqualTo("SUB1"),
                "Overlapping entries at $0020 resolve to the last-written name 'SUB1', not the alias.");
            Assert.That(sub1Frame, Does.Not.Contain("first_sub1_alias"),
                "The earlier alias must not appear in the rendered name.");

            DapTestReporter.RecordDapStackTrace(Fixture, client);
            DapTestReporter.EndTest(Fixture,
                "Overlapping symbols at $0020 resolved to 'SUB1' (last write wins) ✅, "
                + "no duplicate names in frames ✅");
            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);

            session.Detach();
            client.Dispose();
        }

        private static (Generic8080Machine, DapDebugSession, DapClient, CallStackTracker) BuildAndRun(
            MutableSymbolProvider symbols, uint stopAtPc)
        {
            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            machine.Cpu.SymbolProvider = symbols;
            CallStackTracker tracker = new CallStackTracker(symbols);
            machine.Cpu.CallStack = tracker;

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = TwoDeepCallChain();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            machine.Cpu.ClearStopMode();
            for (int i = 0; i < 50; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.PC == stopAtPc) break;
            }
            Assert.That(machine.Intel8080.Registers.PC, Is.EqualTo(stopAtPc), "the program must get to the stop address within 50 instructions");
            return (machine, session, client, tracker);
        }
    }
}
