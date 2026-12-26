//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional: a device that wants to know the I/O address it was attached at, so its log
    /// lines (<see cref="RetroCore.CPU.S370.S370Log"/>) can name it. The channel calls
    /// <see cref="AddressAttached"/> from <see cref="S370ChannelSubsystem.Attach(ushort, IS370Device)"/>;
    /// a device on two paths (<see cref="IS370MultiPathDevice"/>) is told once per path.
    /// </summary>
    /// <remarks>
    /// The address is for log lines only: nothing a device does may depend on it (the device
    /// answers whatever address the channel selects it at).
    /// </remarks>
    public interface IS370AddressedDevice
    {
        /// <summary>The device was attached at this I/O address.</summary>
        /// <param name="ioAddress">Channel in the high byte, device in the low byte.</param>
        void AddressAttached(ushort ioAddress);
    }
}
