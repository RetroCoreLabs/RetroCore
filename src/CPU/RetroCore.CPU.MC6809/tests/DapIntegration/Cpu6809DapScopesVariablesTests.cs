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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Validates the DAP <c>scopes</c> and <c>variables</c> wire path against
    /// the 6809's register layout (A, B, D, X, Y, S, U, DP, PC, FLAGS).
    /// Pauses the CPU after a few register-modifying instructions, sends DAP
    /// requests, asserts the Registers scope returns IDE-visible variable
    /// values reflecting the CPU state.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapScopesVariablesTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Probe a sampling of 6809 registers.
        //   $F000  86 42        LDA  #$42
        //   $F002  C6 11        LDB  #$11
        //   $F004  8E 12 34     LDX  #$1234
        //   $F007  10 8E 56 78  LDY  #$5678         ($10 prefix)
        //   $F00B  CE AB CD     LDU  #$ABCD
        //   $F00E  10 CE FF 00  LDS  #$FF00
        //   $F012  20 FE        BRA  *
        private static byte[] RegisterProbeProgram()
        {
            byte[] p = new byte[0x14];
            p[0x00] = 0x86; p[0x01] = 0x42;
            p[0x02] = 0xC6; p[0x03] = 0x11;
            p[0x04] = 0x8E; p[0x05] = 0x12; p[0x06] = 0x34;
            p[0x07] = 0x10; p[0x08] = 0x8E; p[0x09] = 0x56; p[0x0A] = 0x78;
            p[0x0B] = 0xCE; p[0x0C] = 0xAB; p[0x0D] = 0xCD;
            p[0x0E] = 0x10; p[0x0F] = 0xCE; p[0x10] = 0xFF; p[0x11] = 0x00;
            p[0x12] = 0x20; p[0x13] = 0xFE;
            return p;
        }

        [Test]
        public void Scopes_AndVariables_ReturnRegisterLayoutWithCurrentValues()
        {
            DapTestReporter.BeginTest(Fixture, "DAP scopes + variables — register layout wire-format",
                "Closes the gap that the register-layout reflection cache isn't otherwise exercised " +
                "at the DAP wire level for 6809. Loads probe values into A, B, X, Y, U, S, settles " +
                "at BRA-self, then sends DAP scopes + variables and asserts every probed register " +
                "appears with the value we loaded.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RegisterProbeProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string> { [0xF000] = "MAIN" },
                origin: 0xF000);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run through the 6 register-load instructions + idle.
            for (int i = 0; i < 15; i++)
            {
                machine.MC6809.ExecuteOne();
                if ((uint)machine.MC6809.Registers.PC == 0xF012) break;
            }
            Assert.That(machine.MC6809.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(machine.MC6809.Registers.B, Is.EqualTo((byte)0x11));
            Assert.That(machine.MC6809.Registers.X, Is.EqualTo((ushort)0x1234));
            Assert.That(machine.MC6809.Registers.Y, Is.EqualTo((ushort)0x5678));
            Assert.That(machine.MC6809.Registers.U, Is.EqualTo((ushort)0xABCD));
            Assert.That(machine.MC6809.Registers.S, Is.EqualTo((ushort)0xFF00));

            DapTestReporter.RecordStep(Fixture, machine,
                "After register seeds — A=$42, B=$11, X=$1234, Y=$5678, U=$ABCD, S=$FF00.");

            DapTestReporter.RecordDapScopesAndVariables(Fixture, client);

            DapResponse scopesResp = client.SendRequest(DapCommands.Scopes, new ScopesRequest { FrameId = 0 });
            Assert.That(scopesResp.Success, Is.True);
            ScopesResponseBody scopes = DapClient.DeserializeBody<ScopesResponseBody>(scopesResp);
            Assert.That(scopes.Scopes.Count, Is.GreaterThanOrEqualTo(1),
                "At least the Registers scope must be returned.");

            int regsRef = scopes.Scopes[0].VariablesReference;
            DapResponse varsResp = client.SendRequest(DapCommands.Variables,
                new VariablesRequest { VariablesReference = regsRef });
            Assert.That(varsResp.Success, Is.True);
            VariablesResponseBody vars = DapClient.DeserializeBody<VariablesResponseBody>(varsResp);
            // 6809: A, B, D, X, Y, S, U, DP, PC, FLAGS + debug regs — 8 is conservative.
            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(8),
                "At least A/B/X/Y/S/U/PC/FLAGS should appear.");

            AssertVariableHasValue(vars, "A", "42");
            AssertVariableHasValue(vars, "B", "11");
            AssertVariableHasValue(vars, "X", "1234");
            AssertVariableHasValue(vars, "Y", "5678");
            AssertVariableHasValue(vars, "U", "ABCD");
            AssertVariableHasValue(vars, "S", "FF00");

            DapTestReporter.EndTest(Fixture,
                "scopes returned >=1 OK, variables returned >=8 registers OK, all probe values surface OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        private static void AssertVariableHasValue(VariablesResponseBody body, string name, string expectedHex)
        {
            for (int i = 0; i < body.Variables.Count; i++)
            {
                if (body.Variables[i].Name == name)
                {
                    string value = body.Variables[i].Value ?? "";
                    Assert.That(value, Does.Contain(expectedHex).IgnoreCase,
                        "Variable " + name + " value = '" + value + "', should contain hex '" + expectedHex + "'.");
                    return;
                }
            }
            Assert.Fail("Variable " + name + " missing from DAP variables response.");
        }
    }
}
