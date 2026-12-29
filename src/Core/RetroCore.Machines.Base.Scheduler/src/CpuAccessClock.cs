//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Scheduling;

namespace RetroCore.Machines.Base.Scheduler
{
    /// <summary>
    /// The scheduler's side of a CPU that reports each memory access: it moves the scheduler by the
    /// clocks the CPU reports, and keeps the CPU waiting while another chip has the bus.
    /// </summary>
    /// <remarks>
    /// One scheduler tick is one CPU clock. With this attached the machine's run loop must not feed
    /// the scheduler itself, or every clock would count twice.
    /// </remarks>
    public sealed class CpuAccessClock : ICpuAccessClock
    {
        private readonly DeviceScheduler _scheduler;
        private readonly IBusArbiter? _arbiter;

        /// <summary>
        /// Connects a CPU's clock to a scheduler.
        /// </summary>
        /// <param name="scheduler">
        /// The machine's scheduler, set to the CPU clock.
        /// </param>
        /// <param name="arbiter">
        /// The chip that hands out the bus, or null when the CPU never waits.
        /// </param>
        public CpuAccessClock(DeviceScheduler scheduler, IBusArbiter? arbiter = null)
        {
            _scheduler = scheduler ?? throw new System.ArgumentNullException(nameof(scheduler));
            _arbiter = arbiter;
        }

        /// <inheritdoc/>
        public int BeforeAccess(int clocks, uint address, bool isWrite)
        {
            _scheduler.ProcessTicks(clocks);
            if (_arbiter == null) return 0;

            // Ask again after each wait: the chips move on meanwhile, and another one may have
            // taken the bus by then.
            int waited = 0;
            int wait = _arbiter.RequestBus(address, isWrite);
            while (wait > 0)
            {
                _scheduler.ProcessTicks(wait);
                waited += wait;
                wait = _arbiter.RequestBus(address, isWrite);
            }
            return waited;
        }

        /// <inheritdoc/>
        public void AfterInstruction(int clocks) => _scheduler.ProcessTicks(clocks);

        /// <inheritdoc/>
        public bool Is32BitsWide(uint address) => _arbiter != null && _arbiter.Is32BitsWide(address);

        /// <inheritdoc/>
        public int WhileWaiting(int most)
        {
            int clocks = (int)System.Math.Clamp(_scheduler.NextDueTick - _scheduler.CurrentTick, 1, most);
            _scheduler.ProcessTicks(clocks);
            return clocks;
        }
    }
}
