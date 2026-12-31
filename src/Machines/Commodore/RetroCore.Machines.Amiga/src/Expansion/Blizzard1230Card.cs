//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Numerics;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The phase5 Blizzard 1230 IV (1995), a processor card for the trapdoor of the Amiga 1200: its ROM and its
    // memory. The processor is the machine's. The addresses were read in the program of the card's own ROM; the
    // memory sizes are in its User's Manual.
    internal sealed class Blizzard1230Card : IAutoconfigCard
    {
        public const int RomFileBytes = 0x8000;

        private const int WindowBytes = 0x20000;
        private const int KickstartBytes = 0x80000;

        // Kickstart starts a program here when it begins with $1111.
        private const uint StartRom = 0xF00000;
        private const uint StartRomEnd = 0xF0FFFF;

        // Half of the memory lies above $48000000 and half below, and each half repeats to the end of its 128 MB.
        // The driver in the ROM measures from the middle, and takes the last 512 KB before $50000000 for Kickstart.
        private const uint LowerHalf = 0x40000000;
        private const uint UpperHalf = 0x48000000;
        private const uint MappedRom = 0x4FF80000;
        private const uint End = 0x4FFFFFFF;

        // Each half shows at a second place. The driver uses it to put the lower half of this memory in one piece with the
        // upper half of a second module at $78000000, which only the SCSI kit has a socket for, or the other way round.
        // With 1 MB the upper half is all Kickstart's, and the driver gives the lower half out at its second place.
        private const uint LowerHalfAgain = 0x50000000;
        private const uint UpperHalfAgain = 0x68000000;
        private const uint MappedRomAgain = 0x6FF80000;
        private const uint HalfBytes = 0x08000000;
        private const uint Kickstart = 0xF80000;
        private const uint KickstartEnd = 0xFFFFFF;

        private readonly SystemBus.SystemBus _bus;
        private readonly byte[] _kickstart;
        private readonly byte[] _startRom = new byte[RomFileBytes / 2];
        private readonly byte[] _driverRom = new byte[RomFileBytes / 2];
        private readonly byte[] _lower;
        private readonly byte[] _upper;

        // On the real card this is the end of the upper half. Kickstart is not told of that part, so here it is a block
        // of its own, which the bus can show at two places.
        private readonly byte[] _mappedRom = new byte[KickstartBytes];

        // The board's Kickstart ROM is needed to give it its place back.
        public Blizzard1230Card(SystemBus.SystemBus bus, byte[] kickstart, ReadOnlySpan<byte> rom, int megabytes)
        {
            if (rom.Length != RomFileBytes)
                throw new ArgumentException("The ROM of the Blizzard 1230 IV has " + RomFileBytes + " bytes, not " + rom.Length + ".", nameof(rom));
            if (megabytes < 1 || megabytes > 128 || !BitOperations.IsPow2(megabytes))
                throw new ArgumentOutOfRangeException(nameof(megabytes), megabytes, "The memory module has 1, 2, 4, 8, 16, 32, 64 or 128 MB.");
            _bus = bus;
            _kickstart = kickstart;
            for (int i = 0; i < _startRom.Length; i++)
            {
                _startRom[i] = rom[i * 2];
                _driverRom[i] = rom[i * 2 + 1];
            }
            Identity = _driverRom.AsSpan(0, AutoconfigIdentity.Bytes).ToArray();
            _lower = new byte[megabytes * 0x80000];
            _upper = new byte[megabytes * 0x80000];
        }

        public byte[] Identity { get; }

        public bool HasRegisters => true;

        public bool IsKickstartInMemory { get; private set; }

        // Into the slot: all but the driver answers at once, and the bus gets the address lines of a 68030.
        public void Fit()
        {
            _bus.SetAddressBusMask(32);
            _bus.InstallFastMemory(StartRom, StartRomEnd, _startRom, true, "Blizzard start ROM");
            // The first range that fits an address is taken, so the mapped ROM comes before the memory it lies in.
            _bus.InstallFastMemory(MappedRom, End, _mappedRom, false, "Blizzard RAM for Kickstart");
            _bus.InstallFastMemory(LowerHalf, UpperHalf - 1, _lower, false, "Blizzard RAM, lower half");
            _bus.InstallFastMemory(UpperHalf, End, _upper, false, "Blizzard RAM, upper half");
            _bus.InstallFastMemory(LowerHalfAgain, LowerHalfAgain + HalfBytes - 1, _lower, false, "Blizzard RAM, lower half again");
            _bus.InstallFastMemory(MappedRomAgain, UpperHalfAgain + HalfBytes - 1, _mappedRom, false, "Blizzard RAM for Kickstart again");
            _bus.InstallFastMemory(UpperHalfAgain, UpperHalfAgain + HalfBytes - 1, _upper, false, "Blizzard RAM, upper half again");
        }

        public void TakeOut()
        {
            PutKickstartInRom();
            _bus.RemoveFastMemory(StartRom);
            _bus.RemoveFastMemory(MappedRom);
            _bus.RemoveFastMemory(LowerHalf);
            _bus.RemoveFastMemory(UpperHalf);
            _bus.RemoveFastMemory(LowerHalfAgain);
            _bus.RemoveFastMemory(MappedRomAgain);
            _bus.RemoveFastMemory(UpperHalfAgain);
            _bus.SetAddressBusMask(24);
        }

        // Puts the 512 KB before $50000000 in the place of the Kickstart ROM. It stays so when the machine is reset: the
        // driver looks whether it is done already.
        public void PutKickstartInMemory()
        {
            if (IsKickstartInMemory) return;
            ShowAsKickstart(_mappedRom, "Kickstart in Blizzard RAM");
            IsKickstartInMemory = true;
        }

        public void PowerOff()
        {
            Array.Clear(_lower);
            Array.Clear(_upper);
            Array.Clear(_mappedRom);
            PutKickstartInRom();
        }

        private void PutKickstartInRom()
        {
            if (!IsKickstartInMemory) return;
            ShowAsKickstart(_kickstart, "Kickstart");
            IsKickstartInMemory = false;
        }

        private void ShowAsKickstart(byte[] data, string name)
        {
            _bus.RemoveFastMemory(Kickstart);
            _bus.InstallFastMemory(Kickstart, KickstartEnd, data, true, name);
        }

        public void Place(uint address)
        {
        }

        public void Unplace()
        {
        }

        public ushort Read16(uint offset) => (ushort)(ReadByte(offset) << 8 | ReadByte(offset + 1));

        // The second 64 KB belong to the ROM of the SCSI kit, which is not there.
        public byte ReadByte(uint offset) => offset < WindowBytes / 2 ? _driverRom[offset % (uint)_driverRom.Length] : (byte)0xFF;

        public byte PeekByte(uint offset) => ReadByte(offset);

        public void Write16(uint offset, ushort value)
        {
        }

        public void WriteByte(uint offset, byte value)
        {
        }
    }
}
