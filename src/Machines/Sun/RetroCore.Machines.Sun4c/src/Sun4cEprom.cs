//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Machines.Sun4c
{
    /// <summary>
    /// The Sun-4c boot EPROM: a bytewide device on the 8-bit I/O data bus that counts the byte
    /// cycles the CPU runs on it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why it counts</b></para>
    /// The EPROM is an 8-bit port. The S4-Cache and S4-Buffer chips pack a 32-bit read of an
    /// 8-bit port into four BYTE cycles (S4 Chip Set, S4-Buffer "Byte Packing" and S4-Cache
    /// "Controller Response to Port Size": "4-Byte, 8-bit, Four BYTE cycles"), and an instruction
    /// fetch is a 32-bit read ("instruction fetches assume this data width"). The SPARCstation 2
    /// Field Service Manual (800-5166-10, "Eight Bit Devices") puts its 256Kx8 boot PROM on the
    /// same I/O data bus. The bus already hands a device a word as four byte reads, so one
    /// <see cref="ReadByte"/> here is one byte cycle on the real board.
    /// <para><b>Who uses the count</b></para>
    /// <see cref="Sun4cMachine"/> takes the count after every instruction and, while the cache is
    /// off, turns it into wait states (see <see cref="Sun4cMachineConfig.SbusClockHz"/>). Debugger
    /// reads go through <see cref="PeekByte"/> and are not counted: a debugger looking at the PROM
    /// is not the CPU running a bus cycle.
    /// <para><b>Writes</b></para>
    /// An EPROM is not written by the CPU. A write is dropped, the same as the read-only memory
    /// region this device replaced.
    /// </remarks>
    // "SPARCstation-1 has 128K bytes of EPROM containing the boot monitor beginning at location 0xF6000000 in Type 1 physical
    // space": SPARCstation 1 S4 Chip Set (960-1043-03, January 1990), programmer's model, section 4.2.1.7. A read of 4 bytes
    // from a port of 8 bits is "Four BYTE cycles": the same document, table of the controller response to the port size.
    // A real chip on the board, but no document read names its type, maker or year: none is stated.
    [Chip(0,
        Name = "Boot EPROM",
        Description = "The boot EPROM of the Sun-4c, one byte wide on the 8-bit I/O data bus, so that a read of a word takes four byte cycles.")]
    public sealed class Sun4cEprom : IMemoryDevice
    {
        private readonly byte[] _data;
        private readonly uint _start;
        private readonly uint _end;

        // Byte cycles run since the machine last took the count.
        private int _byteCycles;

        /// <summary>
        /// Wraps the EPROM image at its place in OBIO space.
        /// </summary>
        /// <param name="start">
        /// First physical address of the EPROM window.
        /// </param>
        /// <param name="data">
        /// The EPROM contents. The array is used as it is, so a PROM loaded into it later is seen.
        /// </param>
        public Sun4cEprom(uint start, byte[] data)
        {
            _data = data;
            _start = start;
            _end = start + (uint)data.Length - 1;
        }

        /// <summary>
        /// Name shown by the chip browser.
        /// </summary>
        public string Name => "EPROM";

        /// <summary>
        /// Chip type shown by the chip browser.
        /// </summary>
        public string ChipType => nameof(Sun4cEprom);

        /// <summary>
        /// Gate used by the bus: a disabled device is not matched.
        /// </summary>
        public bool IsEnabled { get; set; } = true;

        /// <summary>
        /// First physical address of the EPROM window.
        /// </summary>
        public uint StartAddress => _start;

        /// <summary>
        /// Last physical address of the EPROM window.
        /// </summary>
        public uint EndAddress => _end;

        /// <summary>
        /// Size of the EPROM in bytes.
        /// </summary>
        public uint Size => (uint)_data.Length;

        /// <summary>
        /// Memory type code; 0, as no Sun-4c code classifies memory by it.
        /// </summary>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// Byte cycles counted since the last <see cref="TakeByteCycles"/>.
        /// </summary>
        public int PendingByteCycles => _byteCycles;

        /// <summary>
        /// Forget any counted byte cycles. The image stays: an EPROM keeps its contents.
        /// </summary>
        public void Reset()
        {
            _byteCycles = 0;
        }

        /// <summary>
        /// True when <paramref name="address"/> is inside the EPROM window.
        /// </summary>
        /// <param name="address">
        /// Physical address.
        /// </param>
        /// <returns>
        /// True inside the window.
        /// </returns>
        public bool IsMappedAddress(uint address)
        {
            return address - _start <= _end - _start;
        }

        /// <summary>
        /// One byte cycle by the CPU: returns the byte and counts the cycle.
        /// </summary>
        /// <param name="address">
        /// Physical address inside the window.
        /// </param>
        /// <returns>
        /// The EPROM byte.
        /// </returns>
        public byte ReadByte(uint address)
        {
            _byteCycles++;
            return _data[address - _start];
        }

        /// <summary>
        /// The byte at <paramref name="address"/>, for a debugger; not counted.
        /// </summary>
        /// <param name="address">
        /// Physical address inside the window.
        /// </param>
        /// <returns>
        /// The EPROM byte.
        /// </returns>
        public byte PeekByte(uint address)
        {
            return _data[address - _start];
        }

        /// <summary>
        /// Dropped: the CPU cannot write an EPROM.
        /// </summary>
        /// <param name="address">
        /// Physical address inside the window.
        /// </param>
        /// <param name="value">
        /// The byte the CPU tried to write.
        /// </param>
        public void WriteByte(uint address, byte value)
        {
        }

        /// <summary>
        /// The byte cycles counted since the last call, and start counting again from zero.
        /// </summary>
        /// <returns>
        /// Byte cycles run on the EPROM.
        /// </returns>
        public int TakeByteCycles()
        {
            int n = _byteCycles;
            _byteCycles = 0;
            return n;
        }
    }
}
