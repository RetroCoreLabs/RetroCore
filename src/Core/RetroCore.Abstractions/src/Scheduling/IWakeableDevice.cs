//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Abstractions.Scheduling
{
    /// <summary>
    /// Wakes a sleeping device: the device has work that did not come from its own clock.
    /// </summary>
    /// <remarks>
    /// The device calls it when something from outside its clock gives it work, before it
    /// handles that work: the CPU reads or writes a register, a byte arrives on a line. If any
    /// of the device's clocks passed while it slept, the scheduler first calls
    /// <see cref="ISchedulableDevice.Clock"/> once with those clocks
    /// (<see cref="SchedulerTick.Clocks"/>), so the device's state is up to this moment before
    /// the new work starts. The device is then clocked again on its next clock and asked again.
    /// A wake while the device is already awake, or from inside its own clock, does nothing.
    /// </remarks>
    public delegate void DeviceWake();

    /// <summary>
    /// A scheduled device that says how many of its clocks will have nothing to do, so the
    /// scheduler does not call it for them.
    /// </summary>
    /// <remarks>
    /// <para><b>How the scheduler uses it</b></para>
    /// After every clock the scheduler asks <see cref="ClocksUntilWork"/>. An answer of 0 keeps
    /// the device on its registered clock. An answer of K skips the next K clocks: the device's
    /// next call is on clock K + 1 and stands for all K + 1 (<see cref="SchedulerTick.Clocks"/>).
    /// <see cref="NoWorkUntilWoken"/> skips every clock until the device calls its
    /// <see cref="DeviceWake"/>. The clocks are counted on the device's own clock grid, which the
    /// scheduler keeps exact, so a device that counts its clocks loses none by sleeping.
    /// <para><b>What the device must keep true</b></para>
    /// A skipped clock may do nothing but count: no output, no interrupt, no change the CPU can
    /// see. A clock that would do more is work, and the answer must stop before it. A device
    /// that counts clocks takes the whole count of a call at once. Anything the CPU reads that
    /// moves with time must be brought up to date first, which is what the wake is for.
    /// </remarks>
    public interface IWakeableDevice : ISchedulableDevice
    {
        /// <summary>
        /// The answer that means: no work until the device is woken.
        /// </summary>
        public const long NoWorkUntilWoken = long.MaxValue;

        /// <summary>
        /// Gives the device the call that wakes it, and the rate it is clocked at. The scheduler
        /// calls this once, when the device is registered.
        /// </summary>
        /// <param name="wake">
        /// The call the device makes when outside work arrives.
        /// </param>
        /// <param name="clockHz">
        /// The device's registered clock: one of its clocks lasts 1 / clockHz seconds.
        /// </param>
        void AttachWake(DeviceWake wake, double clockHz);

        /// <summary>
        /// Gives the device the call that wakes it from a host thread: a byte from a socket, a
        /// deck or a key that a host thread hands over. The scheduler calls this once, when the
        /// device is registered, right after <see cref="AttachWake"/>.
        /// </summary>
        /// <param name="hostWake">
        /// The call any thread may make after it has put work in the device's own thread-safe
        /// queue. It never touches the scheduler itself: it notes the device and rings the
        /// machine's wake bell, so a machine thread asleep in an idle wait wakes at once. The
        /// scheduler then wakes the device on the machine thread at its next tick, exactly as
        /// <see cref="AttachWake"/>'s call would, and the device takes the work in its clock.
        /// </param>
        /// <remarks>
        /// A device that takes host work this way needs no regular look for it, so it can sleep
        /// with <see cref="NoWorkUntilWoken"/>. The default does nothing: a device that takes no
        /// host work, or looks for it on its own clock, does not need the call.
        /// </remarks>
        void AttachHostWake(DeviceWake hostWake)
        {
        }

        /// <summary>
        /// How many of the device's next clocks have nothing to do.
        /// </summary>
        /// <returns>
        /// 0 when the next clock has work; K to skip the next K clocks;
        /// <see cref="NoWorkUntilWoken"/> to skip every clock until woken.
        /// </returns>
        long ClocksUntilWork();
    }
}
