//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// Per-tick context passed to <see cref="ISchedulableDevice.Clock"/> when the
    /// scheduler fires a device. Lean, copy-by-value struct — the NuGet ecosystem
    /// routes CPU interrupts through <c>CpuBase.RaiseInterrupt</c> /
    /// <c>RegistersBase.SetIrqFlag</c>, so there is no shared "interrupt bag"
    /// to carry in. Devices that need to raise an IRQ call the CPU directly;
    /// the tick payload only carries timing information.
    ///
    /// Replaces the legacy <c>Emulated.HW.Memory.InterruptInfo</c> parameter.
    /// </summary>
    public readonly struct SchedulerTick
    {
        /// <summary>
        /// Current emulated time in nanoseconds (monotonic, from the scheduler's
        /// pre-calculated nanoseconds-per-tick counter). Useful for devices that
        /// want to timestamp events or schedule their own sub-tick work.
        /// </summary>
        public readonly long EmulatedNanoseconds;

        /// <summary>
        /// Current CPU tick counter since the scheduler was last reset.
        /// Resets on machine reset.
        /// 64-bit: the counter free-runs at the CPU clock and only resets on machine
        /// reset, so a 32-bit field would overflow in minutes at multi-MHz rates
        /// (a 6 MHz AT wraps int.MaxValue in ~6 minutes). Devices that difference this
        /// value against a previous firing must hold their own baseline as a long too.
        /// </summary>
        public readonly long CpuTick;

        /// <summary>
        /// How many of the device's own clocks this call stands for. Always 1 for a device
        /// clocked on every interval. A sleeping device (<see cref="IWakeableDevice"/>) gets the
        /// clocks it skipped plus this one after a sleep, and the clocks that passed while it
        /// slept on the call a wake makes; that call can stand for 0 clocks only if the wake
        /// came before its first skipped clock, and the scheduler does not make it then.
        /// </summary>
        public readonly long Clocks;

        /// <summary>
        /// Construct a new tick payload for one clock. Emitted by the scheduler once per
        /// due-device dispatch; never by devices themselves.
        /// </summary>
        /// <param name="emulatedNanoseconds">Current emulated time in nanoseconds.</param>
        /// <param name="cpuTick">Current CPU tick counter.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SchedulerTick(long emulatedNanoseconds, long cpuTick)
        {
            EmulatedNanoseconds = emulatedNanoseconds;
            CpuTick = cpuTick;
            Clocks = 1;
        }

        /// <summary>
        /// Construct a tick payload that stands for several of the device's clocks.
        /// </summary>
        /// <param name="emulatedNanoseconds">Current emulated time in nanoseconds.</param>
        /// <param name="cpuTick">Current CPU tick counter.</param>
        /// <param name="clocks">The device's clocks this call stands for.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public SchedulerTick(long emulatedNanoseconds, long cpuTick, long clocks)
        {
            EmulatedNanoseconds = emulatedNanoseconds;
            CpuTick = cpuTick;
            Clocks = clocks;
        }
    }
}
