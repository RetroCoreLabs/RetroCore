//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Buses.ATA;

namespace RetroCore.Machines.Amiga.Ide
{
    // The drive cable as the processor sees it. The boards of the A600, A1200 and A4000 put it at
    // different addresses, but decode it the same way (amiga-internals, components/hard-disk-ide.md).
    internal sealed class AmigaIdeCable
    {
        // Offsets from here on are not the drives'.
        public const uint WindowBytes = 0x4000;

        // Address bits 13 and 5 are not looked at: the A4000 has both set, the A600 and A1200 neither,
        // and Kickstart's driver for the A600 uses bit 13.
        private const uint IgnoredBits = 0x2020;
        private const uint ControlBlock = 0x400;
        private const uint Control = 0x406;
        private const uint DriveAddress = 0x407;

        // What a register reads with no drive on the cable. Kickstart's driver takes $FF in all
        // registers for an empty port. The level on the real board is not known.
        private const byte NoDrive = 0xFF;

        private readonly AtaBus _bus;

        public AmigaIdeCable(AtaBus bus)
        {
            _bus = bus;
        }

        public AtaBus Bus => _bus;

        private bool IsEmpty => !_bus.HasDevice(0) && !_bus.HasDevice(1);

        // The drive sends the first byte of a sector on its low data lines. The board has the two halves
        // crossed, so that byte comes at the even address. Kickstart shows it: it swaps the bytes of
        // IDENTIFY's numbers and names back, and stores the words of a sector as they come.
        public ushort ReadWord(uint offset)
        {
            if (Register(offset) != 0) return (ushort)(ReadByte(offset, false) * 0x101);
            return IsEmpty ? (ushort)0xFFFF : Swap(_bus.ReadData());
        }

        public void WriteWord(uint offset, ushort value)
        {
            if (Register(offset) == 0) _bus.WriteData(Swap(value));
            else WriteByte(offset, (byte)(value >> 8));
        }

        // Four addresses to a register, all with the same byte. A byte read of the data register gives 0
        // and takes nothing from the drive (what the real board does is not known).
        public byte ReadByte(uint offset, bool peek)
        {
            if (IsEmpty) return NoDrive;
            uint register = Register(offset);
            if (register == 0) return 0;
            if (register < 8) return peek ? _bus.PeekRegister((AtaRegister)register) : _bus.ReadRegister((AtaRegister)register);
            if (register == Control) return peek ? _bus.PeekRegister(AtaRegister.Status) : _bus.ReadAltStatus();
            if (register == DriveAddress) return ReadDriveAddress();
            return register >= ControlBlock && register < Control ? (byte)0xFF : (byte)0;
        }

        public void WriteByte(uint offset, byte value)
        {
            uint register = Register(offset);
            if (register == Control) _bus.WriteDeviceControl(value);
            else if (register > 0 && register < 8) _bus.WriteRegister((AtaRegister)register, value);
        }

        private static uint Register(uint offset) => (offset & ~IgnoredBits) >> 2;

        private static ushort Swap(ushort word) => (ushort)((word << 8) | (word >> 8));

        // All bits are 0 when true: bits 0 and 1 the chosen drive, bits 2 to 5 the head.
        private byte ReadDriveAddress()
        {
            int head = _bus.PeekRegister(AtaRegister.DriveHead) & (int)AtaDeviceHeadBits.HeadOrLbaHigh;
            return (byte)~((1 << _bus.SelectedDriveNumber) | (head << 2));
        }
    }
}
