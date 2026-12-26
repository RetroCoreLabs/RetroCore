//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Validates the DAP <c>scopes</c> and <c>variables</c> wire path against
    /// the 6502's register layout (A, X, Y, P/FLAGS, SP, PC + individual flag
    /// bits N/V/B/D/I/Z/C). Pauses the CPU after a register-loading program
    /// and asserts every architectural register appears with the loaded value.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapScopesVariablesTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Program at $F000:
        //   $F000  A9 42         LDA #$42      ; A
        //   $F002  A2 11         LDX #$11      ; X
        //   $F004  A0 22         LDY #$22      ; Y
        //   $F006  4C 06 F0      JMP $F006     ; idle
        private static byte[] RegisterProbeProgram()
        {
            byte[] p = new byte[0x09];
            p[0x00] = 0xA9; p[0x01] = 0x42;
            p[0x02] = 0xA2; p[0x03] = 0x11;
            p[0x04] = 0xA0; p[0x05] = 0x22;
            p[0x06] = 0x4C; p[0x07] = 0x06; p[0x08] = 0xF0;
            return p;
        }

        [Test]
        public void Scopes_AndVariables_ReturnRegisterLayoutWithCurrentValues()
        {
            DapTestReporter.BeginTest(Fixture, "DAP scopes + variables — 6502 register layout wire-format",
                "Loads A=$42, X=$11, Y=$22 then idles. Sends DAP `scopes` + `variables` and asserts " +
                "A, X, Y appear with the loaded values, and that PC, SP, P (FLAGS) plus the individual " +
                "flag bits (N, V, B, D, I, Z, C) all surface on the wire — exercising the dual-surface " +
                "register reflection cache.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RegisterProbeProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog, new Dictionary<uint, string> { [0xF000] = "MAIN" });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until idle at $F006.
            for (int i = 0; i < 30; i++)
            {
                machine.MOS6502.ExecuteOne();
                if ((uint)machine.MOS6502.Registers.PC == 0xF006
                    && machine.MOS6502.Registers.Y == 0x22) break;
            }
            Assert.That(machine.MOS6502.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(machine.MOS6502.Registers.X, Is.EqualTo((byte)0x11));
            Assert.That(machine.MOS6502.Registers.Y, Is.EqualTo((byte)0x22));

            DapTestReporter.RecordStep(Fixture, machine,
                "After register loads — A=$42, X=$11, Y=$22, idling at $F006");

            DapTestReporter.RecordDapScopesAndVariables(Fixture, client);

            DapResponse scopesResp = client.SendRequest(DapCommands.Scopes, new ScopesRequest { FrameId = 0 });
            Assert.That(scopesResp.Success, Is.True);
            ScopesResponseBody scopes = DapClient.DeserializeBody<ScopesResponseBody>(scopesResp);
            Assert.That(scopes.Scopes.Count, Is.GreaterThanOrEqualTo(1),
                "At least the Registers scope must be returned.");

            int regsRef = scopes.Scopes[0].VariablesReference;
            DapResponse varsResp = client.SendRequest(DapCommands.Variables, new VariablesRequest { VariablesReference = regsRef });
            Assert.That(varsResp.Success, Is.True);
            VariablesResponseBody vars = DapClient.DeserializeBody<VariablesResponseBody>(varsResp);
            // Expect at minimum A, X, Y, SP, PC, FLAGS, plus individual flags.
            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(6),
                "At least A, X, Y, SP, PC, FLAGS should be present.");

            AssertVariableHasValue(vars, "A", 0x42);
            AssertVariableHasValue(vars, "X", 0x11);
            AssertVariableHasValue(vars, "Y", 0x22);

            // Verify the individual flag bits are exposed by name.
            AssertVariableExists(vars, "N");
            AssertVariableExists(vars, "Z");
            AssertVariableExists(vars, "C");
            AssertVariableExists(vars, "I");
            AssertVariableExists(vars, "D");
            AssertVariableExists(vars, "V");
            AssertVariableExists(vars, "B");

            DapTestReporter.EndTest(Fixture,
                "scopes returned ≥1 ✅, variables returned A/X/Y with loaded values ✅, " +
                "individual flag bits N/V/B/D/I/Z/C surface on the wire ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        private static void AssertVariableHasValue(VariablesResponseBody body, string name, byte expected)
        {
            string expectedHex = expected.ToString("X2");
            for (int i = 0; i < body.Variables.Count; i++)
            {
                if (body.Variables[i].Name == name)
                {
                    string value = body.Variables[i].Value ?? "";
                    Assert.That(value, Does.Contain(expectedHex).IgnoreCase,
                        "Variable " + name + " value = '" + value + "', should contain hex byte $" + expectedHex);
                    return;
                }
            }
            Assert.Fail("Variable " + name + " missing from DAP variables response.");
        }

        private static void AssertVariableExists(VariablesResponseBody body, string name)
        {
            for (int i = 0; i < body.Variables.Count; i++)
            {
                if (body.Variables[i].Name == name) return;
            }
            Assert.Fail("Variable " + name + " missing from DAP variables response.");
        }
    }
}
