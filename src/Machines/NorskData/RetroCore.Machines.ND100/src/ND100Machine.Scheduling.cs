//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Bus;
using RetroCore.Abstractions.Scheduling;
using RetroCore.Buses.NDBus;
using RetroCore.CPU.Base;
using RetroCore.CPU.ND100;
using RetroCore.CPU.ND100.OldFramework.Machine;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.ND100
{
    // How the ND-100 machine gives its parts their time, and how it runs.
    //
    // The old machine hooked a per-tick event of the old CPU base class (Cpu_OnClockOut) and in
    // it called the connection manager, then every card, then handed the gathered interrupt
    // bits to the CPU. In this repository only the scheduler calls a part's Clock, and the run
    // loop feeds the scheduler the ticks each instruction took. Order within one tick is the
    // order of registration, which is the old order: connection manager first, then the cards
    // in the order they were plugged in.
    public partial class ND100Machine
    {
        /// <summary>CPU type a new machine starts with, before any set-up change.</summary>
        private const CpuND100.CpuType StartCpuType = CpuND100.CpuType.ND100CX;

        /// <summary>Memory management type a new machine starts with.</summary>
        private const CpuND100.MMSType StartMmsType = CpuND100.MMSType.MMS2;

        /// <summary>Floating point type a new machine starts with.</summary>
        private const CpuND100.FPPType StartFppType = CpuND100.FPPType.FPP48;

        /// <summary>Main memory a new machine starts with, in bytes.</summary>
        private const uint StartMemSize = 2 * 1024 * 1024;

        /// <summary>
        /// Device ticks in one emulated second. One tick is one ND-100 instruction (see
        /// <c>CpuND100.ExecuteOne</c>), and the cards count their delays in these ticks.
        /// </summary>
        /// <remarks>
        /// Source: the clock card's own figure, <c>NDBusRTC.TicksPer20Ms</c> = 10150 ticks for
        /// 20 ms, times 50. That figure is the old emulator's calibration, not a number from a
        /// Norsk Data manual.
        /// </remarks>
        public const double DeviceTicksPerSecond = NDBusRTC.TicksPer20Ms * 50.0;

        /// <summary>The cards' interrupt lines (levels 10 to 13) into the CPU.</summary>
        private NDBusInterruptLines _interruptLines = null!;

        /// <summary>One scheduled clock per card, same index as the card list.</summary>
        private CardClock[] _cardClocks = Array.Empty<CardClock>();

        /// <summary>
        /// Starts the scheduler and gives every timed part its clock. Called once, from the
        /// constructor, after the card list is cached.
        /// </summary>
        private void RegisterScheduledDevices()
        {
            EnableDeviceScheduler(DeviceTicksPerSecond);

            // Clock ConnectionManager for TCP server polling
            RegisterDeviceByFrequency(new ConnectionManagerClock(ConnectionManager), DeviceTicksPerSecond, "Terminal and data lines");

            RegisterCardClocks();
        }

        /// <summary>
        /// Registers one clock per card in the cached card list and connects each card's
        /// interrupt bits to the CPU.
        /// </summary>
        private void RegisterCardClocks()
        {
            _interruptLines = new NDBusInterruptLines(NDcpu);

            // Clock all IO devices and aggregate interrupt bits
            _cardClocks = new CardClock[_ioDevices.Length];
            for (int i = 0; i < _ioDevices.Length; i++)
            {
                if (_ioDevices[i] is not NDBusDeviceBase card)
                {
                    throw new InvalidOperationException(
                        "ND-100 I/O device '" + _ioDevices[i].Name + "' is not an ND bus card: it has no clock and no interrupt lines.");
                }

                _cardClocks[i] = new CardClock(this, i);
                RegisterDeviceByFrequency(_cardClocks[i], DeviceTicksPerSecond, card.Name);

                // Debug: Log when Level 12 interrupt bit is set
                // (the old log line sat where the bits were handed to the CPU; the bits now
                // reach the CPU through this object)
                _interruptLines.Connect(card);
            }
        }

        /// <inheritdoc/>
        public override long Run(int maxInstructions)
        {
            EnterRunning();                       // also clears StopRequested
            long executed = 0;
            try
            {
                while (executed < maxInstructions && !StopRequested)
                {
                    int ticks = NDcpu.ExecuteOne();

                    // Stopped in front of an instruction (break point, halt): nothing ran, so
                    // time stands still.
                    if (NDcpu.StopMode != StopMode.NONE)
                    {
                        EnterStoppedByCpu(NDcpu.StopMode, NDcpu.LastStopReason);
                        return executed;
                    }

                    // The connection manager and the cards now get the ticks this instruction took.
                    DeviceScheduler!.ProcessTicks(ticks);
                    executed++;
                }
            }
            finally
            {
                if (RunState == MachineRunState.Running) EnterStopped();
            }

            return executed;
        }

        /// <inheritdoc/>
        public override void ColdReset()
        {
            ResetDeviceScheduler();   // power was off: time starts again at zero, registrations stay
            base.ColdReset();         // clear RAM, then Reset()
        }

        /// <summary>The scheduler's clock for one card: one call is one device tick of that card.</summary>
        private sealed class CardClock : ISchedulableDevice
        {
            private readonly ND100Machine _machine;
            private readonly int _index;

            public CardClock(ND100Machine machine, int index)
            {
                _machine = machine;
                _index = index;
            }

            /// <inheritdoc/>
            public void Clock(in SchedulerTick tick)
            {
                _machine.ClockIODevice(_index, in tick);
            }
        }

        /// <summary>
        /// The scheduler's clock for the connection manager, which looks at its TCP and serial
        /// lines once per device tick.
        /// </summary>
        private sealed class ConnectionManagerClock : ISchedulableDevice
        {
            private readonly ConnectionManager _connections;

            public ConnectionManagerClock(ConnectionManager connections)
            {
                _connections = connections;
            }

            /// <inheritdoc/>
            public void Clock(in SchedulerTick tick)
            {
                _connections.Clock();
            }
        }
    }
}
