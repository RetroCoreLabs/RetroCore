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
using RetroCore.Machines.Generic68K;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MC68K.Tests.DapIntegration
{
    /// <summary>
    /// Regression: the DAP <c>disassemble</c> handler must return ONE entry
    /// per instruction (advancing the address by the instruction's byte
    /// length), NOT one entry per byte. The 68K is the strictest test of
    /// this because instruction widths vary from 2 to 10+ bytes — getting
    /// the iterator off by a byte produces gibberish at every subsequent
    /// row.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu68KDapDisassembleResponseTests
    {
        private const string Fixture = "MC68K.DapIntegration";
        private const uint Origin = Generic68KMachine.ProgramOrigin;

        // Mixed-width program — instruction lengths 6, 2, 2, 2, 2.
        //   $1000  4E B9 00 00 10 10   JSR  ($1010).L          (6 bytes)
        //   $1006  4E 71               NOP                      (2 bytes)
        //   $1008  60 FE               BRA  *                   (2 bytes)
        //   $100A  70 88               MOVEQ #-120, D0          (2 bytes)
        //   $100C  4E 75               RTS                      (2 bytes)
        private static byte[] DisasmProbeProgram()
        {
            byte[] p = new byte[0x0E];
            p[0x00] = 0x4E; p[0x01] = 0xB9; p[0x02] = 0x00; p[0x03] = 0x00; p[0x04] = 0x10; p[0x05] = 0x10;
            p[0x06] = 0x4E; p[0x07] = 0x71;
            p[0x08] = 0x60; p[0x09] = 0xFE;
            p[0x0A] = 0x70; p[0x0B] = 0x88;
            p[0x0C] = 0x4E; p[0x0D] = 0x75;
            return p;
        }

        [Test]
        public void Disassemble_AdvancesByInstructionLength_NotByOneByte()
        {
            DapTestReporter.BeginTest(Fixture, "DAP disassemble — one entry per instruction (not per byte)",
                "Pins the DAP disassemble handler contract for 68K's variable-width opcodes. The " +
                "6-byte JSR (xxx).L must produce ONE row with all six bytes in InstructionBytes, " +
                "and the next row at $1006 (not six rows for $1000..$1005). Regression test for the " +
                "stepping-by-1-byte bug that the GUI integration surfaced.");

            Generic68KMachine machine = new Generic68KMachine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            machine.MountProgram(DisasmProbeProgram());

            DapResponse rraw = client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "0x1000",
                InstructionOffset = 0,
                InstructionCount = 5,
            });
            Assert.That(rraw.Success, Is.True, "disassemble request must succeed.");

            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(rraw);
            Assert.That(body.Instructions, Is.Not.Null);
            Assert.That(body.Instructions.Count, Is.GreaterThanOrEqualTo(5),
                "Expected at least 5 instruction entries.");

            // Entry 0: JSR ($1010).L at $1000, 6 bytes "4E B9 00 00 10 10"
            uint addr0 = System.Convert.ToUInt32(
                body.Instructions[0].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr0, Is.EqualTo(Origin),
                "Entry 0 address must resolve to $1000.");
            string bytes0 = body.Instructions[0].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes0, Is.EqualTo("4EB900001010"),
                "Entry 0 InstructionBytes must contain ALL 6 bytes of JSR (xxx).L — got '"
                + body.Instructions[0].InstructionBytes + "'.");

            // Entry 1: NOP at $1006, 2 bytes "4E 71"
            uint addr1 = System.Convert.ToUInt32(
                body.Instructions[1].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr1, Is.EqualTo(Origin + 0x06u),
                "Entry 1 must be at $1006 (after the 6-byte JSR).");
            string bytes1 = body.Instructions[1].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes1, Is.EqualTo("4E71"),
                "Entry 1 InstructionBytes must contain both bytes of NOP — got '"
                + body.Instructions[1].InstructionBytes + "'.");

            // Entry 2: BRA * at $1008, 2 bytes "60 FE"
            uint addr2 = System.Convert.ToUInt32(
                body.Instructions[2].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr2, Is.EqualTo(Origin + 0x08u),
                "Entry 2 must be at $1008 (after the 2-byte NOP).");
            string bytes2 = body.Instructions[2].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes2, Is.EqualTo("60FE"),
                "Entry 2 must be the 2-byte BRA-self.");

            // Entry 3: MOVEQ at $100A, 2 bytes "70 88"
            uint addr3 = System.Convert.ToUInt32(
                body.Instructions[3].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr3, Is.EqualTo(Origin + 0x0Au),
                "Entry 3 must be at $100A.");
            string bytes3 = body.Instructions[3].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes3, Is.EqualTo("7088"),
                "Entry 3 must be the 2-byte MOVEQ.");

            // Entry 4: RTS at $100C, 2 bytes "4E 75"
            uint addr4 = System.Convert.ToUInt32(
                body.Instructions[4].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr4, Is.EqualTo(Origin + 0x0Cu),
                "Entry 4 must be at $100C.");
            string bytes4 = body.Instructions[4].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes4, Is.EqualTo("4E75"),
                "Entry 4 must be the 2-byte RTS.");

            DapTestReporter.RecordStep(Fixture, machine,
                "DAP disassemble (5 entries from $1000):\n"
                + "  " + body.Instructions[0].Address + " " + body.Instructions[0].InstructionBytes + " " + body.Instructions[0].Instruction + "\n"
                + "  " + body.Instructions[1].Address + " " + body.Instructions[1].InstructionBytes + " " + body.Instructions[1].Instruction + "\n"
                + "  " + body.Instructions[2].Address + " " + body.Instructions[2].InstructionBytes + " " + body.Instructions[2].Instruction + "\n"
                + "  " + body.Instructions[3].Address + " " + body.Instructions[3].InstructionBytes + " " + body.Instructions[3].Instruction + "\n"
                + "  " + body.Instructions[4].Address + " " + body.Instructions[4].InstructionBytes + " " + body.Instructions[4].Instruction);

            DapTestReporter.EndTest(Fixture,
                "5 entries, each advances by InstructionSize OK, 6-byte JSR returns full bytes OK");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
