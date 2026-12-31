//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Events;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.TDV2200.Tests
{
    /// <summary>
    /// A break point on the Z80 of the graphics board, over the connection to the terminal.
    /// </summary>
    [TestFixture]
    public sealed class Tdv2200BoardBreakpointTests
    {
        private const int StartUp = 200_000;
        private const uint Program = 0xF000;

        private static readonly byte[] s_program = { 0xF3, 0x00, 0x00, 0x18, 0xFC };

        /// <summary>
        /// The machine comes back from the run with the Z80 in front of the instruction, and goes on from there.
        /// </summary>
        [Test]
        public void ABreakpointOnTheZ80_StopsTheTerminal_AndItGoesOn()
        {
            TDV2200Machine machine = new TDV2200Machine();
            // The user's saved set-up must stay out of reach.
            machine.NvramDirectoryOverride = Path.Combine(Path.GetTempPath(), "RetroCore.TDV2200.BoardBreakpointTests", Guid.NewGuid().ToString("N"));
            CpuBase z80 = machine.GetDebuggableCpus()[1].Cpu;
            machine.Run(StartUp);
            Assert.That(z80.TotalInstructionsExecuted, Is.GreaterThan(0), "the Z80 runs");

            using DapDebugSession session = new DapDebugSession();
            session.Attach(machine);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            List<StoppedEventBody> stops = new List<StoppedEventBody>();
            client.Stopped += stops.Add;
            transport.Open();
            // The program in the board's work RAM: DI, NOP, NOP, JR back to the first NOP.
            for (int i = 0; i < s_program.Length; i++) z80.WriteByteForDebugger(Program + (uint)i, s_program[i]);
            Assert.That(z80.TryGotoAddress(Program, out string? error), Is.True, error);
            uint loop = Program + 2;
            Breakpoint set = client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "z80/0x" + loop.ToString("X") }).Breakpoints[0];
            Assert.That(set.Verified, Is.True, set.Message);

            machine.Run(StartUp);

            Assert.That(z80.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(z80.CpuRegisters!.PC, Is.EqualTo(loop));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(stops, Has.Count.EqualTo(1));
            Assert.That(stops[0].ThreadId, Is.EqualTo(2));
            Assert.That(stops[0].HitBreakpointIds, Is.EqualTo(new[] { set.Id }));

            client.SetInstructionBreakpoints();
            client.Continue(2);
            long before = z80.TotalInstructionsExecuted;
            machine.Run(StartUp);
            Assert.That(z80.TotalInstructionsExecuted, Is.GreaterThan(before + 1000), "the Z80 runs on");
            Assert.That(machine.Cpu.StopMode, Is.EqualTo(StopMode.NONE));
        }
    }
}
