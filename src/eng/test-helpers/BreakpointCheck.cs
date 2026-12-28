//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

// Shared check for machine tests. A test project takes it in with a Compile line in its project file.

#nullable enable

using NUnit.Framework;
using RetroCore.Abstractions.Bus;
using RetroCore.CPU.Base;
using RetroCore.Debugger.Abstractions;
using RetroCore.Machines.Base;

namespace RetroCore.Testing
{
    /// <summary>Reads the register that the test program loads.</summary>
    /// <returns>The register's value.</returns>
    internal delegate uint LoadedRegisterReader();

    /// <summary>
    /// Checks that a machine stops at a breakpoint, and that its chips stand still with the CPU.
    /// </summary>
    internal static class BreakpointCheck
    {
        /// <summary>The value the test program loads into the register.</summary>
        public const byte Loaded = 0x55;

        /// <summary>
        /// Runs a program of four instructions that goes round: nothing, load the register with
        /// <see cref="Loaded"/>, nothing, jump to the first. The breakpoint is on the third.
        /// </summary>
        /// <param name="machine">The machine, with the program in memory and the CPU at its first instruction.</param>
        /// <param name="third">The address of the third instruction.</param>
        /// <param name="fourth">The address of the jump.</param>
        /// <param name="register">Reads the register the second instruction loads.</param>
        public static void StopsStepsAndGoesOn(MachineBase machine, uint third, uint fourth, LoadedRegisterReader register)
        {
            CpuBase cpu = machine.Cpu;
            cpu.Debugger = new OneBreakpoint(third);
            Assert.That(register(), Is.Not.EqualTo((uint)Loaded), "the program has not run");
            long cycles = cpu.TotalCycles;
            long ticks = Ticks(machine);

            Assert.That(machine.Run(5000), Is.EqualTo(2), "instructions in front of the breakpoint");

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            Assert.That(cpu.StopMode, Is.EqualTo(StopMode.PAUSED));
            Assert.That(cpu.CpuRegisters!.PC, Is.EqualTo(third));
            Assert.That(register(), Is.EqualTo((uint)Loaded));
            cycles = CheckTime(machine, cycles, ref ticks);

            Assert.That(machine.Run(5000), Is.Zero, "still at the breakpoint");
            Assert.That(cpu.TotalCycles, Is.EqualTo(cycles));
            Assert.That(Ticks(machine), Is.EqualTo(ticks), "no time goes by at a breakpoint");

            cpu.ClearStopMode();
            Assert.That(machine.Run(1), Is.EqualTo(1), "one step");
            Assert.That(cpu.CpuRegisters.PC, Is.EqualTo(fourth));
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Stopped));
            cycles = CheckTime(machine, cycles, ref ticks);

            Assert.That(machine.Run(5000), Is.EqualTo(3), "once round to the breakpoint");
            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            CheckTime(machine, cycles, ref ticks);

            cpu.Debugger = null;
            cpu.ClearStopMode();
            Assert.That(machine.Run(5000), Is.EqualTo(5000), "goes on with the breakpoint taken away");
            DataBreakpointLosesNoTime(machine);
        }

        /// <summary>
        /// A data breakpoint stops the CPU from inside the instruction that touches the memory, and that
        /// instruction runs to its end. Its time has to go by for the chips too.
        /// </summary>
        /// <param name="machine">The machine, running a program that reads or fetches from its bus.</param>
        public static void DataBreakpointLosesNoTime(MachineBase machine)
        {
            CpuBase cpu = machine.Cpu;
            long cycles = cpu.TotalCycles;
            long ticks = Ticks(machine);
            MemoryAccessedHandler stop = (_, _, _, _, _, _) => cpu.EnterStopMode(StopMode.PAUSED, "data breakpoint");
            machine.Bus.MemoryAccessed += stop;
            machine.Run(5000);
            machine.Bus.MemoryAccessed -= stop;

            Assert.That(machine.RunState, Is.EqualTo(MachineRunState.Paused));
            CheckTime(machine, cycles, ref ticks);
            cpu.ClearStopMode();
        }

        // The chips moved by the CPU's cycles, neither more nor less.
        private static long CheckTime(MachineBase machine, long cycles, ref long ticks)
        {
            long now = machine.Cpu.TotalCycles;
            Assert.That(now, Is.GreaterThan(cycles));
            if (machine.DeviceScheduler != null)
            {
                Assert.That(Ticks(machine) - ticks, Is.EqualTo(now - cycles), "the chips' time");
                ticks = Ticks(machine);
            }
            return now;
        }

        private static long Ticks(MachineBase machine) => machine.DeviceScheduler?.CurrentTick ?? 0;

        private sealed class OneBreakpoint : IDebuggerHost
        {
            private readonly uint _address;

            public OneBreakpoint(uint address)
            {
                _address = address;
            }

            public bool ShouldBreak(uint pc) => pc == _address;

            public void OnInstructionExecuted(uint pc, InstructionFlags flags)
            {
            }
        }
    }
}
