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
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;
using RetroCore.Testing;

namespace RetroCore.Machines.CPM80.Tests
{
    /// <summary>
    /// The debugger stops the CP/M-80 machine: at a data breakpoint on a plain address, and at the entry of the BDOS.
    /// </summary>
    [TestFixture]
    public sealed class Cpm80DataBreakpointTests
    {
        [Test]
        public void ADataBreakpoint_StopsTheMachine()
        {
            CPM80Machine machine = new CPM80Machine();
            LogicalDataBreakpointCheck.StopsAtTheProgramsAddress(machine, machine.Cpu, LogicalAccessProgram.For8080(0x1000, 0x1100));
            DataBreakpointFormsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(0x1000, 0x1100));
        }

        [Test]
        public void ABreakpoint_StopsTheWholeMachine()
        {
            MachineBase machine = new CPM80Machine();
            WholeMachineStopsCheck.Run(machine, machine.Cpu, AccessLoop.For8080(0x1000, 0x1100, port: 0xAA), null, "io:0xAA");
        }

        [Test]
        public void AfterABreakpoint_NothingIsLost()
            => WholeMachineStopsCheck.LosesNothing(() => new CPM80Machine(), AccessLoop.For8080(0x1000, 0x1100, port: 0xAA), null, "io:0xAA");

        /// <summary>
        /// The machine does the work of the BDOS itself when the CPU comes to 0005h. A breakpoint there stops in front of
        /// the call, and the call is done once when the CPU goes on.
        /// </summary>
        [Test]
        public void ABreakpointAtTheBdosEntry_StopsInFrontOfTheCall()
        {
            CPM80Machine machine = new CPM80Machine();
            machine.Reset();
            // MVI C,2; MVI E,'A'; CALL 0005h; JMP 0100h: writes the letter A again and again.
            machine.LoadCom(new byte[] { 0x0E, 0x02, 0x1E, 0x41, 0xCD, 0x05, 0x00, 0xC3, 0x00, 0x01 });
            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x0005" });

            Assert.That(machine.Run(50), Is.EqualTo(3), "the instructions in front of the breakpoint");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(machine.Cpu.CpuRegisters!.PC, Is.EqualTo(CPM80Machine.BdosEntry));
            Assert.That(machine.ConsoleOutput, Is.Empty);

            Assert.That(machine.Run(50), Is.Zero, "still at the breakpoint");
            Assert.That(machine.ConsoleOutput, Is.Empty);

            machine.Cpu.ClearStopMode();
            Assert.That(machine.Run(1), Is.EqualTo(1), "the call");
            Assert.That(machine.ConsoleOutput, Is.EqualTo("A"));
            Assert.That(machine.Cpu.CpuRegisters.PC, Is.EqualTo(0x0107));

            Assert.That(machine.Run(50), Is.EqualTo(4), "once round to the breakpoint");
            Assert.That(machine.ConsoleOutput, Is.EqualTo("A"));
        }
    }
}
