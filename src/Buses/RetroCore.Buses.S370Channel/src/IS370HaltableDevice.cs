//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// Optional second interface for a device that reacts to the halt signal of HALT I/O and
    /// HALT DEVICE (GA22-7000-4 pages 200-203). A device implements it next to
    /// <see cref="IS370Device"/>; the members of <see cref="IS370Device"/> are not changed.
    /// </summary>
    /// <remarks>
    /// <para>Page 203: "The HALT I/O signal has no effect on devices that are not in the working
    /// state or are executing an operation of a fixed duration, such as rewinding tape or
    /// positioning a disk-access mechanism. If the device is executing a type of operation that
    /// is variable in duration, the device interprets the signal as one to terminate the
    /// operation. Pending attention or device end conditions at the device are not reset."</para>
    /// <para>A device that does not implement this interface is therefore treated as one whose
    /// operations are all of fixed duration: the halt signal reaches it and changes nothing. The
    /// channel side of the halt (chaining suppressed, condition code, CSW status) happens
    /// either way.</para>
    /// </remarks>
    public interface IS370HaltableDevice
    {
        /// <summary>
        /// The halt signal has reached the device.
        /// </summary>
        /// <param name="operationTimed">
        /// True when the channel is still waiting for the ending status of an operation this
        /// device accepted (the time <see cref="IS370Device.Execute"/> gave has not run out).
        /// </param>
        /// <param name="ending">
        /// When the method returns true: the ending status the device now presents for that
        /// operation instead of the one <see cref="IS370Device.Execute"/> returned.
        /// </param>
        /// <param name="nanoseconds">
        /// When the method returns true: machine time from now until the device presents it
        /// (0 = at the next scheduler tick).
        /// </param>
        /// <returns>
        /// True when the device ends the timed operation early with <paramref name="ending"/>;
        /// false keeps the ending it gave before. Must be false when
        /// <paramref name="operationTimed"/> is false.
        /// </returns>
        bool Halt(bool operationTimed, out S370UnitStatus ending, out long nanoseconds);
    }

    /// <summary>
    /// Channel types (GA22-7000-4 pages 187-188 "Channel" and the STORE CHANNEL ID codes on
    /// page 206).
    /// </summary>
    public enum S370ChannelType
    {
        /// <summary>
        /// Selector channel, STIDC code 0000: one subchannel shared by all its devices, every
        /// operation in burst mode, the whole channel working while a chain runs (GA22-7000-4
        /// pages 188, 194, 224). HALT I/O to the working channel ends the burst at once (pages
        /// 202, 224-225).
        /// </summary>
        Selector = 0,

        /// <summary>
        /// Byte-multiplexer channel, STIDC code 0001. Modeled with one nonshared subchannel per
        /// device in byte-interleave mode (never in burst mode). START I/O FAST RELEASE always
        /// does the SIO function and CLEAR I/O the TIO function on it (pages 197 and 204: those
        /// functions are block-multiplexing ones).
        /// </summary>
        ByteMultiplexer = 1,

        /// <summary>
        /// Block-multiplexer channel, STIDC code 0010 (System/370 only). Modeled with one
        /// nonshared subchannel per device and multiplexing allowed. With control register 0
        /// bit 0 one, START I/O FAST RELEASE does the SIOF function and CLEAR I/O the CLRIO
        /// function. An operation started with bit 0 zero runs with multiplexing inhibited, the
        /// channel acting as a selector channel for it (page 189). Condition code 2 from START
        /// I/O or TEST I/O owes a channel-available interruption (page 227).
        /// </summary>
        BlockMultiplexer = 2,
    }
}
