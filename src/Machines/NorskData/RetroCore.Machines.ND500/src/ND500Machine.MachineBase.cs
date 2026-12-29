//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Abstractions.Machines.Console;
using RetroCore.Abstractions.Scheduling;
using RetroCore.CPU.Base;
using RetroCore.Buses.NDBus.OldFramework.Machine;
using RetroCore.Machines.Base;
using RetroCore.Machines.Base.Help;
using RetroCore.Buses.NDBus;

namespace RetroCore.Machines.ND500
{
    // The stand-alone ND-500 machine on this repository's machine base. The old machine base
    // class ran the CPU, owned a screen and a keyboard, and clocked the machine from an event of
    // the CPU. Here the machine has its own run method, hands out a console port, and the device
    // scheduler does the clocking. Written new for the move from the old repository; the
    // machine's own code is in ND500Machine.cs, copied.
    [MachineHelp("Nd500")]
    public partial class ND500Machine : IConsoleHost, INdOperatorKeyboard
    {
        /// <summary>
        /// Scheduler ticks in one second of machine time. One tick is one step of the ND-500 CPU
        /// (one instruction, or one trap taken): that is what the CPU's run method returns.
        /// </summary>
        /// <remarks>
        /// The number is the old code's: it gave the CPU a clock of 40 MHz and ran one whole step
        /// per clock cycle. ASSUMPTION carried over from there: neither the 40 MHz nor "one step
        /// per cycle" has been checked against an ND-500 manual.
        /// </remarks>
        public const double DeviceTicksPerSecond = 40_000_000.0;

        private Nd100OperatorConsole? _operatorConsole;
        private IMachineConsole[]? _consolePorts;

        /// <summary>Where the machine runs: console, window, web page or test. One reader: the console output fallback in the constructor.</summary>
        public MachineEnvironment Environment { get; set; } = MachineEnvironment.Console;

        /// <summary>The machine's CPU, under the old base class's name. One user in this class (Reset); the copied tests use it too.</summary>
        public CpuBase? cpu => Cpu;

        /// <summary>
        /// The terminal and data lines of the machine (TCP, serial, console). The old base class
        /// owned this object; here the machine does. One user: ClockIO.
        /// </summary>
        public ConnectionManager ConnectionManager { get; } = new ConnectionManager();

        /// <summary>The console port: what the SINTRAN emulation prints goes out here, what is typed comes in here.</summary>
        public Nd100OperatorConsole OperatorConsole
        {
            get
            {
                if (_operatorConsole == null) _operatorConsole = new Nd100OperatorConsole(this);
                return _operatorConsole;
            }
        }

        /// <inheritdoc/>
        public IMachineConsole PrimaryConsole => OperatorConsole;

        /// <inheritdoc/>
        public IReadOnlyList<IMachineConsole> Consoles
        {
            get
            {
                if (_consolePorts == null) _consolePorts = new IMachineConsole[] { OperatorConsole };
                return _consolePorts;
            }
        }

        /// <summary>
        /// Text for the terminal, under the old base class's name (5 uses in this class).
        /// </summary>
        /// <param name="text">The text.</param>
        /// <returns><see langword="false"/> when nothing is attached to the console port; the text is then not shown.</returns>
        public bool AddTerminalText(string text)
        {
            Nd100OperatorConsole console = OperatorConsole;
            if (!console.HasListener) return false;

            for (int i = 0; i < text.Length; i++) console.Emit(text[i]);
            return true;
        }

        /// <summary>
        /// One character for the terminal, under the old base class's name (1 use in this class).
        /// </summary>
        /// <param name="t">The character.</param>
        /// <returns><see langword="false"/> when nothing is attached to the console port.</returns>
        public bool AddConsoleChar(char t)
        {
            return OperatorConsole.Emit(t);
        }

        /// <summary>Gives the machine's lines their clock. Called once, from the constructor.</summary>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(DeviceTicksPerSecond);

            // The old machine clocked its lines after every clock cycle of the CPU, and a clock
            // cycle was one CPU step: once per tick here.
            RegisterDeviceByFrequency(new LineClock(this), DeviceTicksPerSecond, "Terminal and data lines");
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <para>The order is the old base class's run method: first a waiting monitor call is
        /// given its input if it has come, then the CPU steps for as long as its stop mode is
        /// clear. After each step the device scheduler gets the ticks the step took.</para>
        /// <para>A CPU that waits for input to a monitor call (stop mode WAIT with pending I/O)
        /// ends the run without marking the machine halted: the host calls again for the next
        /// picture, after it has delivered the typed keys, and the wait is looked at again. The
        /// old host programs slept on a signal between two calls instead.</para>
        /// <para>Not carried over: the old run method cleared a halt and a crash every time it
        /// was entered. Here a halted or crashed CPU marks the machine halted, and the host does
        /// not run it again before a reset or a program load.</para>
        /// </remarks>
        public override long Run(int maxInstructions)
        {
#if SINTRAN_EMULATION
            // A SINTRAN command line steps the processor on its own thread; nothing runs here then.
            if (_shellHasProcessor) return 0;
#endif

            EnterRunning();                       // also clears StopRequested
            long executed = 0;
            try
            {
#if SINTRAN_EMULATION
                // Check for pending I/O wait state before running
                // This allows machines with blocking I/O (e.g., ND500 SINTRAN) to resume
                if ((cpu500.StopMode & StopMode.WAIT) != 0 && HasPendingIO)
                {
                    if (!IsIOReady())
                    {
                        // I/O not ready - stay in WAIT state
                        return StopForWaitOrCpu(cpu500.StopMode, executed);
                    }

                    // I/O ready - clear WAIT and resume
                    cpu500.SetStopMode(cpu500.StopMode & ~StopMode.WAIT);
                    ResumeIO();
                }
#endif

                while (executed < maxInstructions && !StopRequested)
                {
                    // The stop mode is looked at before each step, as the old run loop did: the
                    // ND-500 CPU's own step does not look at it.
                    StopMode mode = cpu500.StopMode;
                    if (mode != StopMode.NONE)
                    {
                        return StopForWaitOrCpu(mode, executed);
                    }

                    int ticks = cpu500.ExecuteOne();

                    // 0 ticks: stopped in front of the step (break point). Nothing ran, so time
                    // stands still; the stop mode is set and ends the loop above.
                    if (ticks > 0)
                    {
                        DeviceScheduler!.ProcessTicks(ticks);
                        executed++;
                    }
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
            }

            return executed;
        }

        /// <summary>
        /// Ends a run on a set stop mode. A wait for input to a monitor call is the machine's own
        /// business and leaves the machine runnable; everything else is the CPU's stop.
        /// </summary>
        /// <param name="mode">The CPU's stop mode.</param>
        /// <param name="executed">Steps run so far in this call.</param>
        /// <returns><paramref name="executed"/>.</returns>
        private long StopForWaitOrCpu(StopMode mode, long executed)
        {
#if SINTRAN_EMULATION
            if ((mode & StopMode.WAIT) != 0 && HasPendingIO)
            {
                mode &= ~StopMode.WAIT;
                if (mode == StopMode.NONE) return executed;   // the caller's finally marks it stopped
            }
#endif
            EnterStoppedByCpu(mode, cpu500.LastStopReason);
            return executed;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Power was off: the RAM is cleared, so the program that was loaded is gone and the CPU
        /// is halted again until a new one is loaded. The scheduler's time starts at zero.
        /// </remarks>
        public override void ColdReset()
        {
            _domLoaded = false;
            ResetDeviceScheduler();   // registrations stay
            base.ColdReset();         // clear RAM, then Reset()
        }

        // The device the scheduler calls for the machine's lines.
        private sealed class LineClock : ISchedulableDevice
        {
            private readonly ND500Machine _machine;

            public LineClock(ND500Machine machine)
            {
                _machine = machine;
            }

            public void Clock(in SchedulerTick tick)
            {
                _machine.ClockIO();
            }
        }
    }
}
