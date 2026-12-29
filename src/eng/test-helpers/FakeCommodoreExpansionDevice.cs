//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Testing
{
    /// <summary>
    /// A tiny made-up device for the expansion port of the C64 and the C128, for tests of the
    /// port itself. It is no real product. Shared by both machines' test projects (linked file).
    /// </summary>
    /// <remarks>
    /// Registers, all in the I/O area:
    ///  - <c>$DE00</c>: a byte that reads back what was written.
    ///  - <c>$DE01</c> / <c>$DE02</c>: low and high byte of a RAM address.
    ///  - <c>$DE03</c>: write = store the byte in the machine's RAM at that address (DMA write);
    ///    read = fetch the byte from the machine's RAM at that address (DMA read).
    ///  - <c>$DE05</c>: write bit 0 = 1 pulls IRQ, 0 lets go.
    ///  - <c>$DF00</c>: reads <c>$A5</c> (shows that I/O 2 reaches the device too).
    /// Every other address reads <c>$FF</c>.
    /// </remarks>
    public sealed class FakeCommodoreExpansionDevice : ICommodoreExpansionDevice
    {
        private byte _latch;
        private ushort _dmaAddress;

        /// <summary>The machine's side of the port while plugged in, else <see langword="null"/>.</summary>
        public ICommodoreExpansionPort? Port { get; private set; }

        /// <summary>How many times the device was plugged in.</summary>
        public int PluggedInCount { get; private set; }

        /// <summary>How many times the device was pulled out.</summary>
        public int UnpluggedCount { get; private set; }

        /// <summary>How many machine resets the device saw.</summary>
        public int ResetCount { get; private set; }

        /// <summary>How many writes to <c>$FF00</c> the device was told about.</summary>
        public int FF00WriteCount { get; private set; }

        /// <summary>The value of the last write to <c>$FF00</c>.</summary>
        public byte LastFF00Value { get; private set; }

        /// <inheritdoc/>
        public void PluggedIn(ICommodoreExpansionPort port)
        {
            Port = port;
            PluggedInCount++;
        }

        /// <inheritdoc/>
        public void Unplugged()
        {
            Port = null;
            UnpluggedCount++;
        }

        /// <inheritdoc/>
        public byte PeekIo(uint address) => ReadIo(address);

        /// <inheritdoc/>
        public byte ReadIo(uint address)
        {
            switch (address)
            {
                case 0xDE00: return _latch;
                case 0xDE01: return (byte)(_dmaAddress & 0xFF);
                case 0xDE02: return (byte)(_dmaAddress >> 8);
                case 0xDE03: return Port != null ? Port.ReadDmaRam(_dmaAddress) : (byte)0xFF;
                case 0xDF00: return 0xA5;
                default: return 0xFF;
            }
        }

        /// <inheritdoc/>
        public void WriteIo(uint address, byte value)
        {
            switch (address)
            {
                case 0xDE00: _latch = value; break;
                case 0xDE01: _dmaAddress = (ushort)((_dmaAddress & 0xFF00) | value); break;
                case 0xDE02: _dmaAddress = (ushort)((_dmaAddress & 0x00FF) | (value << 8)); break;
                case 0xDE03: Port?.WriteDmaRam(_dmaAddress, value); break;
                case 0xDE05: Port?.SetIrq((value & 0x01) != 0); break;
            }
        }

        /// <inheritdoc/>
        public void FF00Written(byte value)
        {
            FF00WriteCount++;
            LastFF00Value = value;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            ResetCount++;
            Port?.SetIrq(false);
        }
    }
}
