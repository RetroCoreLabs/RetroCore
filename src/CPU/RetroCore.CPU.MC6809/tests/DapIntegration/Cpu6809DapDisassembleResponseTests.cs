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
using RetroCore.Machines.Generic6809;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC6809.Tests.DapIntegration
{
    /// <summary>
    /// Regression: the DAP <c>disassemble</c> handler must return ONE entry
    /// per instruction (advancing the address by the instruction's byte
    /// length), NOT one entry per byte. The 6809 is a great regression test
    /// because instruction widths vary from 1 to 5+ bytes including the
    /// $10 / $11 prefix opcodes (SWI2 / SWI3 / LBxx).
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6809DapDisassembleResponseTests
    {
        private const string Fixture = "MC6809.DapIntegration";

        // Mixed-width program — instruction lengths 4, 3, 2, 2, 1.
        //   $F000  10 CE FF 00  LDS  #$FF00          (4 bytes — $10 prefix)
        //   $F004  BD F0 10     JSR  $F010           (3 bytes — extended)
        //   $F007  20 FE        BRA  *               (2 bytes)
        //   $F009  86 88        LDA  #$88            (2 bytes)
        //   $F00B  39           RTS                  (1 byte)
        private static byte[] DisasmProbeProgram()
        {
            byte[] p = new byte[0x0C];
            p[0x00] = 0x10; p[0x01] = 0xCE; p[0x02] = 0xFF; p[0x03] = 0x00;
            p[0x04] = 0xBD; p[0x05] = 0xF0; p[0x06] = 0x10;
            p[0x07] = 0x20; p[0x08] = 0xFE;
            p[0x09] = 0x86; p[0x0A] = 0x88;
            p[0x0B] = 0x39;
            return p;
        }

        [Test]
        public void Disassemble_AdvancesByInstructionLength_NotByOneByte()
        {
            DapTestReporter.BeginTest(Fixture, "DAP disassemble — one entry per instruction (not per byte)",
                "Pins the DAP disassemble handler contract for the 6809's variable-width opcodes. The " +
                "4-byte $10-prefixed LDS produces ONE row with all four bytes in InstructionBytes; " +
                "the 3-byte extended JSR produces ONE row of 3 bytes. Regression test for the " +
                "stepping-by-1-byte bug.");

            Generic6809Machine machine = new Generic6809Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(DisasmProbeProgram());

            DapResponse rraw = client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "0xF000",
                InstructionOffset = 0,
                InstructionCount = 5,
            });
            Assert.That(rraw.Success, Is.True, "disassemble request must succeed.");

            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(rraw);
            Assert.That(body.Instructions, Is.Not.Null);
            Assert.That(body.Instructions.Count, Is.GreaterThanOrEqualTo(5),
                "Expected at least 5 instruction entries.");

            // Entry 0: LDS #$FF00 at $F000, 4 bytes (with $10 prefix)
            uint addr0 = System.Convert.ToUInt32(
                body.Instructions[0].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr0, Is.EqualTo((uint)0xF000),
                "Entry 0 address must resolve to $F000.");
            string bytes0 = body.Instructions[0].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes0, Is.EqualTo("10CEFF00"),
                "Entry 0 InstructionBytes must contain ALL 4 bytes of LDS — got '"
                + body.Instructions[0].InstructionBytes + "'.");

            // Entry 1: JSR $F010 at $F004, 3 bytes
            uint addr1 = System.Convert.ToUInt32(
                body.Instructions[1].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr1, Is.EqualTo((uint)0xF004),
                "Entry 1 must be at $F004 (after the 4-byte LDS).");
            string bytes1 = body.Instructions[1].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes1, Is.EqualTo("BDF010"),
                "Entry 1 must contain all 3 bytes of JSR — got '"
                + body.Instructions[1].InstructionBytes + "'.");

            // Entry 2: BRA * at $F007, 2 bytes
            uint addr2 = System.Convert.ToUInt32(
                body.Instructions[2].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr2, Is.EqualTo((uint)0xF007),
                "Entry 2 must be at $F007 (after the 3-byte JSR).");
            string bytes2 = body.Instructions[2].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes2, Is.EqualTo("20FE"),
                "Entry 2 must be the 2-byte BRA-self.");

            // Entry 3: LDA #$88 at $F009, 2 bytes
            uint addr3 = System.Convert.ToUInt32(
                body.Instructions[3].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr3, Is.EqualTo((uint)0xF009),
                "Entry 3 must be at $F009.");
            string bytes3 = body.Instructions[3].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes3, Is.EqualTo("8688"),
                "Entry 3 must be the 2-byte LDA immediate.");

            // Entry 4: RTS at $F00B, 1 byte
            uint addr4 = System.Convert.ToUInt32(
                body.Instructions[4].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr4, Is.EqualTo((uint)0xF00B),
                "Entry 4 must be at $F00B.");
            string bytes4 = body.Instructions[4].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes4, Is.EqualTo("39"),
                "Entry 4 must be the single-byte RTS.");

            DapTestReporter.RecordStep(Fixture, machine,
                "DAP disassemble (5 entries from $F000):\n"
                + "  " + body.Instructions[0].Address + " " + body.Instructions[0].InstructionBytes + " " + body.Instructions[0].Instruction + "\n"
                + "  " + body.Instructions[1].Address + " " + body.Instructions[1].InstructionBytes + " " + body.Instructions[1].Instruction + "\n"
                + "  " + body.Instructions[2].Address + " " + body.Instructions[2].InstructionBytes + " " + body.Instructions[2].Instruction + "\n"
                + "  " + body.Instructions[3].Address + " " + body.Instructions[3].InstructionBytes + " " + body.Instructions[3].Instruction + "\n"
                + "  " + body.Instructions[4].Address + " " + body.Instructions[4].InstructionBytes + " " + body.Instructions[4].Instruction);

            DapTestReporter.EndTest(Fixture,
                "5 entries, each advances by InstructionSize OK, 4-byte $10-prefix LDS returns full bytes OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
