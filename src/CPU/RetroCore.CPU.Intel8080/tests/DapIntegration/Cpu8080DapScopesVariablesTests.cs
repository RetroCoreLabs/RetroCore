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
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Validates the DAP <c>scopes</c> and <c>variables</c> wire path
    /// against the 8080's register layout. Pauses the CPU at a known PC
    /// after a few register-modifying instructions, sends DAP requests,
    /// asserts the Registers scope is returned and that the IDE-visible
    /// variable values reflect the CPU state.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapScopesVariablesTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Program that exercises every main 8080 register so the variables
        // list has interesting values to inspect.
        //   $0000  31 FF FF        LXI  SP, $FFFF
        //   $0003  3E 42           MVI  A, $42
        //   $0005  06 11           MVI  B, $11
        //   $0007  0E 22           MVI  C, $22
        //   $0009  16 33           MVI  D, $33
        //   $000B  1E 44           MVI  E, $44
        //   $000D  26 55           MVI  H, $55
        //   $000F  2E 66           MVI  L, $66
        //   $0011  76              HLT
        private static byte[] RegisterProbeProgram()
        {
            return new byte[]
            {
                0x31, 0xFF, 0xFF,
                0x3E, 0x42,
                0x06, 0x11,
                0x0E, 0x22,
                0x16, 0x33,
                0x1E, 0x44,
                0x26, 0x55,
                0x2E, 0x66,
                0x76,
            };
        }

        [Test]
        public void Scopes_AndVariables_ReturnRegisterLayoutWithCurrentValues()
        {
            DapTestReporter.BeginTest(Fixture, "DAP scopes + variables — register layout wire-format",
                "Closes the gap that the register-layout reflection cache (CpuBase.GetRegisterLayout) " +
                "isn't otherwise exercised at the DAP wire level. Loads a program that sets A/B/C/D/E/H/L " +
                "to known values, HLTs, then sends DAP `scopes` to fetch the Registers scope and " +
                "`variables` against that scope. Asserts every architectural register appears with the " +
                "value we just loaded.");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RegisterProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];
            DapTestReporter.RecordProgram(Fixture, prog, new Dictionary<uint, string> { [0x0000] = "MAIN" });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run until HLT — every register is now set.
            for (int i = 0; i < 30; i++)
            {
                machine.Intel8080.ExecuteOne();
                if (machine.Intel8080.Registers.stopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Intel8080.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(machine.Intel8080.Registers.B, Is.EqualTo((byte)0x11));
            Assert.That(machine.Intel8080.Registers.L, Is.EqualTo((byte)0x66));

            DapTestReporter.RecordStep(Fixture, machine,
                "After HLT — every register loaded with a probe value (A=$42, B=$11, C=$22, D=$33, E=$44, H=$55, L=$66)");

            // Drive the scopes + variables DAP path and record the result.
            DapTestReporter.RecordDapScopesAndVariables(Fixture, client);

            // Direct assertions on scopes.
            DapResponse scopesResp = client.SendRequest(DapCommands.Scopes, new ScopesRequest { FrameId = 0 });
            Assert.That(scopesResp.Success, Is.True);
            ScopesResponseBody scopes = DapClient.DeserializeBody<ScopesResponseBody>(scopesResp);
            Assert.That(scopes.Scopes.Count, Is.GreaterThanOrEqualTo(1),
                "At least the Registers scope must be returned.");

            // Direct assertions on variables.
            int regsRef = scopes.Scopes[0].VariablesReference;
            DapResponse varsResp = client.SendRequest(DapCommands.Variables, new VariablesRequest { VariablesReference = regsRef });
            Assert.That(varsResp.Success, Is.True);
            VariablesResponseBody vars = DapClient.DeserializeBody<VariablesResponseBody>(varsResp);
            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(7),
                "At least A, B, C, D, E, H, L plus PC / SP / FLAGS should be present.");

            // Walk and assert the probe values landed on the wire.
            // Variable Value is rendered as a formatted string; we accept
            // either "$42" / "0x42" / "42" so the assertion isn't brittle
            // to formatting tweaks.
            AssertVariableHasValue(vars, "A", 0x42);
            AssertVariableHasValue(vars, "B", 0x11);
            AssertVariableHasValue(vars, "C", 0x22);
            AssertVariableHasValue(vars, "D", 0x33);
            AssertVariableHasValue(vars, "E", 0x44);
            AssertVariableHasValue(vars, "H", 0x55);
            AssertVariableHasValue(vars, "L", 0x66);

            DapTestReporter.EndTest(Fixture,
                "scopes returned ≥1 ✅, variables returned ≥7 registers ✅, all probe values surface on the wire ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }

        /// <summary>
        /// Assert that the variables list contains <paramref name="name"/>
        /// with a Value string that contains the hex byte representation of
        /// <paramref name="expected"/>. Accepts <c>"42"</c>, <c>"0x42"</c>,
        /// <c>"$42"</c>, etc. — the formatting layer is allowed to evolve.
        /// </summary>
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
    }
}
