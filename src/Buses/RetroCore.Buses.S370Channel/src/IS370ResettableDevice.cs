//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional: a device that takes the system-reset signal. The channel signals it to every
    /// attached device during I/O system reset (GA22-7000-4 page 195: "The channel signals
    /// system reset to all I/O devices attached to it"), which is part of program reset,
    /// initial program reset, system-clear reset and power-on reset (pages 51-53).
    /// </summary>
    /// <remarks>
    /// <para>What a device does is set by its own manual. The general rule (GA22-7000-4 page
    /// 195, "Effect of Reset on a Working Device"): data transfer and any operation using the
    /// control unit end at once; mechanical motion not using the control unit (a rewind, an
    /// access-mechanism seek) goes on to its normal stopping point and the device stays busy
    /// until then; "Status information in the device and control unit is reset, but an
    /// interruption condition may be generated upon completing any mechanical operation".</para>
    /// <para>When the call comes the channel has already ended every subchannel's operation and
    /// cleared every queued interruption condition; the device must not call
    /// <see cref="IS370DeviceSignals.EndOperation"/> for an operation that was running then.
    /// Status it raises later (a device end at the end of a rewind) goes through
    /// <see cref="IS370DeviceSignals.StatusPending"/> as usual and becomes an interruption
    /// condition.</para>
    /// <para>A device without this interface is left alone only while it holds no status and
    /// is not busy; otherwise the reset fails with "not modeled yet" (see
    /// <see cref="S370ChannelSubsystem.IoSystemReset"/>).</para>
    /// </remarks>
    public interface IS370ResettableDevice
    {
        /// <summary>The channel signals system reset to this device.</summary>
        void SystemReset();
    }
}
