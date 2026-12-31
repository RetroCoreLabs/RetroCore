//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// One step of a machine: an instruction of its CPU, and the time of that instruction for the chips.
    /// </summary>
    /// <remarks>
    /// Written as a struct in the machine, so the shared run loop is compiled for that struct and
    /// calls the CPU directly, with no virtual call per instruction.
    /// </remarks>
    public interface IScheduledCpuStep
    {
        /// <summary>
        /// Runs one instruction, with whatever the board does right after it.
        /// </summary>
        /// <remarks>
        /// The chips get their time here: by a CPU that reports its own clocks to the scheduler
        /// (<see cref="RetroCore.Abstractions.Scheduling.ICpuAccessClock"/>), or by
        /// <c>DeviceScheduler.ProcessTicks(cycles)</c> with what the instruction took. A CPU at a
        /// breakpoint runs nothing and gives 0 cycles, so then the chips stand still with it.
        /// </remarks>
        void Execute();
    }

    /// <summary>
    /// The step of a machine whose CPU can also run many instructions at once, for
    /// <see cref="MachineBase.RunScheduledAhead{TStep}"/>.
    /// </summary>
    public interface IScheduledCpuRunAhead : IScheduledCpuStep
    {
        /// <summary>
        /// Runs instructions at once as long as nothing outside the CPU has to happen between them.
        /// </summary>
        /// <remarks>
        /// The machine lets no instruction in it end after the clock on which the next chip is due, and
        /// gives the scheduler the clocks, so the chips see every access at the same clock as when each
        /// instruction is run alone. A stop asked for from another thread waits until it ends, so it must
        /// end soon.
        /// </remarks>
        /// <param name="most">
        /// The most instructions to run, at least 1.
        /// </param>
        /// <returns>
        /// The instructions run; 0 when the next one has to be run alone.
        /// </returns>
        int RunAhead(int most);
    }

    public abstract partial class MachineBase
    {
        /// <summary>
        /// The shared run loop of the machines: runs instructions until the count is reached,
        /// <see cref="Stop"/> is called, or the CPU's stop mode is set (a breakpoint, the debugger's
        /// pause, a fault).
        /// </summary>
        /// <remarks>
        /// The loop never feeds the scheduler, the step does, so when the loop ends the scheduler and the
        /// CPU stand at the same clock. A breakpoint leaves the machine
        /// <see cref="MachineRunState.Paused"/>. A CPU that waits for an interrupt goes on: only
        /// <see cref="CpuBase.StopMode"/> ends the run, not the wait bit in a CPU's own registers.
        /// </remarks>
        /// <typeparam name="TStep">
        /// The machine's step, a struct.
        /// </typeparam>
        /// <param name="step">
        /// Runs one instruction.
        /// </param>
        /// <param name="maxInstructions">
        /// The most instructions to run.
        /// </param>
        /// <returns>
        /// The number of instructions run. A stop in front of an instruction does not count it.
        /// </returns>
        protected long RunScheduled<TStep>(TStep step, int maxInstructions)
            where TStep : struct, IScheduledCpuStep
        {
            CpuBase cpu = Cpu;
            if (IsHeldByDebugger(cpu)) return 0;
            EnterRunning();   // also clears StopRequested
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    step.Execute();
                    if (cpu.StopMode != StopMode.NONE)
                    {
                        EnterStoppedByCpu(cpu.StopMode, cpu.LastStopReason);
                        return executed;
                    }
                    executed++;
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
            }
            return executed;
        }

        /// <summary>
        /// The run loop of <see cref="RunScheduled{TStep}"/> for a CPU that can run many instructions at
        /// once: before each single instruction it lets the step run ahead.
        /// </summary>
        /// <typeparam name="TStep">
        /// The machine's step, a struct.
        /// </typeparam>
        /// <param name="step">
        /// Runs instructions.
        /// </param>
        /// <param name="maxInstructions">
        /// The most instructions to run.
        /// </param>
        /// <returns>
        /// The number of instructions run. A stop in front of an instruction does not count it.
        /// </returns>
        protected long RunScheduledAhead<TStep>(TStep step, int maxInstructions)
            where TStep : struct, IScheduledCpuRunAhead
        {
            CpuBase cpu = Cpu;
            if (IsHeldByDebugger(cpu)) return 0;
            EnterRunning();   // also clears StopRequested
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int ahead = step.RunAhead((int)(maxInstructions - executed));
                    executed += ahead;
                    if (executed >= maxInstructions) break;
                    step.Execute();
                    if (cpu.StopMode != StopMode.NONE)
                    {
                        EnterStoppedByCpu(cpu.StopMode, cpu.LastStopReason);
                        return executed;
                    }
                    executed++;
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
            }
            return executed;
        }
    }
}
