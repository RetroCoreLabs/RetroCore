//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Abstractions.Chips;
using RetroCore.Machines.Amiga.Scsi;

namespace RetroCore.Machines.Amiga.Expansion
{
    /// <summary>
    /// Commodore's A590 hard disk unit, the same electronics as the A2091 card: a WD33C93 SCSI chip,
    /// Commodore's DMAC that moves the data by itself, and a boot ROM.
    /// </summary>
    /// <remarks>
    /// Registers: "A2091 and A590 SCSI controllers" of the Amiga hardware pages, from the published
    /// drivers for the board. This is the board with the newer DMAC (product 3), whose transfer count
    /// cannot be read back and stops nothing. The XT disk port reads as with no disk on it.
    /// </remarks>
    [Chip(0,
        Name = "A590",
        Description = "SCSI hard disk unit with DMA and boot ROM",
        Manufacturer = "Commodore",
        PartNumber = "A590",
        Year = 1989)]
    [ChipIndirectRegisterMap(typeof(A590Register), RegisterWidthBytes = 2)]
    internal sealed class A590Board : ScsiDataMover, IAutoconfigCard, IIndirectRegisterFile
    {
        public const int RomBytes = 0x4000;

        /// <summary>
        /// The product number of the memory in the unit's sockets, which shows up as a card of its own.
        /// </summary>
        public const byte MemoryProduct = 0x0A;

        /// <summary>
        /// The clock of the SCSI chip: that of the expansion bus.
        /// </summary>
        /// <remarks>
        /// Not in a document. Boot ROM 7.0 writes $17 in the timeout register, which is time x clock / 80
        /// rounded up: for the 250 ms the SCSI standard asks for, that is a clock of 7.04 to 7.36 MHz.
        /// </remarks>
        public const int ScsiClockHz = 7_093_790;

        private const byte Product = 0x03;
        private const uint RomOffset = 0x2000;

        private const uint IstrOffset = 0x40;
        private const uint ControlOffset = 0x42;
        private const uint AddressHighOffset = 0x84;
        private const uint AddressLowOffset = 0x86;
        private const uint ScsiOffset = 0x90;
        private const uint XtOffset = 0xA0;
        private const uint SwitchesOffset = 0xC0;
        private const uint StartOffset = 0xE0;
        private const uint StopOffset = 0xE2;
        private const uint ClearOffset = 0xE4;
        private const uint FlushOffset = 0xE8;

        // The expansion bus has 24 address lines.
        private const uint MemoryLines = 0xFFFFFE;
        private const int ControlShift = 2;

        private readonly byte[] _rom = new byte[RomBytes];

        public A590Board(SystemBus.SystemBus memory) : base(ScsiClockHz, MemoryLines, ControlShift)
        {
            Name = "A590";
            ConnectMemory(memory);
            SetRom(Array.Empty<byte>(), false);
        }

        public override string ChipType => "A590";

        public byte[] Identity { get; private set; } = Array.Empty<byte>();

        public bool HasRegisters => true;

        /// <summary>
        /// Puts a boot ROM in the unit, or none: then the first switch of the unit is off and Kickstart
        /// is not told of a ROM.
        /// </summary>
        /// <param name="image">
        /// The 16 KB of the ROM, or empty.
        /// </param>
        /// <param name="memoryFollows">
        /// True when the memory sockets are filled, so that the memory is the next card.
        /// </param>
        public void SetRom(byte[] image, bool memoryFollows)
        {
            if (image.Length != 0 && image.Length != RomBytes)
                throw new ArgumentException("A boot ROM of the A590 is 16 KB, not " + image.Length + " bytes.", nameof(image));
            Array.Fill(_rom, (byte)0xFF);
            image.CopyTo(_rom, 0);
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.SizeCode(0x10000));
            if (image.Length != 0) type |= AutoconfigIdentity.RomVector;
            if (memoryFollows) type |= AutoconfigIdentity.NextOnSameBoard;
            Identity = AutoconfigIdentity.Build(type, Product, AutoconfigIdentity.Commodore, (ushort)RomOffset);
        }

        public void Place(uint address)
        {
        }

        public void Unplace() => Reset();

        // ── Registers ───────────────────────────────────────────────────────

        public ushort Read16(uint offset)
        {
            if (offset < AutoconfigIdentity.Bytes || offset >= RomOffset) return (ushort)(PeekByte(offset) << 8 | PeekByte(offset + 1));
            Wake();
            ushort value = Peek16(offset);
            switch (offset & ~1u)
            {
                case ScsiOffset:
                case ScsiOffset + 2:
                    value = Scsi.Read((offset & 2) != 0);
                    break;
                default:
                    Strobe(offset);
                    break;
            }
            return value;
        }

        public byte ReadByte(uint offset)
        {
            // The DMAC answers with whole words. The two SCSI ports are on the low half of the bus; a
            // byte read of the high half must not reach the chip.
            if (IsScsiPort(offset) && (offset & 1) == 0) return 0;
            ushort word = Read16(offset & ~1u);
            return (byte)((offset & 1) == 0 ? word >> 8 : word);
        }

        public override byte PeekByte(uint offset)
        {
            if (offset < AutoconfigIdentity.Bytes) return Identity[offset];
            // The address lines above the ROM's own 14 are not looked at, so it repeats.
            if (offset >= RomOffset) return _rom[offset & (RomBytes - 1)];
            ushort word = Peek16(offset);
            return (byte)((offset & 1) == 0 ? word >> 8 : word);
        }

        public void Write16(uint offset, ushort value)
        {
            Wake();
            switch (offset & ~1u)
            {
                case ControlOffset:
                    WriteControl(value);
                    break;
                case AddressHighOffset:
                    Address = (Address & 0xFFFF) | (uint)value << 16;
                    break;
                case AddressLowOffset:
                    Address = (Address & 0xFFFF0000) | (value & 0xFFFEu);
                    break;
                case ScsiOffset:
                case ScsiOffset + 2:
                    Scsi.Write((offset & 2) != 0, (byte)value);
                    break;
                default:
                    Strobe(offset);
                    break;
            }
        }

        // A byte goes to the registers that are used in bytes: the SCSI ports, the strobes and the low
        // half of the control register, which holds all its bits.
        public void WriteByte(uint offset, byte value)
        {
            bool low = (offset & 1) != 0;
            if (offset >= StartOffset || (low && (IsScsiPort(offset) || (offset & ~1u) == ControlOffset))) Write16(offset & ~1u, value);
        }

        private static bool IsScsiPort(uint offset) => (offset & ~3u) == ScsiOffset;

        private ushort Peek16(uint offset)
        {
            switch (offset & ~1u)
            {
                case IstrOffset: return (ushort)StatusWord;
                case ControlOffset: return (ushort)Control;
                case ScsiOffset: return Scsi.Peek(false);
                case ScsiOffset + 2: return Scsi.Peek(true);
                case XtOffset:
                case XtOffset + 2:
                case XtOffset + 4:
                case XtOffset + 6:
                    return 0x00FF;
                // The switches of the unit read as 1; which position that is, is not known.
                case SwitchesOffset: return 0x00FF;
                case SwitchesOffset + 2:
                case SwitchesOffset + 4:
                case SwitchesOffset + 6:
                    return 0xFFFF;
                default: return 0;
            }
        }

        /// <inheritdoc/>
        public byte PeekIndirectRegister(int channel, int registerIndex) => (byte)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        public ushort PeekIndirectRegister16(int channel, int registerIndex) => (ushort)PeekIndirectRegister32(channel, registerIndex);

        /// <inheritdoc/>
        /// <remarks>
        /// The number is the offset from the place the card is given. The strobes at $E0 to $E8 are never touched.
        /// </remarks>
        public uint PeekIndirectRegister32(int channel, int registerIndex)
        {
            if (channel != 0 || registerIndex < IstrOffset || registerIndex > SwitchesOffset) return 0;
            return registerIndex == AddressHighOffset ? Address : Peek16((uint)registerIndex);
        }

        // The strobes act on a read and on a write, whatever the value.
        private void Strobe(uint offset)
        {
            switch (offset & ~1u)
            {
                case StartOffset:
                    StartMoving();
                    break;
                case StopOffset:
                    StopMoving();
                    break;
                case ClearOffset:
                    ClearInterrupts();
                    break;
                case FlushOffset:
                    // "Buffer empty" stays when it is read. Boot ROM 7.0 waits for it at $E941CE, and its interrupt
                    // handler, called for every level 2 interrupt, may read the register first ($E93C38).
                    Flush();
                    break;
            }
        }
    }
}
