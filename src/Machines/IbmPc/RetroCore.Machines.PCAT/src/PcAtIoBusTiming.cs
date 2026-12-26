//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Collections.Generic;
using RetroCore.Abstractions.Chips;
using RetroCore.CPU.Intelx86;
using RetroCore.Buses.Isa;

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// The time a CPU I/O access takes on a PC/AT board's expansion bus: the part every board
    /// shares (which device answers the port, and whether it is an 8-bit or a 16-bit device),
    /// with the cycle length left to the board.
    /// </summary>
    /// <remarks>
    /// <para>An access goes to the device the machine's I/O bus gives the port to (the first one
    /// that decodes it). That device is a 16-bit device for the port when it pulls I/O CS16 low
    /// (<see cref="IIsaIoChipSelect16"/>); otherwise it is an 8-bit device, and "16-bit
    /// microprocessor transfers to 8-bit devices will be converted to two 8-bit transfers" (IBM
    /// Personal Computer AT Technical Reference, 1502494, March 1984, System Board p.1-23). So
    /// an access of n bytes is n bus cycles to an 8-bit device and n/2 to a 16-bit one.</para>
    /// <para>A port no device decodes still takes a bus cycle on the board (nothing answers, the
    /// board ends the cycle by its own timing): it is timed as an 8-bit port.</para>
    /// </remarks>
    public abstract class PcAtIoBusTiming : IIoBusTiming
    {
        private readonly RetroCore.SystemBus.SystemBus _bus;

        /// <summary>
        /// Time the I/O accesses that go out on the given bus.
        /// </summary>
        /// <param name="bus">
        /// The machine's system bus, whose I/O devices answer the ports.
        /// </param>
        protected PcAtIoBusTiming(RetroCore.SystemBus.SystemBus bus)
        {
            _bus = bus;
        }

        /// <inheritdoc/>
        public int IoAccessClocks(ushort port, int bytes, long startClock)
        {
            bool sixteenBit = DrivesIoChipSelect16(port);
            int cycles = sixteenBit ? (bytes + 1) >> 1 : bytes;
            return BusCycleClocks(cycles, sixteenBit, startClock);
        }

        /// <summary>
        /// Whether the device that answers the port pulls I/O CS16 low for it.
        /// </summary>
        /// <param name="port">
        /// The port.
        /// </param>
        /// <returns>
        /// True when the port's device is a 16-bit device for it.
        /// </returns>
        public bool DrivesIoChipSelect16(ushort port)
        {
            IReadOnlyList<IIODevice> devices = _bus.GetIODevices();
            for (int i = 0; i < devices.Count; i++)
            {
                IIODevice device = devices[i];
                if (device.IsMappedPort(port))
                {
                    return device is IIsaIoChipSelect16 wide && wide.DrivesIoChipSelect16(port);
                }
            }
            return false;
        }

        /// <summary>
        /// The CPU clocks the given bus cycles take beyond the processor's own zero wait state
        /// bus cycle.
        /// </summary>
        /// <param name="cycles">
        /// The number of bus cycles of the access, at least 1.
        /// </param>
        /// <param name="sixteenBit">
        /// True for 16-bit cycles (I/O CS16 low), false for 8-bit ones.
        /// </param>
        /// <param name="startClock">
        /// The CPU clock at which the access starts.
        /// </param>
        /// <returns>
        /// The extra CPU clocks.
        /// </returns>
        protected abstract int BusCycleClocks(int cycles, bool sixteenBit, long startClock);
    }
}
