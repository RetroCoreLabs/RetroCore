//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional interface for a device that ends an operation later than
    /// <see cref="IS370Device.Execute"/> returns (a console read waiting for the operator) or
    /// raises status on its own (attention from a request key or a 3270 Enter key, device end
    /// on becoming ready). The members of <see cref="IS370Device"/> are not changed.
    /// </summary>
    /// <remarks>
    /// <para>When the device is attached, the channel subsystem calls <see cref="Connect"/> with
    /// the device's own <see cref="IS370DeviceSignals"/>. All calls stay on the machine
    /// thread.</para>
    /// <para><b>Ending later</b>: <see cref="IS370Device.Execute"/> returns with
    /// <c>nanoseconds</c> set to <see cref="NoEndYet"/>; its returned status is ignored. The
    /// device keeps the <see cref="IS370DataPath"/> it was given, moves its data through it when
    /// the data arrives, then calls <see cref="IS370DeviceSignals.EndOperation"/>. The subchannel
    /// stays working (TEST I/O and START I/O give condition code 2) until then.</para>
    /// <para><b>Status on its own</b>: the device sets <see cref="IS370Device.PendingStatus"/>
    /// and calls <see cref="IS370DeviceSignals.StatusPending"/>.</para>
    /// </remarks>
    public interface IS370SignalingDevice
    {
        /// <summary>The <c>nanoseconds</c> value from Execute meaning "in progress, no end time yet".</summary>
        public const long NoEndYet = long.MaxValue;

        /// <summary>Called once by the channel subsystem when the device is attached.</summary>
        /// <param name="signals">Where the device reports late endings and its own status.</param>
        void Connect(IS370DeviceSignals signals);
    }

    /// <summary>
    /// What a device tells the channel subsystem after <see cref="IS370Device.Execute"/> has
    /// returned. One instance per attached device, made by the subsystem.
    /// </summary>
    public interface IS370DeviceSignals
    {
        /// <summary>
        /// The operation started with <see cref="IS370SignalingDevice.NoEndYet"/> has ended with
        /// this status (normally channel end and device end). The channel ends it at the next
        /// scheduler tick: incorrect length, chaining and the interruption as for any ending.
        /// </summary>
        /// <param name="ending">The ending status.</param>
        /// <exception cref="System.InvalidOperationException">When no such operation is waiting.</exception>
        void EndOperation(S370UnitStatus ending);

        /// <summary>
        /// The device has set <see cref="IS370Device.PendingStatus"/> on its own. When the
        /// subchannel is working on a command chain that waits for this device's device end
        /// (channel end came earlier without it), the status is taken at once as that device
        /// end and decides the chaining at the next scheduler tick (GA22-7000-4 page 214).
        /// Otherwise it becomes an interruption condition as soon as the subchannel is available
        /// (no operation running and no interruption condition of this device waiting in the
        /// subchannel; GA22-7000-4 page 229, attention: "The device can signal the attention
        /// condition to the channel when no operation is in progress at the I/O device, control
        /// unit, or subchannel"). The status stays in the device - <see
        /// cref="IS370Device.PendingStatus"/> keeps showing it - until the CPU accepts the
        /// interruption, or TEST I/O or START I/O clears it; only then is
        /// <see cref="IS370Device.ClearPendingStatus"/> called (page 226: "The conditions
        /// responsible for the requests are preserved in the devices or channels until accepted
        /// by the CPU"). Status the device adds meanwhile goes in the same CSW. Calling this
        /// again while the condition waits changes nothing.
        /// </summary>
        void StatusPending();
    }
}
