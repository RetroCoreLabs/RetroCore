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
    /// One step of a CPU that moves the scheduler itself, by reporting its clocks
    /// (<see cref="RetroCore.Abstractions.Scheduling.ICpuAccessClock"/>).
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
        void Execute();
    }

    public abstract partial class MachineBase
    {
        /// <summary>
        /// The run loop of a machine whose CPU reports its own clocks to the scheduler: runs
        /// instructions until the count is reached, <see cref="Stop"/> is called, or the CPU's stop
        /// mode is set (a breakpoint, the debugger's pause, a fault).
        /// </summary>
        /// <remarks>
        /// The loop never feeds the scheduler. The CPU does that during the instruction, so when the
        /// loop ends the scheduler and the CPU stand at the same clock.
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
            EnterRunning();   // also clears StopRequested
            CpuBase cpu = Cpu;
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
    }
}
