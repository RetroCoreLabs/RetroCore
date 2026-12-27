//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.CPU.Base;

namespace RetroCore.Machines.Base
{
    /// <summary>
    /// Holds a machine at its rated speed. The machine's run loop tells it how far the machine has
    /// come; after each batch it lets <see cref="CpuBase.DelayClockSpeedTicks"/> wait until the
    /// real clock has caught up.
    /// </summary>
    /// <remarks>
    /// <para>Make one per CPU and keep it as long as the machine. The cycles short of a full batch
    /// are kept from one <c>Run</c> call to the next. Machines that counted them in a variable of
    /// <c>Run</c> lost them at the end of each call, and a host that asked for fewer than
    /// <see cref="BatchCycles"/> cycles at a time ran with no limit at all.</para>
    /// <para>A machine whose CPU is held by another chip uses <see cref="FollowClock"/>: the CPU's
    /// own cycles leave out the time it was held, and the machine would run too fast.</para>
    /// <para>The speed setting, full speed and <see cref="MachineBase.SetHostPaces"/> act on the CPU
    /// and need nothing here.</para>
    /// </remarks>
    public sealed class SpeedLimiter
    {
        /// <summary>The cycles between two waits: 30 ms at 1 MHz, long enough for the host to sleep.</summary>
        public const int BatchCycles = 30_000;

        private readonly CpuBase _cpu;
        private long _waiting;      // cycles run since the last wait
        private long _clock;        // the clock at the last FollowClock

        /// <summary>
        /// Initializes a new instance of the <see cref="SpeedLimiter"/> class.
        /// </summary>
        /// <param name="cpu">
        /// The CPU whose <see cref="CpuBase.ClockSpeed"/> is held.
        /// </param>
        public SpeedLimiter(CpuBase cpu)
        {
            _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));
        }

        /// <summary>Gets the cycles run since the last batch was full.</summary>
        public long CyclesInBatch => _waiting;

        /// <summary>
        /// Counts cycles that were run, and waits when a batch is full.
        /// </summary>
        /// <param name="cycles">
        /// Cycles at the rate of <see cref="CpuBase.ClockSpeed"/>.
        /// </param>
        public void Add(int cycles)
        {
            _waiting += cycles;
            if (_waiting < BatchCycles) return;
            int batch = (int)Math.Min(_waiting, int.MaxValue);
            _waiting = 0;
            _cpu.DelayClockSpeedTicks(batch);
        }

        /// <summary>
        /// Counts the cycles since the last call on a clock that goes on while the CPU is held.
        /// </summary>
        /// <param name="clock">
        /// The clock now, normally the tick of the device scheduler. It must run at the rate of
        /// <see cref="CpuBase.ClockSpeed"/>. It may start again from zero, as at power-on.
        /// </param>
        public void FollowClock(long clock)
        {
            long run = clock - _clock;
            _clock = clock;
            if (run > 0) Add((int)Math.Min(run, int.MaxValue));
        }
    }
}
