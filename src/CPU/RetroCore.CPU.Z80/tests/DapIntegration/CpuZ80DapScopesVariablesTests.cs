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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Validates the DAP <c>scopes</c> and <c>variables</c> wire path against
    /// the Z80's register layout — including the main bank A/B/C/D/E/H/L. The
    /// Z80 also exposes a shadow bank (A'/B'/.../L'); the test asserts the
    /// main bank values surface and that at least the architectural-register
    /// count is reasonable.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapScopesVariablesTests
    {
        private const string Fixture = "Z80.DapIntegration";

        [Test]
        public void Scopes_AndVariables_ReturnRegisterLayoutWithCurrentValues()
        {
            DapTestReporter.BeginTest(Fixture, "DAP scopes + variables — register layout wire-format",
                "Closes the gap that the register-layout reflection cache (CpuBase.GetRegisterLayout) " +
                "isn't otherwise exercised at the DAP wire level. Loads a program that sets " +
                "A/B/C/D/E/H/L to known values, HALTs, then sends DAP `scopes` to fetch the Registers " +
                "scope and `variables` against that scope. Asserts every main-bank register appears " +
                "with the value we just loaded. Z80's shadow bank is exposed too but its initial " +
                "value depends on reset state; we don't assert on it here.");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RegisterProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

            DapTestReporter.RecordProgram(Fixture, prog, new Dictionary<uint, string> { [0x0000] = "MAIN" });

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            for (int i = 0; i < 30; i++)
            {
                machine.Z80.ExecuteOne();
                if (machine.Z80.Registers.StopMode != StopMode.NONE) break;
            }
            Assert.That(machine.Z80.Registers.A, Is.EqualTo((byte)0x42));
            Assert.That(machine.Z80.Registers.B, Is.EqualTo((byte)0x11));
            Assert.That(machine.Z80.Registers.L, Is.EqualTo((byte)0x66));

            DapTestReporter.RecordStep(Fixture, machine,
                "After HALT — every main-bank register loaded (A=$42, B=$11, C=$22, D=$33, E=$44, H=$55, L=$66)");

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
            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(7),
                "At least A, B, C, D, E, H, L plus PC / SP / FLAGS should be present.");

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

        // Program that exercises every main Z80 register (same byte pattern
        // as the 8080 — A/B/C/D/E/H/L loads are binary-compatible).
        //   $0000  31 FF FF        LD   SP, $FFFF
        //   $0003  3E 42           LD   A, $42
        //   $0005  06 11           LD   B, $11
        //   $0007  0E 22           LD   C, $22
        //   $0009  16 33           LD   D, $33
        //   $000B  1E 44           LD   E, $44
        //   $000D  26 55           LD   H, $55
        //   $000F  2E 66           LD   L, $66
        //   $0011  76              HALT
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

        /// <summary>
        /// Asserts that <paramref name="body"/> contains a variable named <paramref name="name"/> with the value
        /// <paramref name="expected"/>.
        /// </summary>
        /// <param name="body">
        /// The answer to the DAP request <c>variables</c>.
        /// </param>
        /// <param name="name">
        /// Name of the register.
        /// </param>
        /// <param name="expected">
        /// The value, which the text must contain in hexadecimal digits.
        /// </param>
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
