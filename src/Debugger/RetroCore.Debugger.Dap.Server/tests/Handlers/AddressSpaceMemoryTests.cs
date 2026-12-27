//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Debugger.Abstractions;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Messages;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;
using RetroCore.Machines.Base;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Memory read, write and disassembly with an address space prefix (<c>phys:</c>,
    /// <c>ispace:</c>, <c>dspace:</c>) and a program level (<c>@N</c>): handed to a machine that
    /// has <see cref="IMachineDebugMemory"/>, refused for one that has not.
    /// </summary>
    [TestFixture]
    public class AddressSpaceMemoryTests
    {
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        private void Start(MachineBase machine)
        {
            _session = new DapDebugSession();
            _session.Attach(machine);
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

        private DapResponse Read(string reference, int count, int? offset = null, sbyte pil = -1)
        {
            return _client.SendRequest(DapCommands.ReadMemory, new ReadMemoryRequest { MemoryReference = reference, Count = count, Offset = offset, Pil = pil });
        }

        // ── a machine with address spaces ────────────────────────────

        [Test]
        public void Read_WithPrefixAndLevel_IsHandedToTheMachine_AndTheAddressIsEchoedInFull()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            machine.UnreadableToReport = 2;
            Start(machine);

            DapResponse r = Read("phys:0x1000@5", count: 4, offset: 0x10);

            Assert.That(r.Success, Is.True);
            Assert.That(machine.LastReference.Space, Is.EqualTo(DebugAddressSpace.Physical));
            Assert.That(machine.LastReference.Pil, Is.EqualTo(5));
            Assert.That(machine.LastReference.Address, Is.EqualTo(0x1010u));
            ReadMemoryResponseBody body = DapClient.DeserializeBody<ReadMemoryResponseBody>(r);
            Assert.That(body.Address, Is.EqualTo("phys:0x1010@5"));
            Assert.That(body.UnreadableBytes, Is.EqualTo(2));
            Assert.That(Convert.FromBase64String(body.Data!), Is.EqualTo(new byte[] { 0x10, 0x11, 0x12, 0x13 }));
        }

        [TestCase("ispace:0x20", DebugAddressSpace.ISpace, -1)]
        [TestCase("I:0x20@0", DebugAddressSpace.ISpace, 0)]
        [TestCase("dspace:0x20@15", DebugAddressSpace.DSpace, 15)]
        [TestCase("D:0x20", DebugAddressSpace.DSpace, -1)]
        [TestCase("P:0x20", DebugAddressSpace.Physical, -1)]
        [TestCase("virt:0x20@3", DebugAddressSpace.Virtual, 3)]
        [TestCase("0x20", DebugAddressSpace.Virtual, -1)]
        public void Read_EveryPrefix_ReachesTheMachineAsItsAddressSpace(string reference, DebugAddressSpace space, int pil)
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            DapResponse r = Read(reference, count: 2);

            Assert.That(r.Success, Is.True);
            Assert.That(machine.Calls, Is.EqualTo(1));
            Assert.That(machine.LastReference.Space, Is.EqualTo(space));
            Assert.That(machine.LastReference.Pil, Is.EqualTo(pil));
            Assert.That(machine.LastReference.Address, Is.EqualTo(0x20u));
        }

        [Test]
        public void Read_TheLevelFieldOfTheRequest_WinsOverTheLevelInTheText()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            Read("dspace:0x20@3", count: 2, pil: 7);

            Assert.That(machine.LastReference.Pil, Is.EqualTo(7));
        }

        [TestCase("phys:0x20@16")]
        [TestCase("phys:")]
        [TestCase("ispace:zz")]
        public void Read_MalformedReference_Fails_AndTheMachineIsNotAsked(string reference)
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            DapResponse r = Read(reference, count: 2);

            Assert.That(r.Success, Is.False);
            Assert.That(r.Message, Does.Contain("Unparseable memoryReference"));
            Assert.That(machine.Calls, Is.EqualTo(0));
        }

        [Test]
        public void Write_IsHandedToTheMachine_AndTheAnswerSaysHowMuchItTook()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            machine.WriteLimit = 2;
            Start(machine);

            DapResponse r = _client.SendRequest(DapCommands.WriteMemory, new WriteMemoryRequest
            {
                MemoryReference = "dspace:0x40@3",
                Offset = 2,
                Data = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
            });

            Assert.That(r.Success, Is.True);
            Assert.That(machine.LastReference.Space, Is.EqualTo(DebugAddressSpace.DSpace));
            Assert.That(machine.LastReference.Pil, Is.EqualTo(3));
            Assert.That(machine.LastReference.Address, Is.EqualTo(0x42u));
            Assert.That(machine.LastWritten, Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
            Assert.That(DapClient.DeserializeBody<WriteMemoryResponseBody>(r).BytesWritten, Is.EqualTo(2));
        }

        [Test]
        public void Disassemble_IsHandedToTheMachine_LinesInItsOrder()
        {
            MockMachineWithSpaces machine = MockMachineWithSpaces.Create();
            Start(machine);

            DapResponse r = _client.SendRequest(DapCommands.Disassemble, new DisassembleRequest
            {
                MemoryReference = "ispace:0xBA60@0",
                InstructionCount = 3,
            });

            Assert.That(r.Success, Is.True);
            Assert.That(machine.LastReference.Space, Is.EqualTo(DebugAddressSpace.ISpace));
            Assert.That(machine.LastReference.Pil, Is.EqualTo(0));
            DisassembleResponseBody body = DapClient.DeserializeBody<DisassembleResponseBody>(r);
            Assert.That(body.Instructions, Has.Count.EqualTo(3));
            Assert.That(body.Instructions[0].Address, Is.EqualTo("0xBA60"));
            Assert.That(body.Instructions[0].Instruction, Is.EqualTo("INSTR0"));
            Assert.That(body.Instructions[2].Address, Is.EqualTo("0xBA62"));
            Assert.That(body.Instructions[2].Instruction, Is.EqualTo("INSTR2"));
        }

        // ── a machine without address spaces ─────────────────────────

        [TestCase("phys:0x10")]
        [TestCase("ispace:0x10")]
        [TestCase("dspace:0x10")]
        [TestCase("0x10@3")]
        public void OnAFlatMachine_APrefixOrALevel_IsRefused_ForReadWriteAndDisassemble(string reference)
        {
            Start(MockMachine.Create());
            const string refusal = "does not support address spaces or PIL-qualified addresses";

            DapResponse read = Read(reference, count: 2);
            DapResponse write = _client.SendRequest(DapCommands.WriteMemory, new WriteMemoryRequest { MemoryReference = reference, Data = Convert.ToBase64String(new byte[] { 1 }) });
            DapResponse dis = _client.SendRequest(DapCommands.Disassemble, new DisassembleRequest { MemoryReference = reference, InstructionCount = 1 });

            Assert.That(read.Success, Is.False);
            Assert.That(read.Message, Does.Contain(refusal));
            Assert.That(write.Success, Is.False);
            Assert.That(write.Message, Does.Contain(refusal));
            Assert.That(dis.Success, Is.False);
            Assert.That(dis.Message, Does.Contain(refusal));
        }

        [Test]
        public void OnAFlatMachine_TheLevelFieldOfTheRequest_IsRefusedToo()
        {
            Start(MockMachine.Create());

            DapResponse read = Read("0x10", count: 2, pil: 4);

            Assert.That(read.Success, Is.False);
            Assert.That(read.Message, Does.Contain("does not support address spaces"));
        }

        [Test]
        public void OnAFlatMachine_TheVirtualPrefix_ReadsAsABareAddress()
        {
            MockMachine machine = MockMachine.Create();
            Start(machine);

            DapResponse bare = Read("0x10", count: 4);
            DapResponse virt = Read("virt:0x10", count: 4);

            Assert.That(bare.Success, Is.True);
            Assert.That(virt.Success, Is.True);
            Assert.That(DapClient.DeserializeBody<ReadMemoryResponseBody>(virt).Data,
                Is.EqualTo(DapClient.DeserializeBody<ReadMemoryResponseBody>(bare).Data));
        }
    }
}
