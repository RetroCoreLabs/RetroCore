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
    // The IDE port of the A4000: the same cable as Gayle's, one interrupt flag and no enable register
    // (amiga-internals, components/hard-disk-ide.md, "Interrupt: Amiga 4000").
    [Chip(0,
        Name = "A4000 IDE port",
        Description = "IDE port of the Amiga 4000: the drive cable and one interrupt flag",
        Manufacturer = "Commodore",
        PartNumber = "A4000 IDE",
        Year = 1992)]
    [ChipRegisterMap(typeof(A4000IdeRegister))]
    internal sealed class A4000IdePort : IAmigaIdePort
    {
        private const uint First = 0xDD2000;
        private const uint Last = 0xDDFFFF;
        private const uint Flag = 0x3020;

        private readonly AmigaIdeCable _cable;
        private bool _flag;
        private bool _asserted;

        public A4000IdePort(AtaBus bus)
        {
            _cable = new AmigaIdeCable(bus);
            bus.OnInterruptChange += DriveLineChanged;
        }

        // The INT2 line; true is asserted.
        public event ExpansionInterruptRaiser? OnInterruptChanged;

        public AtaBus Bus => _cable.Bus;

        public string Name => "A4000 IDE port";

        public string ChipType => nameof(A4000IdePort);

        public bool IsEnabled { get; set; } = true;

        public uint StartAddress => First;

        public uint EndAddress => Last;

        public uint Size => Last - First + 1;

        public ushort MemoryType { get; set; }

        public bool IsMappedAddress(uint address) => address >= First && address <= Last;

        public void Reset()
        {
            _cable.Bus.Reset();
            _flag = false;
            Update();
        }

        public ushort Read16(uint address, bool bigEndian) =>
            IsDrive(address) ? _cable.ReadWord(address & 0xFFFF) : (ushort)(ReadByte(address) << 8);

        public void Write16(uint address, ushort value, bool bigEndian)
        {
            if (IsDrive(address)) _cable.WriteWord(address & 0xFFFF, value);
        }

        // A read of the flag clears it.
        public byte ReadByte(uint address)
        {
            byte value = Read(address, false);
            if (IsFlag(address))
            {
                _flag = false;
                Update();
            }
            return value;
        }

        public byte PeekByte(uint address) => Read(address, true);

        // The word of a program's read, looked at. The drive's data word cannot be looked at and reads 0.
        public ushort Peek16(uint address, bool bigEndian) =>
            IsDrive(address) ? (ushort)(PeekByte(address) * 0x101) : (ushort)(PeekByte(address) << 8);

        public void WriteByte(uint address, byte value)
        {
            if (IsDrive(address)) _cable.WriteByte(address & 0xFFFF, value);
        }

        private static bool IsFlag(uint address) => (address & 0xFFFE) == Flag;

        private static bool IsDrive(uint address) => (address & 0xFFFF) < AmigaIdeCable.WindowBytes && !IsFlag(address);

        private byte Read(uint address, bool peek)
        {
            if (IsFlag(address)) return _flag ? (byte)0x80 : (byte)0;
            return IsDrive(address) ? _cable.ReadByte(address & 0xFFFF, peek) : (byte)0;
        }

        private void DriveLineChanged(bool asserted) => Update();

        // The flag comes back for as long as the drive holds its line.
        private void Update()
        {
            if (Bus.Interrupt) _flag = true;
            if (_flag == _asserted) return;
            _asserted = _flag;
            OnInterruptChanged?.Invoke(_flag);
        }
    }
}
