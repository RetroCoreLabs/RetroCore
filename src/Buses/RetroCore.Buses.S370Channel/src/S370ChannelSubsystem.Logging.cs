//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Globalization;
using RetroCore.CPU.S370;

namespace RetroCore.Buses.S370Channel
{
    /// <summary>
    /// The I/O instructions as the CPU calls them: each runs its function (the <c>...Core</c>
    /// method in S370ChannelSubsystem.cs) and, with the channel log part on
    /// (<see cref="S370LogCategory.Channel"/>), writes one line with the instruction, the device
    /// address and the condition code. The CSW lines are written where it is stored.
    /// </summary>
    public sealed partial class S370ChannelSubsystem
    {
        /// <inheritdoc/>
        public int TestChannel(int channel)
        {
            int cc = TestChannelCore(channel);
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, "TCH channel " + channel.ToString("X", CultureInfo.InvariantCulture) + " cc=" + cc.ToString(CultureInfo.InvariantCulture));
            }

            return cc;
        }

        /// <inheritdoc/>
        public int TestIo(ushort ioAddress, bool clear)
        {
            int cc = TestIoCore(ioAddress, clear);
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, (clear ? "CLRIO " : "TIO ") + S370ChannelLog.Device(ioAddress) + " cc=" + cc.ToString(CultureInfo.InvariantCulture));
            }

            return cc;
        }

        /// <inheritdoc/>
        public int StartIo(ushort ioAddress, bool fastRelease)
        {
            uint caw = 0;
            bool logging = S370Log.IsOn(S370LogCategory.Channel);

            // The CAW is read before the function runs: the program may change location 72 once
            // the I/O is started, and the line must show the CAW this START I/O used.
            if (logging) caw = _bus.ReadMemory32(RealToAbsolute(CawLocation));
            int cc = StartIoCore(ioAddress, fastRelease);
            if (logging)
            {
                S370Log.Write(S370LogCategory.Channel, (fastRelease ? "SIOF " : "SIO ") + S370ChannelLog.Device(ioAddress)
                    + " CAW " + caw.ToString("X8", CultureInfo.InvariantCulture) + " cc=" + cc.ToString(CultureInfo.InvariantCulture));
            }

            return cc;
        }

        /// <inheritdoc/>
        public int HaltIo(ushort ioAddress, bool deviceOnly)
        {
            int cc = HaltIoCore(ioAddress, deviceOnly);
            if (S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, (deviceOnly ? "HDV " : "HIO ") + S370ChannelLog.Device(ioAddress) + " cc=" + cc.ToString(CultureInfo.InvariantCulture));
            }

            return cc;
        }

        /// <inheritdoc/>
        public bool TryTakeInterruption(uint enabledChannels, out ushort ioAddress, out ulong csw)
        {
            bool taken = TryTakeInterruptionCore(enabledChannels, out ioAddress, out csw);
            if (taken && S370Log.IsOn(S370LogCategory.Channel))
            {
                S370Log.Write(S370LogCategory.Channel, "I/O interruption taken: dev " + S370ChannelLog.Device(ioAddress) + " CSW " + S370ChannelLog.Csw(csw));
            }

            return taken;
        }
    }
}
