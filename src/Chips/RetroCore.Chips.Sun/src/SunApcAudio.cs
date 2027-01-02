//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//
using RetroCore.Abstractions.Chips;
using RetroCore.Chips.Base;
using RetroCore.Common;

namespace RetroCore.Chips.Sun
{
    /// <summary>
    /// The APC, the DMA controller between a CS4231 codec and the SBus on a SPARCstation 5: its
    /// registers and the codec's window. No sound yet.
    /// </summary>
    /// <remarks>
    /// <para><b>Source</b></para>
    /// No manual of the chip was found. The register names, offsets and bits are those of the
    /// NetBSD header sys/dev/ic/apcdmareg.h (revision 1.6), which says they come from the SunOS
    /// header. The SunOS 4.1.4 driver agrees with them: at attach it writes 1 and 0 to +0x10, sets
    /// and clears 0x20 there, and then uses the codec's index at +0 and data at +4, a byte each
    /// (measured on the SPARCstation 5, 2026-12-28).
    /// <para><b>Registers, offsets in the 64-byte window</b></para>
    ///  - +0x00, +0x04, +0x08, +0x0C: the codec's R0 to R3, a byte each.
    ///  - +0x10 control and status; +0x20 to +0x2C capture address, count, next address, next
    ///    count; +0x30 to +0x3C the same for playback. Words.
    /// <para><b>Assumptions</b></para>
    ///  - Writing the reset bit clears the registers; it reads back until it is written 0.
    ///  - The status bits read 0 and the addresses and counts read what was written, as nothing
    ///    moves; the bytes no register uses read 0.
    ///  - The codec reset bit drives the codec's PDWN pin.
    /// <para><b>Not built</b></para>
    /// The DMA, and so every interrupt. Switching a DMA on is written to the log.
    /// </remarks>
    [Chip(0,
        Name = "APC audio DMA",
        Description = "Audio DMA controller of the SPARCstation 5 with its CS4231 codec: registers only, no sound yet.",
        Manufacturer = "Sun Microsystems",
        PartNumber = "APC",
        Year = 1994)]
    [ChipRegisterMap(typeof(SunApcAudioRegister), RegisterWidthBytes = 4, ByteOrder = RegisterByteOrder.BigEndian)]
    [ChipIndirectRegisterMap(typeof(Cs4231Register), RegionName = "CS4231A registers")]
    public sealed class SunApcAudio : ChipBase, IMemoryDevice, IIndirectRegisterFile
    {
        private readonly Cs4231Codec _codec;
        private readonly uint _start;
        private readonly uint[] _dma = new uint[DmaRegisters];
        private uint _csr;

        /// <summary>The size of the window.</summary>
        public const uint WindowBytes = 0x40;

        private const uint ControlOffset = 0x10;
        private const uint DmaOffset = 0x20;
        private const int DmaRegisters = 8;

        // Control bits (apcdmareg.h).
        private const uint ChipReset = 0x0000_0001;
        private const uint CaptureGo = 0x0000_0004;
        private const uint PlaybackGo = 0x0000_0008;
        private const uint CodecReset = 0x0000_0020;
        // The bits a write stores: the interrupt enables 19:16, 12 and 8, the pauses 7:6, codec
        // reset, the two GO bits and reset. The others are status.
        private const uint StoredBits = 0x000F_11ED;

        /// <summary>
        /// Builds the controller for a codec.
        /// </summary>
        /// <param name="baseAddress">
        /// The first address of the window.
        /// </param>
        /// <param name="codec">
        /// The codec behind it.
        /// </param>
        public SunApcAudio(uint baseAddress, Cs4231Codec codec)
        {
            Name = "APC audio DMA";
            _start = baseAddress;
            _codec = codec;
        }

        /// <inheritdoc/>
        public uint StartAddress => _start;

        /// <inheritdoc/>
        public uint EndAddress => _start + WindowBytes - 1;

        /// <inheritdoc/>
        public uint Size => WindowBytes;

        /// <inheritdoc/>
        public ushort MemoryType { get; set; }

        /// <summary>
        /// The codec.
        /// </summary>
        public Cs4231Codec Codec => _codec;

        /// <inheritdoc/>
        public override void Reset()
        {
            _csr = 0;
            System.Array.Clear(_dma, 0, DmaRegisters);
            _codec.Reset();
        }

        /// <inheritdoc/>
        public bool IsMappedAddress(uint address) => address - _start < WindowBytes;

        /// <inheritdoc/>
        /// <remarks>
        /// No read changes anything, so a debugger reads the same way.
        /// </remarks>
        public byte ReadByte(uint address)
        {
            uint offset = address - _start;
            if (offset < ControlOffset)
            {
                return (offset & 3) == 0 ? _codec.Read((int)(offset >> 2)) : (byte)0;
            }
            int shift = (3 - (int)(offset & 3)) * 8;
            if (offset >= DmaOffset)
            {
                return (byte)(_dma[(offset - DmaOffset) >> 2] >> shift);
            }
            return offset < ControlOffset + 4 ? (byte)(_csr >> shift) : (byte)0;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// A read of this part changes nothing, so the debug read gives what the real read gives.
        /// </remarks>
        public override byte PeekByte(uint address) => ReadByte(address);

        /// <inheritdoc/>
        /// <remarks>
        /// The inner registers of the codec, by number, whatever register the program has chosen.
        /// </remarks>
        public byte PeekIndirectRegister(int channel, int registerIndex) => _codec.PeekInner(registerIndex);

        /// <inheritdoc/>
        public void WriteByte(uint address, byte value)
        {
            uint offset = address - _start;
            if (offset < ControlOffset)
            {
                if ((offset & 3) == 0)
                {
                    _codec.Write((int)(offset >> 2), value);
                }
                return;
            }
            int shift = (3 - (int)(offset & 3)) * 8;
            uint lane = 0xFFu << shift;
            uint bits = (uint)value << shift;
            if (offset >= DmaOffset)
            {
                uint index = (offset - DmaOffset) >> 2;
                _dma[index] = (_dma[index] & ~lane) | bits;
            }
            else if (offset < ControlOffset + 4)
            {
                WriteControl((_csr & ~lane) | (bits & StoredBits));
            }
        }

        private void WriteControl(uint value)
        {
            uint switchedOn = value & ~_csr;
            _csr = value;
            if ((switchedOn & ChipReset) != 0)
            {
                _csr = ChipReset;
                System.Array.Clear(_dma, 0, DmaRegisters);
            }
            _codec.SetPowerDown((_csr & CodecReset) != 0);
            if ((_csr & switchedOn & (CaptureGo | PlaybackGo)) != 0)
            {
                Logger.Log($"{Name}: a transfer is switched on, which is not built yet: no sound.", Logger.LogLevel.Warning);
            }
        }
    }
}
