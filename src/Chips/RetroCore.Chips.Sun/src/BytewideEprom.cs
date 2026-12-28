//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// A boot EPROM on an 8-bit bus that counts the byte cycles the CPU runs on it.
    /// </summary>
    /// <remarks>
    /// <para><b>Why it counts</b></para>
    /// A Sun boot PROM sits on a bytewide bus: on the Sun-4m it is on the NCR89C105's EBus, and
    /// "halfword or word accesses to the EPROM port will receive an 8-bit acknowledge, so the
    /// system SBus controller must support dynamic bus sizing" (NCR89C105, SBus section). A word
    /// read, an instruction fetch included, is four byte cycles. The bus hands a device a word as
    /// four <see cref="ReadByte"/> calls, so one call here is one byte cycle on the real board,
    /// and the machine turns the count into the time the CPU waited.
    /// <para><b>Debugger reads</b></para>
    /// <see cref="PeekByte"/> is not counted: a debugger looking at the PROM is not the CPU
    /// running a bus cycle.
    /// <para><b>Writes</b></para>
    /// The CPU cannot write an EPROM. A write is dropped.
    /// <para><b>Same as</b></para>
    /// The Sun-4c machine has its own copy of this device (Sun4cEprom in Machines.Sun4c); the
    /// two can become one.
    /// </remarks>
    [Chip(0,
        Name = "Boot PROM",
        Description = "Boot EPROM on an 8-bit bus; counts the byte cycles the CPU runs on it",
        Manufacturer = "Sun Microsystems",
        PartNumber = "EPROM")]
    public sealed class BytewideEprom : IMemoryDevice
    {
        private readonly byte[] _data;
        private readonly uint _start;
        private readonly uint _end;

        // Byte cycles run since the machine last took the count.
        private int _byteCycles;

        /// <summary>
        /// Wraps the EPROM image at its physical address.
        /// </summary>
        /// <param name="start">
        /// First physical address of the EPROM window.
        /// </param>
        /// <param name="data">
        /// The EPROM contents. The array is used as it is, so a PROM loaded into it later is seen.
        /// </param>
        /// <param name="name">
        /// Name shown by the chip browser.
        /// </param>
        public BytewideEprom(uint start, byte[] data, string name = "Boot PROM")
        {
            Name = name;
            _data = data;
            _start = start;
            _end = start + (uint)data.Length - 1;
        }

        /// <summary>
        /// Name shown by the chip browser.
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// Chip type shown by the chip browser.
        /// </summary>
        public string ChipType => nameof(BytewideEprom);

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
        /// Memory type code; 0, as no Sun machine classifies memory by it.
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
