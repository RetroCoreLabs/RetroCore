//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;
using RetroCore.CPU.Base;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100
{
    // The run method of the old machine base class, with its six arguments, and the stop
    // methods that go with it. The copied ND tests and the ND code call them by these names
    // (counted 2026-12-27: Run 44 test calls with a start address, StopCpu 3, RunTicks 2;
    // RequestUserBreak 1 place in this class). Tests may not be edited, so the method is here
    // with its old meaning, built on this repository's parts: the CPU's ExecuteOne, the
    // scheduler, and the CPU's stop mode (CpuBase.EnterStopMode / ClearStopMode).
    //
    // What the old loop did and this one does not, because the thing does not exist here:
    //  - the old debugger's break point flags (the break point check is inside ExecuteOne);
    //  - the screen refresh flag and the two exit-on arguments for it (the ND-100 has no
    //    display chip; the arguments stay so the calls compile, and are not used);
    //  - the local console keyboard poll and the old key queue (console lines, plan 7.9);
    //  - the "wait for I/O" resume, which no ND-100 code turned on;
    //  - the CLI_BREAK stop flag, which belonged to the old command console.
    public partial class ND100Machine
    {
        /// <summary>Instructions run by the last call of the old run method. Tests: 2 uses.</summary>
        public long RunTicks;

        /// <summary>Set by <see cref="RequestUserBreak"/>, tested by the old run method.</summary>
        private volatile bool _userBreakRequested;

        /// <summary>
        /// Runs the machine the way the old machine base class did.
        /// </summary>
        /// <param name="address">Start address; 0 means carry on from the current program counter.</param>
        /// <param name="maxTicks">Instructions to run; -1 for no limit.</param>
        /// <param name="exitOnVsync">Not used: the ND-100 has no display chip.</param>
        /// <param name="exitOnAudio">Not used (it was already dead in the old base class).</param>
        /// <param name="stopAddress">Return when the program counter is here; values of 0 or less mean none.</param>
        /// <param name="IsStepping">True to run although the CPU is paused, and stay paused after.</param>
        /// <returns>The program counter when the run ended.</returns>
        public uint Run(uint address, long maxTicks, bool exitOnVsync = false, bool exitOnAudio = false, int stopAddress = -1, bool IsStepping = false)
        {
            EnterRunning();
            try
            {
                return RunLoop(address, maxTicks, stopAddress, IsStepping);
            }
            finally
            {
                if (RunState == MachineRunState.Running)
                {
                    if (NDcpu.StopMode != StopMode.NONE) EnterStoppedByCpu(NDcpu.StopMode, NDcpu.LastStopReason);
                    else EnterStopped();
                }
            }
        }

        private uint RunLoop(uint address, long maxTicks, int stopAddress, bool IsStepping)
        {
            RunTicks = 0;

            // Is incoming address != 0, update PC to the new address
            if (address != 0)
            {
                NDcpu.CpuRegisters.PC = address;
            }

            // Entering Run() IS the resume, so clear the stop markers that a prior break left behind:
            // CRASHED/HALT (the run-exit flags). PAUSED and WAIT stay, as in the old loop.
            // A user's break is a PAUSED of its own (RequestUserBreak) and ends here too.
            StopMode kept = NDcpu.StopMode & ~(StopMode.CRASHED | StopMode.HALT);
            if (_userBreakRequested) kept &= ~StopMode.PAUSED;
            if (kept != NDcpu.StopMode)
            {
                if (kept == StopMode.NONE) NDcpu.ClearStopMode();
                else NDcpu.EnterStopMode(kept, NDcpu.LastStopReason);
            }

            // Consume any pending user break. Entering Run() IS the resume, so a Ctrl-E that has already
            // dropped us to the debugger must not immediately stop the next run as well.
            _userBreakRequested = false;

            // When stepping, temporarily clear PAUSED so we can execute one instruction
            // The debugger sets PAUSED to stop the Run() loop, but stepping should execute regardless
            bool wasPaused = false;
            if (IsStepping && (NDcpu.StopMode & StopMode.PAUSED) != 0)
            {
                wasPaused = true;
                StopMode withoutPause = NDcpu.StopMode & ~StopMode.PAUSED;
                if (withoutPause == StopMode.NONE) NDcpu.ClearStopMode();
                else NDcpu.EnterStopMode(withoutPause, NDcpu.LastStopReason);
            }

            while (!_userBreakRequested
                   && (NDcpu.StopMode & (StopMode.CRASHED | StopMode.HALT | StopMode.PAUSED | StopMode.WAIT)) == 0)
            {
                if (stopAddress > 0)
                {
                    if (NDcpu.CpuRegisters.PC == stopAddress) return NDcpu.CpuRegisters.PC;
                }

                int ticks;
                try
                {
                    ticks = NDcpu.ExecuteOne();
                }
                catch (Exception ex)
                {
                    Logger.Log($"EXCEPTION at PC={NDcpu.CpuRegisters.PC:X4}  Message: {ex.Message}", Logger.LogLevel.Error);
                    Logger.Log($"Stack Trace:\n{ex.StackTrace}", Logger.LogLevel.Error);

                    // Also log inner exception if present
                    if (ex.InnerException != null)
                    {
                        Logger.Log($"Inner Exception: {ex.InnerException.Message}", Logger.LogLevel.Error);
                        Logger.Log($"Inner Stack Trace:\n{ex.InnerException.StackTrace}", Logger.LogLevel.Error);
                    }

                    // Stop CPU and rethrow
                    StopCpu();
                    throw;
                }

                // Stopped in front of an instruction (break point, halt): nothing ran, so time
                // stands still and the loop ends on its own test.
                if (ticks == 0) continue;

                // The connection manager and the cards now get the ticks this instruction took.
                DeviceScheduler!.ProcessTicks(ticks);

                // Check if we have ticked maximum clock ticks
                if (maxTicks > 0)
                {
                    maxTicks--;
                }

                if (maxTicks == 0)
                    return NDcpu.CpuRegisters.PC;

                RunTicks++;
            }

            // Restore PAUSED flag if it was set before stepping
            if (wasPaused)
            {
                NDcpu.EnterStopMode(NDcpu.StopMode | StopMode.PAUSED, NDcpu.LastStopReason);
            }

            return NDcpu.CpuRegisters.PC;
        }

        /// <summary>
        /// Stops the running CPU by setting the CRASHED flag, as the old base class did: CRASHED
        /// here means "stop and drop back to the debugger", for a fault and for a user break alike.
        /// </summary>
        /// <param name="reason">Why the CPU is being stopped; kept as the CPU's last stop reason.</param>
        public void StopCpu(string? reason = null)
        {
            NDcpu.EnterStopMode(NDcpu.StopMode | StopMode.CRASHED, reason ?? NDcpu.LastStopReason);
        }

        /// <summary>
        /// Stops the CPU on the user's request (Ctrl-E on the operator console's TCP line).
        /// </summary>
        /// <param name="reason">The stop reason shown to the user.</param>
        public void RequestUserBreak(string reason)
        {
            Logger.Dbg($"{reason} - stopping CPU, returning to debugger");

            // Latched apart from the stop mode and tested by the run loop itself, as in the old
            // base class, where the stop flag alone was seen to get lost before the loop read it.
            _userBreakRequested = true;

            // PAUSED, not the CRASHED the old class used for every stop: here a host does not run a
            // crashed machine again before a reset, and the user must be able to go on.
            NDcpu.EnterStopMode(NDcpu.StopMode | StopMode.PAUSED, reason);
        }
    }
}
