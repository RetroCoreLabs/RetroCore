//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Abstractions.Chips;
using RetroCore.Buses.ATA;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.Amiga.Ide
{
    // The IDE port of Gayle, the board chip of the A600 and A1200: the drives, the four registers of the
    // chip and its identity register (amiga-internals, chips/gayle/index.md). The card slot is not here:
    // its registers answer as with no card in it.
    [Chip(0,
        Name = "Gayle",
        Description = "Board chip of the Amiga 600 and 1200: IDE port, card slot control and interrupts",
        Manufacturer = "Commodore",
        PartNumber = "Gayle",
        Year = 1992)]
    [ChipRegisterMap(typeof(GayleRegister))]
    internal sealed class GayleIdePort : IAmigaIdePort
    {
        // The identity codes.
        public const byte Gayle = 0xD0;
        public const byte AaGayle = 0xD1;

        private const uint PortStart = 0xDA0000;
        private const uint PortEnd = 0xDBFFFF;
        // The Gayle of the A1200 holds the whole area; on the Amiga 500 other parts lie there.
        private const uint EmptyStart = 0xD80000;
        private const uint IdentityStart = 0xDD0000;
        private const uint IdentityEnd = 0xDEFFFF;

        private const uint CardStatus = 0x8000;
        private const uint Request = 0x9000;
        private const uint Enable = 0xA000;
        private const uint CardControl = 0xB000;
        private const uint Identity = 0x1000;

        private const byte IdeBit = 0x80;
        private const byte LowBits = 0x03;

        private readonly AmigaIdeCable _cable;
        private readonly byte _identity;
        private byte _cardStatus;
        private byte _request;
        private byte _enable;
        private byte _cardControl;
        private int _identityBitsRead;
        private bool _asserted;

        public GayleIdePort(AtaBus bus, byte identity)
        {
            _cable = new AmigaIdeCable(bus);
            _identity = identity;
            bus.OnInterruptChange += DriveLineChanged;
        }

        // The INT2 line; true is asserted.
        public event ExpansionInterruptRaiser? OnInterruptChanged;

        public AtaBus Bus => _cable.Bus;

        public string Name => "Gayle IDE port";

        public string ChipType => nameof(GayleIdePort);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => PortStart;

        public uint EndAddress => PortEnd;

        public uint Size => PortEnd - PortStart + 1;

        public ushort MemoryType { get; set; }

        public bool IsMappedAddress(uint address) =>
            (address >= PortStart && address <= PortEnd) || IsIdentity(address) || IsEmpty(address);

        // Only the request and enable registers are known to be cleared by a reset.
        public void Reset()
        {
            _cable.Bus.Reset();
            _request = 0;
            _enable = 0;
            _identityBitsRead = 0;
            Update();
        }

        public ushort Read16(uint address, bool bigEndian) =>
            !IsEmpty(address) && IsDrive(address) ? _cable.ReadWord(address & 0xFFFF) : (ushort)(ReadByte(address) << 8);

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (IsEmpty(address)) return;
            if (IsDrive(address)) _cable.WriteWord(address & 0xFFFF, value);
            else WriteByte(address, (byte)(value >> 8));
        }

        public byte ReadByte(uint address)
        {
            byte value = Read(address, false);
            if (IsIdentity(address) && (address & 0xFFFF) == Identity && _identityBitsRead < 8) _identityBitsRead++;
            return value;
        }

        // The number that the identity register tells, one bit with each read. A read of the register moves it on to the
        // next bit, so a tool takes the number from here.
        public byte IdentityCode => _identity;

        public byte PeekByte(uint address) => Read(address, true);

        // The word of a program's read, looked at. The drive's data word cannot be looked at and reads 0.
        public ushort Peek16(uint address, bool bigEndian) =>
            !IsEmpty(address) && IsDrive(address) ? (ushort)(PeekByte(address) * 0x101) : (ushort)(PeekByte(address) << 8);

        public void WriteByte(uint address, byte value)
        {
            if (IsEmpty(address)) return;
            if (IsIdentity(address))
            {
                _identityBitsRead = 0;
                return;
            }
            if (IsDrive(address))
            {
                _cable.WriteByte(address & 0xFFFF, value);
                return;
            }
            switch (address & 0xFFFF)
            {
                case CardStatus: _cardStatus = value; break;
                // A 0 clears a flag, a 1 leaves it; the two low bits are plain storage.
                case Request: _request = (byte)((_request & value & ~LowBits) | (value & LowBits)); break;
                case Enable: _enable = value; break;
                case CardControl: _cardControl = (byte)(value & 0x0F); break;
            }
            Update();
        }

        private bool IsEmpty(uint address) =>
            _identity == AaGayle && address >= EmptyStart && address < IdentityStart && (address < PortStart || address > PortEnd);

        private static bool IsIdentity(uint address) => address >= IdentityStart && address <= IdentityEnd;

        private static bool IsDrive(uint address) => !IsIdentity(address) && (address & 0xFFFF) < AmigaIdeCable.WindowBytes;

        private byte Read(uint address, bool peek)
        {
            if (IsEmpty(address)) return 0;
            uint offset = address & 0xFFFF;
            // One bit for each read, the highest first, in bit 7.
            if (IsIdentity(address)) return offset == Identity ? (byte)((_identity << _identityBitsRead) & 0x80) : (byte)0;
            if (IsDrive(address)) return _cable.ReadByte(offset, peek);
            switch (offset)
            {
                case CardStatus: return (byte)(_cardStatus | (Bus.Interrupt ? IdeBit : 0));
                case Request: return _request;
                case Enable: return _enable;
                case CardControl: return _cardControl;
                default: return 0;
            }
        }

        private void DriveLineChanged(bool asserted) => Update();

        // The flag stays set for as long as the drive holds its line, also when it is written with 0.
        private void Update()
        {
            if (Bus.Interrupt) _request |= IdeBit;
            bool asserted = (_request & _enable & IdeBit) != 0;
            if (asserted == _asserted) return;
            _asserted = asserted;
            OnInterruptChanged?.Invoke(asserted);
        }
    }
}
