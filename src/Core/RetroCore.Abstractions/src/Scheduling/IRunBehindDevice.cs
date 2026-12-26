//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// A sleeping device with a processor of its own (a communications controller, a disk
    /// controller with a microprocessor) that may be brought up to date less often than on every
    /// clock: the scheduler may let it run behind the machine by up to a set time.
    /// </summary>
    /// <remarks>
    /// <para><b>What running behind means</b></para>
    /// The machine sets how far (the scheduler's <c>RunBehindNanoseconds</c>, 0 by default = exact).
    /// When the device answers <see cref="IWakeableDevice.ClocksUntilWork"/> with fewer clocks than
    /// that time and <see cref="CanRunBehindNow"/> is true, the scheduler lets it sleep for that
    /// time instead. The next call stands for every clock skipped, so the device's own timing stays
    /// exact: it runs every one of its cycles on its own grid, up to the machine time of the call.
    /// Only what the device starts by itself (a request to the host, an interruption, the timing of
    /// a cycle steal) may be seen by the rest of the machine up to that time late. Anything the host
    /// does to the device must first bring it up to date with its <see cref="DeviceWake"/>, as for
    /// every sleeping device, so the host never sees an old state.
    /// <para><b>What the device must keep true</b></para>
    /// <see cref="MaximumRunBehindNanoseconds"/> is the most the device allows, from its hardware
    /// (how long its interface lets the host wait); the scheduler never lets it run behind further.
    /// <see cref="CanRunBehindNow"/> is false while the device is in a step with the host that it
    /// counts in scheduler clocks, so such steps keep their exact length.
    /// </remarks>
    public interface IRunBehindDevice : IWakeableDevice
    {
        /// <summary>
        /// Gets the most machine time, in nanoseconds, the device may run behind; 0 = never.
        /// </summary>
        long MaximumRunBehindNanoseconds { get; }

        /// <summary>
        /// Gets a value indicating whether the device may run behind from its last clock on: false
        /// while its next clocks are counted steps with the host.
        /// </summary>
        bool CanRunBehindNow { get; }
    }
}
