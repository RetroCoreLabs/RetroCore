//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// The IPL I/O operation started by
    /// <see cref="S370ChannelSubsystem.StartInitialProgramLoad"/> has ended: the device gave
    /// channel end for the last operation of the IPL chain, or the chain stopped on an
    /// exceptional condition (GA22-7000-4 pages 54-55). Called on the machine thread, from a
    /// scheduler tick.
    /// </summary>
    /// <param name="ioAddress">The I/O address of the IPL device.</param>
    /// <param name="completed">
    /// True when channel end came for the last operation and neither the device nor the channel
    /// signaled anything other than channel end, device end or status modifier: the CPU now
    /// loads the PSW from location 0. False when the IPL I/O operation did not complete
    /// satisfactorily: "the CPU idles, and the load indicator remains on" (page 55).
    /// </param>
    /// <param name="unit">The unit status that ended the chain.</param>
    /// <param name="channel">The channel status that ended the chain.</param>
    public delegate void S370IplEndedHandler(ushort ioAddress, bool completed, S370UnitStatus unit, S370ChannelStatus channel);
}
