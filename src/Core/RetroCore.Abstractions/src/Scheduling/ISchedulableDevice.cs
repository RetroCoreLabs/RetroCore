//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// Capability contract for devices the machine scheduler can advance one
    /// tick at a time. Lives in <c>Abstractions</c> alongside <c>IChip</c> /
    /// <c>ISystemBus</c> so any layer (Chips.Base, CPU.Base, Machines.Base) can
    /// implement it without taking a backwards dependency on the scheduler
    /// implementation package.
    ///
    /// Compatible with the legacy <c>Clock(InterruptInfo)</c> pattern but uses
    /// the lean <see cref="SchedulerTick"/> payload — NuGet-era chips raise CPU
    /// interrupts directly via <c>CpuBase.RaiseInterrupt</c>, not through a
    /// shared tick-scoped bag.
    /// </summary>
    public interface ISchedulableDevice
    {
        /// <summary>
        /// Called when the device should execute its tick logic.
        /// </summary>
        /// <param name="tick">Timing information for the current tick.</param>
        void Clock(in SchedulerTick tick);
    }
}
