//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using NUnit.Framework;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Constants;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Requests;
using RetroCore.Debugger.Dap.Protocol.Responses;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server.Tests.Fakes;

namespace RetroCore.Debugger.Dap.Server.Tests.Handlers
{
    /// <summary>
    /// Where a break point is, on a machine with one processor that tells no programs apart.
    /// </summary>
    [TestFixture]
    public sealed class BreakpointPlaceHandlerTests
    {
        private MockMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void SetUp()
        {
            _machine = MockMachine.Create();
            _session = new DapDebugSession();
            _session.Attach(_machine);
            _transport = new InProcessTransport(_session);
            _client = new DapClient(_transport);
            _transport.Open();
        }

        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _transport.Dispose();
            _session.Dispose();
        }

        [Test]
        public void Initialize_AnnouncesTheParts()
        {
            Capabilities can = _client.Initialize();
            Assert.That(can.SupportsBreakpointAddressSpace, Is.True);
            Assert.That(can.SupportsBreakpointProcessor, Is.True);
            Assert.That(can.SupportsBreakpointProgram, Is.True);
            Assert.That(can.SupportsListProcessorsRequest, Is.True);
        }

        /// <summary>
        /// A client that sends a plain address gets the answer it always got, and the space with it.
        /// </summary>
        [Test]
        public void APlainAddress_IsVirtual_AndStaysInTheFastTable()
        {
            Breakpoint set = _client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x1000" }).Breakpoints[0];
            Assert.That(set.Verified, Is.True);
            Assert.That(set.InstructionReference, Is.EqualTo("0x1000"));
            Assert.That(set.AddressSpace, Is.EqualTo(DapDataAddressSpace.Virtual));
            Assert.That(set.Processor, Is.Null, "there is only one");
            Assert.That(set.Program, Is.Null);
            Assert.That(_session.Breakpoints.Contains(0x1000), Is.True);
        }

        /// <summary>
        /// A program makes no sense for a register, an I/O port or a level of the machine.
        /// </summary>
        /// <param name="reference">
        /// What is watched.
        /// </param>
        [TestCase("reg:A#3")]
        [TestCase("io:0x10#3")]
        public void AProgramOnSomethingThatIsNotMemory_IsRefused(string reference)
        {
            Breakpoint answer = _client.SetDataBreakpoints(new DataBreakpoint { DataId = reference, AccessType = DapDataAccessType.Write }).Breakpoints[0];
            Assert.That(answer.Verified, Is.False);
            Assert.That(answer.Message, Is.Not.Empty);
        }

        [Test]
        public void OneProcessor_IsOneThread_AndIsListed()
        {
            Assert.That(_client.Threads().Threads, Has.Count.EqualTo(1));
            Assert.That(_client.Threads().Threads[0].Id, Is.EqualTo(1));
            ListProcessorsResponseBody all = (ListProcessorsResponseBody)_client.SendRequest(DapCommands.ListProcessors, new ListProcessorsRequest()).Body!;
            Assert.That(all.Processors, Has.Count.EqualTo(1));
            Assert.That(all.Processors[0].Primary, Is.True);
            Assert.That(all.Processors[0].Programs, Is.Empty);
        }
    }
}
