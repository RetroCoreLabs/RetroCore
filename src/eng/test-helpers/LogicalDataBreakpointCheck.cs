//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for every machine with a debugger. A test project takes it in with a Compile line in its project
// file, together with LogicalAccessProgram.cs, and needs references to the DAP client and the DAP server.

#nullable enable

using NUnit.Framework;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Dap.Client;
using RetroCore.Debugger.Dap.Client.Convenience;
using RetroCore.Debugger.Dap.Client.Transport;
using RetroCore.Debugger.Dap.Protocol.Enums;
using RetroCore.Debugger.Dap.Protocol.Types;
using RetroCore.Debugger.Dap.Server;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>
    /// Checks that a data breakpoint given as a plain address, the one the program uses, stops the machine.
    /// </summary>
    internal static class LogicalDataBreakpointCheck
    {
        /// <summary>
        /// Runs the program with a data breakpoint on its write, then with one on its read, then with none.
        /// </summary>
        /// <param name="machine">
        /// The machine, with memory at both addresses of the program.
        /// </param>
        /// <param name="cpu">
        /// The CPU that runs. One other than the machine's own first CPU gets a session of its own.
        /// </param>
        /// <param name="program">
        /// The program for that CPU. It is written to memory here.
        /// </param>
        /// <param name="sameMemory">
        /// Another logical address of the byte written, or 0. A breakpoint there must not stop the program.
        /// </param>
        public static void StopsAtTheProgramsAddress(MachineBase machine, CpuBase cpu, LogicalAccessProgram program, uint sameMemory = 0)
        {
            for (int i = 0; i < program.Bytes.Length; i++)
            {
                cpu.WriteByteForDebugger(program.Code + (uint)i, program.Bytes[i]);
            }
            GoTo(cpu, program.Code);
            using DapDebugSession session = new DapDebugSession();
            if (ReferenceEquals(cpu, machine.Cpu)) session.Attach(machine);
            else session.AttachToCpu(machine, cpu);
            using InProcessTransport transport = new InProcessTransport(session);
            using DapClient client = new DapClient(transport);
            transport.Open();
            int stops = 0;
            string last = string.Empty;
            client.Stopped += body =>
            {
                if (body.Reason != DapStopReason.DataBreakpoint) return;
                stops++;
                last = body.Description ?? string.Empty;
            };

            DataBreakpoint write = At(program.WriteAddress, DapDataAccessType.Write);
            if (sameMemory == 0) Assert.That(client.SetDataBreakpoints(write).Breakpoints[0].Verified, Is.True, "accepted");
            else client.SetDataBreakpoints(write, At(sameMemory, DapDataAccessType.ReadWrite));
            machine.Run(50);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped at the write");
            Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(program.AfterWrite), "the write has run to its end, and nothing after it");
            Assert.That(last, Is.EqualTo("Watchpoint at 0x" + program.WriteAddress.ToString("X") + ": write 0x" + program.WriteValue.ToString("X2")));
            Assert.That(stops, Is.EqualTo(1), "one breakpoint, one stop");

            client.SetDataBreakpoints(At(program.ReadAddress, DapDataAccessType.Read));
            cpu.ClearStopMode();
            machine.Run(50);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped at the read");
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(program.End));
            Assert.That(last, Is.EqualTo("Watchpoint at 0x" + program.ReadAddress.ToString("X") + ": read 0x" + program.ReadValue.ToString("X2")));

            // The program's own code is not data: fetching it is no read.
            client.SetDataBreakpoints(At(program.End, DapDataAccessType.ReadWrite), At(program.End + 1, DapDataAccessType.ReadWrite));
            cpu.ClearStopMode();
            machine.Run(50);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "an instruction fetch does not stop");

            client.SetDataBreakpoints();
            GoTo(cpu, program.Code);
            machine.Run(50);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.NONE), "goes on with the breakpoints taken away");
            Assert.That(stops, Is.EqualTo(2));
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(program.End));
        }

        private static void GoTo(CpuBase cpu, uint address)
            => Assert.That(cpu.TryGotoAddress(address, out string? error), Is.True, error);

        private static DataBreakpoint At(uint address, DapDataAccessType access)
            => new DataBreakpoint { DataId = "0x" + address.ToString("X"), AccessType = access };
    }
}
