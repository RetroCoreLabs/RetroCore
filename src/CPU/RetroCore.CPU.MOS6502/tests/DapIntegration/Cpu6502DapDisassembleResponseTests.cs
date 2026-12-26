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
using RetroCore.Machines.Generic6502;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.MOS6502.Tests.DapIntegration
{
    /// <summary>
    /// Regression: the DAP <c>disassemble</c> handler must return ONE entry
    /// per 6502 instruction (1-3 bytes each), advancing by each opcode's byte
    /// length, NOT one entry per byte.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu6502DapDisassembleResponseTests
    {
        private const string Fixture = "MOS6502.DapIntegration";

        // Probe program at $F000 — mix of 1/2/3-byte opcodes:
        //   $F000  20 10 F0    JSR $F010   (3)
        //   $F003  EA          NOP         (1)
        //   $F004  A9 88       LDA #$88    (2)
        //   $F006  4C 06 F0    JMP $F006   (3)
        private static byte[] DisasmProbeProgram()
        {
            byte[] p = new byte[0x10];
            p[0x00] = 0x20; p[0x01] = 0x10; p[0x02] = 0xF0;
            p[0x03] = 0xEA;
            p[0x04] = 0xA9; p[0x05] = 0x88;
            p[0x06] = 0x4C; p[0x07] = 0x06; p[0x08] = 0xF0;
            return p;
        }

        [Test]
        public void Disassemble_AdvancesByInstructionLength_NotByOneByte()
        {
            DapTestReporter.BeginTest(Fixture, "DAP disassemble — one entry per 6502 instruction",
                "Pins the DAP `disassemble` handler contract for 6502: response entries must advance " +
                "by each instruction's actual byte length. The 3-byte JSR must produce ONE row with " +
                "InstructionBytes='20 10 F0' and the next row at $F003 (not three rows for $F000/$F001/$F002). " +
                "Regression test for a bug where the handler iterated `start + i`.");

            Generic6502Machine machine = new Generic6502Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = DisasmProbeProgram();
            machine.MountProgram(prog);

            DapResponse rraw = client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "0xF000",
                InstructionOffset = 0,
                InstructionCount = 4,
            });
            Assert.That(rraw.Success, Is.True, "disassemble request must succeed.");

            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(rraw);
            Assert.That(body.Instructions, Is.Not.Null);
            Assert.That(body.Instructions.Count, Is.GreaterThanOrEqualTo(4),
                "Expected at least 4 instruction entries.");

            // Frame 0: JSR $F010 at $F000, 3 bytes "20 10 F0"
            uint addr0 = System.Convert.ToUInt32(body.Instructions[0].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr0, Is.EqualTo((uint)0xF000));
            string bytes0 = body.Instructions[0].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes0, Is.EqualTo("2010F0"),
                "Entry 0 InstructionBytes must contain ALL 3 bytes of JSR — got '" + body.Instructions[0].InstructionBytes + "'.");

            // Frame 1: NOP at $F003, 1 byte "EA"
            uint addr1 = System.Convert.ToUInt32(body.Instructions[1].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr1, Is.EqualTo((uint)0xF003),
                "Entry 1 must be at $F003 (after the 3-byte JSR).");
            string bytes1 = body.Instructions[1].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes1, Is.EqualTo("EA"),
                "Entry 1 InstructionBytes must be the 1-byte NOP — got '" + body.Instructions[1].InstructionBytes + "'.");

            // Frame 2: LDA #$88 at $F004, 2 bytes "A9 88"
            uint addr2 = System.Convert.ToUInt32(body.Instructions[2].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr2, Is.EqualTo((uint)0xF004));
            string bytes2 = body.Instructions[2].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes2, Is.EqualTo("A988"),
                "Entry 2 must be both bytes of LDA #$88.");

            // Frame 3: JMP at $F006, 3 bytes "4C 06 F0"
            uint addr3 = System.Convert.ToUInt32(body.Instructions[3].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr3, Is.EqualTo((uint)0xF006), "Entry 3 must be at $F006.");
            string bytes3 = body.Instructions[3].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes3, Is.EqualTo("4C06F0"),
                "Entry 3 must be all 3 bytes of JMP.");

            DapTestReporter.RecordStep(Fixture, machine,
                "DAP disassemble (4 entries from $F000): "
                + body.Instructions[0].Address + " " + body.Instructions[0].InstructionBytes + " | "
                + body.Instructions[1].Address + " " + body.Instructions[1].InstructionBytes + " | "
                + body.Instructions[2].Address + " " + body.Instructions[2].InstructionBytes + " | "
                + body.Instructions[3].Address + " " + body.Instructions[3].InstructionBytes);

            DapTestReporter.EndTest(Fixture,
                "4 entries, each advances by InstructionSize ✅, multi-byte opcodes return full bytes ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
