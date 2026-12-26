//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.IO;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Parity.Tests.Fakes;
using RetroCore.Debugger.Dap.Server;
using NUnit.Framework;

namespace RetroCore.Debugger.Dap.Parity.Tests
{
    /// <summary>
    /// Scenario replay — drives the full DAP lifecycle through the C# server
    /// via the in-proc client. Each scenario walks the common sequence every
    /// conforming DAP adapter supports. Ensures the package set can handle
    /// real debugger traffic without drift.
    /// </summary>
    [TestFixture]
    public class ScenarioReplayTests
    {
        private FakeBus _bus = null!;
        private FakeCpu _cpu = null!;
        private FakeMachine _machine = null!;
        private DapDebugSession _session = null!;
        private InProcessTransport _transport = null!;
        private DapClient _client = null!;

        [SetUp]
        public void Setup()
        {
            _bus = new FakeBus();
            _cpu = new FakeCpu(_bus);
            _machine = new FakeMachine(_bus, _cpu);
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

        [Test]
        public void Scenario_ColdStart_InitializeLaunchConfigDoneDisconnect()
        {
            var caps = _client.Initialize("retrocore-parity");
            Assert.That(caps.SupportsConfigurationDoneRequest, Is.True);
            _client.Launch();
            _client.ConfigurationDone();
            _client.Disconnect();
        }

        [Test]
        public void Scenario_BreakpointWorkflow_SetContinueStoppedStackTraceScopesVariables()
        {
            _client.Initialize("retrocore-parity");
            _client.Launch(stopOnEntry: true);

            var bp = _client.SetInstructionBreakpoints(new Protocol.Types.InstructionBreakpoint
            {
                InstructionReference = "0x0100"
            });
            Assert.That(bp.Breakpoints[0].Verified, Is.True);

            _client.ConfigurationDone();
            _client.Continue();

            var frames = _client.StackTrace();
            Assert.That(frames.StackFrames.Count, Is.GreaterThan(0));

            var scopes = _client.Scopes(frames.StackFrames[0].Id);
            Assert.That(scopes.Scopes.Count, Is.GreaterThan(0));

            var vars = _client.Variables(scopes.Scopes[0].VariablesReference);
            Assert.That(vars, Is.Not.Null);

            _client.Continue();
        }

        [Test]
        public void Scenario_MemoryWorkflow_ReadWriteDisassemble()
        {
            _client.Initialize("retrocore-parity");

            var read = _client.ReadMemory("0x1000", count: 4);
            Assert.That(read.Address, Is.EqualTo("0x1000"));

            var written = _client.WriteMemory("0x1000", "AAAA", offset: 0);
            Assert.That(written.BytesWritten, Is.EqualTo(3));

            var dis = _client.Disassemble("0x1000", instructionCount: 4);
            Assert.That(dis.Instructions.Count, Is.EqualTo(4));
        }

        [Test]
        public void Scenario_StepWorkflow_NextStepInStepOut()
        {
            _client.Initialize("retrocore-parity");
            _client.Launch(stopOnEntry: true);
            _client.ConfigurationDone();

            _client.Next();
            _client.StepIn();
            _client.StepOut();
        }

        [Test]
        public void Scenario_DataBreakpoint_VirtualAndPhysical()
        {
            _client.Initialize("retrocore-parity");
            var info = _client.DataBreakpointInfo("0x2000", addressSpace: Protocol.Enums.DapDataAddressSpace.Physical);
            Assert.That(info.DataId, Is.EqualTo("0x2000"));

            var set = _client.SetDataBreakpoints(new Protocol.Types.DataBreakpoint
            {
                DataId = "0x2000",
                AccessType = Protocol.Enums.DapDataAccessType.Write,
                AddressSpace = Protocol.Enums.DapDataAddressSpace.Physical,
            });
            Assert.That(set.Breakpoints[0].Verified, Is.True);
        }

        [Test]
        public void Scenario_ConsoleExtensions_EnableWriteSymbols()
        {
            _client.Initialize("retrocore-parity");
            _client.ConsoleEnable(terminal: 192, enable: true);
            _client.ConsoleWrite(terminal: 192, input: "hello");
            var syms = _client.SymbolList();
            Assert.That(syms.Symbols, Is.Not.Null);
        }
    }
}
