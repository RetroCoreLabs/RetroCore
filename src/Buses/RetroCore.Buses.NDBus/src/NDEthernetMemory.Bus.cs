//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;

namespace RetroCore.Buses.NDBus
{
    // The Ethernet II card's own memory map, as its 68000 sees it, on a bus of this repository.
    //
    // In the old repository this class WAS the bus: it derived from the old machine memory base
    // class and the 68000 called its ReadMemory / WriteMemory through an adapter. Here the 68000
    // gets a bus built by the machine builder, and this class is that bus's intercept - the hook
    // the bus asks first on every read and write. It answers every address, because the whole
    // decode of the card is in this class: the mirror at EF01xx, the ND-100's window at F80000,
    // the write-protect table, the capture of the error address, and the bus error for an
    // address with nothing behind it. (Same way as the ND-100's own memory class: question 26.)
    public partial class NDEthernetMemory
    {
        /// <summary>The bus the card's 68000 runs on. Every access comes back to this class.</summary>
        public RetroCore.SystemBus.SystemBus Bus { get; private set; } = null!;

        /// <summary>
        /// Set by the read and write methods when the address had nothing behind it. Old base
        /// class: a property of the same name. Nothing in the moved code reads it; the bus error
        /// itself goes out through <see cref="OnBusError"/>.
        /// </summary>
        public bool MemoryUnavailable { get; set; }

        // Builds the card's bus and makes this class its intercept. Called from the constructor
        // where the old code told its base class the byte order of 16 and 32 bit accesses.
        private void BuildBus(RetroCore.Abstractions.Memory.Endian byteOrder)
        {
            Bus = new MachineBuilder()
                .WithCpuType(CpuArchitecture.MC68000)
                .Build();
            Bus.SetEndian(byteOrder);
            Bus.SetMemoryIntercept(this);
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            value = ReadMemory(address);
            return true;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// No parity check, no protection stop, no bus error and no trace. The card's I/O registers
        /// (<c>ETH_IOMem</c>) have no look of their own, so a look at one of them is a read.
        /// </remarks>
        public bool TryPeekMemory(uint address, out byte value)
        {
            if ((address & 0xFF_FFE1) == 0xEF_0021) // MODCR, as in ReadMemory
            {
                value = _modeBits[(address >> 1) & 3] ? (byte)1 : (byte)0;
                return true;
            }

            bool mirrored = address >= 0xEF_0100 && address <= 0xEF_01FF;
            uint resolved = mirrored ? address & 0xFF_FEFF : address;
            Abstractions.Chips.IMemoryDevice? device = FindMemoryBank(resolved);
            if (device == null)
            {
                value = 0xFF;
            }
            else if (device is RetroCore.SystemBus.Memory.RAM bank)
            {
                uint cell = address >= 0xF8_0000 && address <= 0xFF_FFFF ? address - 0xF8_0000 : address;
                value = cell < bank.Length ? bank.RawData[cell] : bank == ram ? (byte)0xFF : (byte)0;
            }
            else if (device == ethIoMem)
            {
                value = ReadMemory(address);
            }
            else
            {
                value = device.PeekByte(resolved);
            }
            return true;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            WriteMemory(address, value);
            return true;
        }
    }
}
