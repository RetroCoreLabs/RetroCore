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
    /// Checks that a data breakpoint given as a plain address, the one the program uses, stops the machine, and that
    /// every stop of the debugger follows the rule of <c>MachineBase.RunScheduled</c>: nothing runs after it, the
    /// machine is paused, and the chips stand at the clock of the CPU.
    /// </summary>
    internal static class LogicalDataBreakpointCheck
    {
        /// <summary>
        /// Runs the program with a data breakpoint on its write, then with one on its read, then with none, and then with
        /// a breakpoint on an instruction.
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
        /// <param name="hostTime">
        /// True for a machine whose chips follow the clock of the host and not that of the CPU.
        /// </param>
        public static void StopsAtTheProgramsAddress(MachineBase machine, CpuBase cpu, LogicalAccessProgram program, uint sameMemory = 0, bool hostTime = false)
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
            string? pausedBecause = null;
            machine.OnRunStateChanged += (_, next, reason) => pausedBecause = next == MachineRunState.Paused ? reason : null;
            Clocks clocks = new Clocks(machine, cpu, hostTime);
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
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(pausedBecause, Is.EqualTo("data breakpoint"));
            clocks.Check("the instruction that wrote");

            client.SetDataBreakpoints(At(program.ReadAddress, DapDataAccessType.Read));
            cpu.ClearStopMode();
            machine.Run(50);
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped at the read");
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(program.End));
            Assert.That(last, Is.EqualTo("Watchpoint at 0x" + program.ReadAddress.ToString("X") + ": read 0x" + program.ReadValue.ToString("X2")));
            clocks.Check("the instruction that read");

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

            client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + program.AfterWrite.ToString("X") });
            GoTo(cpu, program.Code);
            clocks = new Clocks(machine, cpu, hostTime);
            Assert.That(machine.Run(50), Is.InRange(1, 3), "the instructions in front of the breakpoint");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED), "stopped in front of the instruction");
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(program.AfterWrite));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(pausedBecause, Is.Not.Null.And.Not.Empty);
            clocks.Check("the instructions in front of the breakpoint");
            Assert.That(machine.Run(50), Is.Zero, "still at the breakpoint");
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(program.AfterWrite));
            clocks.Check("nothing");

            // The clocks of the first instruction after the stop, once.
            cpu.ClearStopMode();
            Assert.That(machine.Run(1), Is.EqualTo(1), "goes on");
            clocks.Check("the instruction that had the breakpoint");
            Assert.That(machine.Run(50), Is.EqualTo(50));
            clocks.Check("the instructions after it");
            client.SetInstructionBreakpoints();

            SetInARunningMachine(machine, cpu, program, client);
        }

        // What the debugger wants while the program already runs. Each is asked for in the middle of the instruction that
        // writes, inside one call of Run, and the very next instruction has to obey it: the CPU leaves the questions to
        // the debugger out while there is nothing to ask.
        private static void SetInARunningMachine(MachineBase machine, CpuBase cpu, LogicalAccessProgram program, DapClient client)
        {
            uint stop = RunAndDoAtTheWrite(machine, cpu, program, () =>
                client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + program.AfterWrite.ToString("X") }));
            Assert.That(stop, Is.EqualTo(program.AfterWrite), "a breakpoint on the next instruction");
            client.SetInstructionBreakpoints();
            cpu.ClearStopMode();

            stop = RunAndDoAtTheWrite(machine, cpu, program, () =>
                client.SetDataBreakpoints(At(program.ReadAddress, DapDataAccessType.Read)));
            Assert.That(stop, Is.EqualTo(program.End), "a breakpoint on the byte the next instruction reads");
            client.SetDataBreakpoints();
            cpu.ClearStopMode();

            stop = RunAndDoAtTheWrite(machine, cpu, program, () =>
                cpu.ArmRegisterWatch(new RegisterWatch { RegisterName = "PC", Mode = RegisterWatchMode.AnyChange, Read = regs => regs.PC }));
            Assert.That(stop, Is.EqualTo(program.AfterWrite).Or.EqualTo(program.End), "a register watch");
            cpu.ClearRegisterWatches();
            cpu.ClearStopMode();

            FirstTraced tracer = new FirstTraced(cpu);
            RunAndDoAtTheWrite(machine, cpu, program, () =>
            {
                cpu.Tracer = tracer;
                cpu.TracingEnabled = true;
            }, stops: false);
            cpu.TracingEnabled = false;
            cpu.Tracer = null;
            Assert.That(tracer.Before, Is.EqualTo(program.AfterWrite), "a trace begins with the next instruction");

            stop = RunAndDoAtTheWrite(machine, cpu, program, () => client.Pause());
            Assert.That(stop, Is.EqualTo(program.AfterWrite), "a pause");
            client.StepIn();
            Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(program.End), "a step after the pause");

            // The breakpoint is where the program has stood all the time, so any missed look would show.
            cpu.ClearStopMode();
            BreakpointFromAnotherThread(machine, cpu, program, client);
            cpu.ClearStopMode();
        }

        // Runs the program from its start, does one thing when it writes, and gives the PC of the stop.
        private static uint RunAndDoAtTheWrite(MachineBase machine, CpuBase cpu, LogicalAccessProgram program, System.Threading.ThreadStart action, bool stops = true)
        {
            GoTo(cpu, program.Code);
            bool done = false;
            RetroCore.Abstractions.Bus.MemoryAccessedHandler atTheWrite = (address, space, value, isWrite, device, access) =>
            {
                if (done || !isWrite || value != program.WriteValue) return;
                done = true;
                action();
            };
            // The CPU tells of its accesses, or else the bus does. The data breakpoint of the debugger takes the place of
            // this handler in the CPU, which has done its work by then.
            bool told = cpu.WatchLogicalAccesses(atTheWrite);
            if (!told) cpu.Bus.MemoryAccessed += atTheWrite;
            machine.Run(50);
            if (told) cpu.WatchLogicalAccesses(null);
            else cpu.Bus.MemoryAccessed -= atTheWrite;
            Assert.That(done, Is.True, "the program wrote");
            Assert.That(cpu.StopMode, Is.EqualTo(stops ? StopMode.PAUSED : StopMode.NONE));
            return cpu.CpuRegisters!.PC;
        }

        // As the program does it: the machine runs on a thread of its own and the client asks from another one.
        private static void BreakpointFromAnotherThread(MachineBase machine, CpuBase cpu, LogicalAccessProgram program, DapClient client)
        {
            const int LongestWait = 30_000;   // milliseconds, for a computer with much to do
            GoTo(cpu, program.End);
            long before = cpu.TotalCycles;
            using System.Threading.ManualResetEventSlim running = new System.Threading.ManualResetEventSlim();
            bool enough = false;
            System.Threading.Thread runner = new System.Threading.Thread(() =>
            {
                while (cpu.StopMode == StopMode.NONE && !System.Threading.Volatile.Read(ref enough))
                {
                    machine.Run(5000);
                    if (cpu.TotalCycles != before) running.Set();
                }
            });
            runner.IsBackground = true;
            runner.Start();
            bool runs = running.Wait(LongestWait);
            client.SetInstructionBreakpoints(new InstructionBreakpoint { InstructionReference = "0x" + program.End.ToString("X") });
            bool stopped = runner.Join(LongestWait);
            System.Threading.Volatile.Write(ref enough, true);
            runner.Join();
            Assert.That(runs, Is.True, "the machine runs");
            Assert.That(stopped, Is.True, "stopped by a breakpoint set from another thread");
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(program.End));
            client.SetInstructionBreakpoints();
        }

        // Keeps the address of the first instruction it is told of.
        private sealed class FirstTraced : ICpuTracer
        {
            private readonly CpuBase _cpu;

            public FirstTraced(CpuBase cpu)
            {
                _cpu = cpu;
            }

            public uint? Before { get; private set; }

            public void Trace(in CpuTraceEvent evt, CpuTraceStage stage, System.Text.StringBuilder output)
            {
                if (Before == null && stage == CpuTraceStage.BeforeExecution && ReferenceEquals(evt.Cpu, _cpu)) Before = evt.Pc;
            }
        }

        // The clocks of the CPU and of the chips at the last look.
        private struct Clocks
        {
            private readonly MachineBase _machine;
            private readonly CpuBase _cpu;
            private readonly bool _hostTime;
            private long _cycles;
            private long _ticks;

            public Clocks(MachineBase machine, CpuBase cpu, bool hostTime)
            {
                _machine = machine;
                _cpu = cpu;
                _hostTime = hostTime;
                _cycles = cpu.TotalCycles;
                _ticks = machine.DeviceScheduler?.CurrentTick ?? 0;
            }

            // One tick of the chips is one clock of the machine's first CPU.
            public void Check(string what)
            {
                Clocks now = new Clocks(_machine, _cpu, _hostTime);
                if (!_hostTime && _machine.DeviceScheduler != null && ReferenceEquals(_cpu, _machine.Cpu))
                {
                    Assert.That(now._ticks - _ticks, Is.EqualTo(now._cycles - _cycles), "the chips got the clocks of " + what);
                }
                this = now;
            }
        }

        private static void GoTo(CpuBase cpu, uint address)
            => Assert.That(cpu.TryGotoAddress(address, out string? error), Is.True, error);

        private static DataBreakpoint At(uint address, DapDataAccessType access)
            => new DataBreakpoint { DataId = "0x" + address.ToString("X"), AccessType = access };
    }
}
