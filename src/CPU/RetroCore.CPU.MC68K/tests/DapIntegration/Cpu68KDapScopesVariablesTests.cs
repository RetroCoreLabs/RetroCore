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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Validates the DAP <c>scopes</c> and <c>variables</c> wire path against
    /// the 68000's register layout. Pauses the CPU at a known PC after a few
    /// register-modifying instructions, sends DAP requests, asserts the
    /// Registers scope is returned and that the IDE-visible variable values
    /// reflect the CPU state.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapScopesVariablesTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Program that exercises a sampling of 68K registers.
        //   $1000  70 42               MOVEQ #$42, D0
        //   $1002  72 11               MOVEQ #$11, D1
        //   $1004  74 22               MOVEQ #$22, D2
        //   $1006  76 33               MOVEQ #$33, D3
        //   $1008  41 F9 00 00 00 44   LEA ($00000044).L, A0
        //   $100E  43 F9 00 00 00 55   LEA ($00000055).L, A1
        //   $1014  45 F9 00 00 00 66   LEA ($00000066).L, A2
        //   $101A  60 FE               BRA  *
        private static byte[] RegisterProbeProgram()
        {
            byte[] p = new byte[0x1C];
            p[0x00] = 0x70; p[0x01] = 0x42;
            p[0x02] = 0x72; p[0x03] = 0x11;
            p[0x04] = 0x74; p[0x05] = 0x22;
            p[0x06] = 0x76; p[0x07] = 0x33;
            p[0x08] = 0x41; p[0x09] = 0xF9; p[0x0A] = 0x00; p[0x0B] = 0x00; p[0x0C] = 0x00; p[0x0D] = 0x44;
            p[0x0E] = 0x43; p[0x0F] = 0xF9; p[0x10] = 0x00; p[0x11] = 0x00; p[0x12] = 0x00; p[0x13] = 0x55;
            p[0x14] = 0x45; p[0x15] = 0xF9; p[0x16] = 0x00; p[0x17] = 0x00; p[0x18] = 0x00; p[0x19] = 0x66;
            p[0x1A] = 0x60; p[0x1B] = 0xFE;
            return p;
        }

        [Test]
        public void Scopes_AndVariables_ReturnRegisterLayoutWithCurrentValues()
        {
            DapTestReporter.BeginTest(Fixture, "DAP scopes + variables — register layout wire-format",
                "Closes the gap that the register-layout reflection cache (CpuBase.GetRegisterLayout) " +
                "isn't otherwise exercised at the DAP wire level for 68K. Loads probe values into " +
                "D0..D3 and A0..A2, settles at BRA-self, then sends DAP `scopes` to fetch the " +
                "Registers scope and `variables` against it. Asserts every probed register appears " +
                "with the value we just loaded.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = RegisterProbeProgram();
            machine.MountProgram(prog);
            DapTestReporter.RecordProgram(Fixture, prog,
                new Dictionary<uint, string> { [Origin] = "MAIN" },
                origin: (ushort)Origin);

            machine.Cpu.ClearStopMode();
            DapTestReporter.RecordStep(Fixture, machine, "Reset state");

            // Run through MOVEQs + LEAs — 7 register loads + BRA-self idle.
            for (int i = 0; i < 15; i++)
            {
                machine.MC68K.ExecuteOneSafe();
                if (machine.MC68K.Registers.PC == Origin + 0x1Au) break;
            }
            Assert.That(machine.MC68K.Registers.D0, Is.EqualTo(0x00000042u));
            Assert.That(machine.MC68K.Registers.D1, Is.EqualTo(0x00000011u));
            Assert.That(machine.MC68K.Registers.D2, Is.EqualTo(0x00000022u));
            Assert.That(machine.MC68K.Registers.D3, Is.EqualTo(0x00000033u));
            Assert.That(machine.MC68K.Registers.A0, Is.EqualTo(0x00000044u));
            Assert.That(machine.MC68K.Registers.A1, Is.EqualTo(0x00000055u));
            Assert.That(machine.MC68K.Registers.A2, Is.EqualTo(0x00000066u));

            DapTestReporter.RecordStep(Fixture, machine,
                "After register seeds — D0=$42, D1=$11, D2=$22, D3=$33, A0=$44, A1=$55, A2=$66.");

            // Drive the scopes + variables DAP path and record the result.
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
            // 68K has many more registers than 8080 (8 D + 7 A + 3 SP + PC + IR + SR + CCR
            // + flag fields + VBR + …). 12 is a conservative floor.
            Assert.That(vars.Variables.Count, Is.GreaterThanOrEqualTo(12),
                "At least D0..D7, A0..A6, plus stack pointers + status registers should appear.");

            AssertVariableHasValue(vars, "D0", "42");
            AssertVariableHasValue(vars, "D1", "11");
            AssertVariableHasValue(vars, "D2", "22");
            AssertVariableHasValue(vars, "D3", "33");
            AssertVariableHasValue(vars, "A0", "44");
            AssertVariableHasValue(vars, "A1", "55");
            AssertVariableHasValue(vars, "A2", "66");

            DapTestReporter.EndTest(Fixture,
                "scopes returned >=1 OK, variables returned >=12 registers OK, all probe values surface OK");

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
