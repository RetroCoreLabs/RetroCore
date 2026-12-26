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
using RetroCore.Machines.Generic8080;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Intel8080.Tests.DapIntegration
{
    /// <summary>
    /// Regression: the DAP <c>disassemble</c> handler must return ONE entry
    /// per instruction (advancing the address by the instruction's byte
    /// length), NOT one entry per byte. The bug surfaced during real-world
    /// GUI integration: requesting <c>instructionCount=20</c> at $0000 of the
    /// 22-byte test program returned every byte as a separate "instruction"
    /// row, with multi-byte opcodes split across multiple decoded rows.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class Cpu8080DapDisassembleResponseTests
    {
        private const string Fixture = "Intel8080.DapIntegration";

        // Canonical test program — same one the GUI smoke test uses:
        //   $0000  31 FF FF       LXI SP, $FFFF   (3 bytes)
        //   $0003  CD 10 00       CALL $0010      (3 bytes)
        //   $0006  76             HLT             (1 byte)
        //   $0007  3E EE          MVI A, $EE      (2 bytes)
        //   $0009  76             HLT             (1 byte)
        private static byte[] DisasmProbeProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x07;
            p[0x12] = 0x32; p[0x13] = 0xFD; p[0x14] = 0xFF;
            p[0x15] = 0xC9;
            return p;
        }

        [Test]
        public void Disassemble_AdvancesByInstructionLength_NotByOneByte()
        {
            DapTestReporter.BeginTest(Fixture, "DAP disassemble — one entry per instruction (not per byte)",
                "Pins the DAP `disassemble` handler contract: response entries must advance the address " +
                "by each instruction's actual byte length. The 3-byte `LXI SP,$FFFF` must produce ONE row " +
                "with InstructionBytes='31 FF FF' and the next row at $0003 (not three rows for $00/$01/$02). " +
                "Regression test for a bug where the handler iterated `start + i` (one byte per row).");

            Generic8080Machine machine = new Generic8080Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = DisasmProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Ram.Memory[i] = prog[i];

            DapResponse rraw = client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "0x0000",
                InstructionOffset = 0,
                InstructionCount = 5,
            });
            Assert.That(rraw.Success, Is.True, "disassemble request must succeed.");

            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(rraw);
            Assert.That(body.Instructions, Is.Not.Null);
            Assert.That(body.Instructions.Count, Is.GreaterThanOrEqualTo(5),
                "Expected at least 5 instruction entries.");

            // Frame 0: LXI SP,$FFFF at $0000, 3 bytes "31 FF FF"
            Assert.That(body.Instructions[0].Address.ToUpperInvariant(),
                Does.Contain("0").And.Match(@"^0[xX]0+$|^0[xX]0*0$"),
                "Entry 0 address must resolve to $0000.");
            string bytes0 = body.Instructions[0].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes0, Is.EqualTo("31FFFF"),
                "Entry 0 InstructionBytes must contain ALL 3 bytes of LXI SP — got '" + body.Instructions[0].InstructionBytes + "'.");

            // Frame 1: CALL $0010 at $0003, 3 bytes "CD 10 00"
            uint addr1 = System.Convert.ToUInt32(body.Instructions[1].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr1, Is.EqualTo((uint)0x0003),
                "Entry 1 must be at $0003 (after the 3-byte LXI SP).");
            string bytes1 = body.Instructions[1].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes1, Is.EqualTo("CD1000"),
                "Entry 1 InstructionBytes must contain all 3 bytes of CALL $0010 — got '" + body.Instructions[1].InstructionBytes + "'.");

            // Frame 2: HLT at $0006, 1 byte "76"
            uint addr2 = System.Convert.ToUInt32(body.Instructions[2].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr2, Is.EqualTo((uint)0x0006), "Entry 2 must be at $0006 (after the 3-byte CALL).");
            string bytes2 = body.Instructions[2].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes2, Is.EqualTo("76"), "Entry 2 must be the 1-byte HLT.");

            // Frame 3: MVI A,$EE at $0007, 2 bytes "3E EE"
            uint addr3 = System.Convert.ToUInt32(body.Instructions[3].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr3, Is.EqualTo((uint)0x0007), "Entry 3 must be at $0007 (after HLT).");
            string bytes3 = body.Instructions[3].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes3, Is.EqualTo("3EEE"),
                "Entry 3 InstructionBytes must contain both bytes of MVI A,$EE — got '" + body.Instructions[3].InstructionBytes + "'.");

            // Frame 4: HLT at $0009
            uint addr4 = System.Convert.ToUInt32(body.Instructions[4].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr4, Is.EqualTo((uint)0x0009), "Entry 4 must be at $0009.");

            DapTestReporter.RecordStep(Fixture, machine,
                "DAP disassemble (5 entries from $0000): "
                + body.Instructions[0].Address + " " + body.Instructions[0].InstructionBytes + " | "
                + body.Instructions[1].Address + " " + body.Instructions[1].InstructionBytes + " | "
                + body.Instructions[2].Address + " " + body.Instructions[2].InstructionBytes + " | "
                + body.Instructions[3].Address + " " + body.Instructions[3].InstructionBytes + " | "
                + body.Instructions[4].Address + " " + body.Instructions[4].InstructionBytes);

            DapTestReporter.EndTest(Fixture,
                "5 entries, each advances by InstructionSize ✅, multi-byte opcodes return full bytes ✅");

            string outPath = Path.Combine(TestContext.CurrentContext.WorkDirectory, "DapTestReport.md");
            DapTestReporter.WriteReport(Fixture, outPath);
            session.Detach();
            client.Dispose();
        }
    }
}
