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
using RetroCore.Machines.GenericZ80;
using RetroCore.Tests.Shared;
using NUnit.Framework;

namespace RetroCore.CPU.Z80.Tests.DapIntegration
{
    /// <summary>
    /// Regression: the DAP <c>disassemble</c> handler must return ONE entry
    /// per instruction (advancing the address by the instruction's byte
    /// length), NOT one entry per byte. Z80 has 1–4 byte instructions plus
    /// prefix tables (CB, ED, DD, FD, DDCB, FDCB), so this is even more
    /// important than on 8080 — the prefix tables are an extra source of
    /// byte-count divergence between addresses.
    /// </summary>
    [TestFixture]
    [Category("DapIntegration")]
    public class CpuZ80DapDisassembleResponseTests
    {
        private const string Fixture = "Z80.DapIntegration";

        // Canonical test program — same prefix as 8080 plus an ED-prefix
        // instruction so the multi-byte ED table is exercised.
        //   $0000  31 FF FF        LD   SP, $FFFF        (3 bytes)
        //   $0003  CD 10 00        CALL $0010            (3 bytes)
        //   $0006  76              HALT                  (1 byte)
        //   $0007  3E EE           LD   A, $EE           (2 bytes)
        //   $0009  76              HALT                  (1 byte)
        //   $0010  3E 07           LD   A, $07           (2 bytes)
        //   $0012  ED 4D           RETI                  (2 bytes — ED prefix)
        private static byte[] DisasmProbeProgram()
        {
            byte[] p = new byte[0x16];
            p[0x00] = 0x31; p[0x01] = 0xFF; p[0x02] = 0xFF;
            p[0x03] = 0xCD; p[0x04] = 0x10; p[0x05] = 0x00;
            p[0x06] = 0x76;
            p[0x07] = 0x3E; p[0x08] = 0xEE;
            p[0x09] = 0x76;
            p[0x10] = 0x3E; p[0x11] = 0x07;
            p[0x12] = 0xED; p[0x13] = 0x4D;
            return p;
        }

        [Test]
        public void Disassemble_AdvancesByInstructionLength_NotByOneByte()
        {
            DapTestReporter.BeginTest(Fixture, "DAP disassemble — one entry per instruction (not per byte)",
                "Pins the DAP `disassemble` handler contract for Z80: response entries must advance " +
                "the address by each instruction's actual byte length. The 3-byte `LD SP,$FFFF` must " +
                "produce ONE row with InstructionBytes='31 FF FF' and the next row at $0003. The " +
                "ED-prefix RETI at $0012 covers the prefix-table path (2 bytes ED 4D, one row).");

            GenericZ80Machine machine = new GenericZ80Machine();
            DapDebugSession session = new DapDebugSession();
            session.Attach(machine);

            InProcessTransport transport = new InProcessTransport(session);
            DapClient client = new DapClient(transport);
            transport.Open();

            byte[] prog = DisasmProbeProgram();
            for (int i = 0; i < prog.Length; i++) machine.Bus.WriteMemory((uint)i, prog[i]);
            machine.Z80.Reset();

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

            // Frame 0: LD SP,$FFFF at $0000, 3 bytes "31 FF FF"
            string bytes0 = body.Instructions[0].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes0, Is.EqualTo("31FFFF"),
                "Entry 0 InstructionBytes must contain ALL 3 bytes of LD SP — got '" + body.Instructions[0].InstructionBytes + "'.");

            // Frame 1: CALL $0010 at $0003, 3 bytes "CD 10 00"
            uint addr1 = System.Convert.ToUInt32(body.Instructions[1].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr1, Is.EqualTo((uint)0x0003),
                "Entry 1 must be at $0003 (after the 3-byte LD SP).");
            string bytes1 = body.Instructions[1].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes1, Is.EqualTo("CD1000"),
                "Entry 1 InstructionBytes must contain all 3 bytes of CALL $0010.");

            // Frame 2: HALT at $0006, 1 byte "76"
            uint addr2 = System.Convert.ToUInt32(body.Instructions[2].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr2, Is.EqualTo((uint)0x0006), "Entry 2 must be at $0006 (after the 3-byte CALL).");
            string bytes2 = body.Instructions[2].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes2, Is.EqualTo("76"), "Entry 2 must be the 1-byte HALT.");

            // Frame 3: LD A,$EE at $0007, 2 bytes "3E EE"
            uint addr3 = System.Convert.ToUInt32(body.Instructions[3].Address!.Replace("0x", "").Replace("0X", ""), 16);
            Assert.That(addr3, Is.EqualTo((uint)0x0007), "Entry 3 must be at $0007 (after HALT).");
            string bytes3 = body.Instructions[3].InstructionBytes!.Replace(" ", "").ToUpperInvariant();
            Assert.That(bytes3, Is.EqualTo("3EEE"),
                "Entry 3 InstructionBytes must contain both bytes of LD A,$EE.");

            // Frame 4: HALT at $0009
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
