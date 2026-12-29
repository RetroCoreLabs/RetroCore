//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Text;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>Per-handler tests for readMemory / writeMemory / disassemble.</summary>
    [TestFixture]
    public class MemoryHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _machine = MockMachine.Create();
            _machine.Bus.Load(0x1000, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x13, 0x37, 0xCA, 0xFE });

            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void Teardown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        // ── readMemory ───────────────────────────────────────────────────
        [Test]
        public void ReadMemory_RoundTripsBackingBytes()
        {
            ReadMemoryResponseBody body = _client.ReadMemory("0x1000", count: 4);
            byte[] got = Convert.FromBase64String(body.Data!);
            Assert.That(got, Is.EqualTo(new byte[] { 0xDE, 0xAD, 0xBE, 0xEF }));
            Assert.That(body.Address, Is.EqualTo("0x1000"));
        }

        [Test]
        public void ReadMemory_WithOffset_ShiftsStart()
        {
            ReadMemoryResponseBody body = _client.ReadMemory("0x1000", count: 2, offset: 4);
            byte[] got = Convert.FromBase64String(body.Data!);
            Assert.That(got, Is.EqualTo(new byte[] { 0x13, 0x37 }));
            Assert.That(body.Address, Is.EqualTo("0x1004"));
        }

        [Test]
        public void ReadMemory_ZeroCount_ReturnsEmptyPayload()
        {
            ReadMemoryResponseBody body = _client.ReadMemory("0x1000", count: 0);
            byte[] got = Convert.FromBase64String(body.Data!);
            Assert.That(got, Is.Empty);
        }

        [Test]
        public void ReadMemory_MalformedReference_Fails()
        {
            var resp = _client.SendRequest(DapCommands.ReadMemory, new ReadMemoryRequest
            {
                MemoryReference = "not-hex", Count = 4
            });
            Assert.That(resp.Success, Is.False);
        }

        /// <summary>
        /// A processor that cannot show physical memory refuses <c>phys:</c>, instead of showing the bytes at
        /// the translated address under a physical name.
        /// </summary>
        [Test]
        public void ReadMemory_PhysicalOnAProcessorWithoutIt_IsRefused()
        {
            var resp = _client.SendRequest(DapCommands.ReadMemory, new ReadMemoryRequest
            {
                MemoryReference = "phys:0x1000", Count = 4
            });
            Assert.That(resp.Success, Is.False);
            Assert.That(resp.Message, Does.Contain("physical"));
        }

        // ── writeMemory ──────────────────────────────────────────────────
        [Test]
        public void WriteMemory_RoundTripsIntoBacking()
        {
            byte[] payload = new byte[] { 0xAA, 0xBB, 0xCC };
            WriteMemoryResponseBody body = _client.WriteMemory("0x2000", Convert.ToBase64String(payload));
            Assert.That(body.BytesWritten, Is.EqualTo(3));
            Assert.That(_machine.Bus.Peek(0x2000), Is.EqualTo(0xAA));
            Assert.That(_machine.Bus.Peek(0x2001), Is.EqualTo(0xBB));
            Assert.That(_machine.Bus.Peek(0x2002), Is.EqualTo(0xCC));
        }

        [Test]
        public void WriteMemory_InvalidBase64_Fails()
        {
            var resp = _client.SendRequest(DapCommands.WriteMemory, new WriteMemoryRequest
            {
                MemoryReference = "0x2000",
                Data = "!!!!"
            });
            Assert.That(resp.Success, Is.False);
        }

        // ── disassemble ──────────────────────────────────────────────────
        [Test]
        public void Disassemble_ReturnsExactInstructionCount_AndAddressesAscend()
        {
            DisassembleResponseBody body = _client.Disassemble("0x1000", instructionCount: 8);
            Assert.That(body.Instructions, Has.Count.EqualTo(8));
            for (int i = 0; i < body.Instructions.Count - 1; i++)
            {
                uint curr = Convert.ToUInt32(body.Instructions[i].Address, 16);
                uint next = Convert.ToUInt32(body.Instructions[i + 1].Address, 16);
                Assert.That(next, Is.EqualTo(curr + 1));
            }
        }

        [Test]
        public void Disassemble_NegativeInstructionOffset_ReturnsTheLinesBefore()
        {
            // A made-up CPU whose instructions are all two bytes: the lines before 0x1008 are
            // 0x1004 and 0x1006 (DAP "instructionOffset ... can be negative").
            _machine.MockCpu.SetDisassembler(new TwoByteDisassembler());
            DisassembleResponseBody body = _client.Disassemble("0x1008", instructionCount: 4, instructionOffset: -2);
            Assert.That(body.Instructions, Has.Count.EqualTo(4));
            Assert.That(body.Instructions[0].Address, Is.EqualTo("0x1004"));
            Assert.That(body.Instructions[2].Address, Is.EqualTo("0x1008"));
            Assert.That(body.Instructions[0].Origin, Is.EqualTo("decoded"));
        }

        /// <summary>
        /// The bytes beside a listing are read as instructions, like the text: on a RISC-V with mstatus.MPRV set
        /// loads and fetches go to different pages.
        /// </summary>
        /// <param name="disassembler">
        /// False for a CPU without a disassembler, whose listing shows single bytes.
        /// </param>
        /// <param name="expected">
        /// The bytes of one line.
        /// </param>
        [TestCase(true, "77 77")]
        [TestCase(false, "77")]
        public void Disassemble_TheBytesAreThoseOfAFetch(bool disassembler, string expected)
        {
            if (disassembler) _machine.MockCpu.SetDisassembler(new TwoByteDisassembler());
            _machine.MockCpu.CodeByte = 0x77;

            DisassembleResponseBody body = _client.Disassemble("0x1000", instructionCount: 1);

            Assert.That(body.Instructions[0].InstructionBytes, Is.EqualTo(expected));
        }

        /// <summary>Every instruction two bytes long, aligned on two.</summary>
        private sealed class TwoByteDisassembler : CPU.Base.DisassemblerBase
        {
            public override int MaxInstructionLength => 2;
            public override int InstructionAlignment => 2;
            public override System.Collections.Generic.Dictionary<uint, string> Disassemble(uint startAddress, uint endAddress)
            {
                var d = new System.Collections.Generic.Dictionary<uint, string>();
                for (uint a = startAddress; a < endAddress; a += 2) d[a] = "op";
                return d;
            }
            public override string DisassembleSingleInstruction(uint address) => "op";
            public override string GetMnemonicOnly(uint address) => "op";
        }

        [Test]
        public void Disassemble_MalformedReference_Fails()
        {
            var resp = _client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "bogus",
                InstructionCount = 4,
            });
            Assert.That(resp.Success, Is.False);
        }
    }
}
