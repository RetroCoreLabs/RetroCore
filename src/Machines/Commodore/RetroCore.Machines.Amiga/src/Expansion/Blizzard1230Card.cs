//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Amiga.Expansion
{
    // The phase5 Blizzard 1230 IV (1995), a processor card for the trapdoor of the Amiga 1200. The addresses were read in
    // the program of the card's own ROM; the memory sizes are in its User's Manual.
    internal sealed class Blizzard1230Card : BlizzardCard
    {
        public const int RomFileBytes = 0x8000;

        private const int MostMegabytes = 128;

        // Kickstart starts a program here when it begins with $1111.
        private const uint StartRom = 0xF00000;
        private const uint StartRomEnd = 0xF0FFFF;

        // Half of the memory lies above $48000000 and half below, and each half repeats to the end of its 128 MB.
        // The driver in the ROM measures from the middle, and takes the last 512 KB before $50000000 for Kickstart.
        private const uint Middle = 0x48000000;
        private const uint HalfBytes = 0x08000000;

        // Each half shows at a second place. The driver uses it to put the lower half of this memory in one piece with the
        // upper half of a second module at $78000000, which only the SCSI kit has a socket for, or the other way round.
        // With 1 MB the upper half is all Kickstart's, and the driver gives the lower half out at its second place.
        private const uint LowerHalfAgain = 0x50000000;
        private const uint UpperHalfAgain = 0x68000000;
        private const uint MappedRomAgain = 0x6FF80000;

        private readonly byte[] _startRom = new byte[RomFileBytes / 2];
        private readonly byte[] _driverRom = new byte[RomFileBytes / 2];

        public Blizzard1230Card(SystemBus.SystemBus bus, byte[] kickstart, ReadOnlySpan<byte> rom, int megabytes)
            : base(bus, kickstart, megabytes, MostMegabytes, Middle, HalfBytes)
        {
            if (rom.Length != RomFileBytes)
                throw new ArgumentException("The ROM of the Blizzard 1230 IV has " + RomFileBytes + " bytes, not " + rom.Length + ".", nameof(rom));
            for (int i = 0; i < _startRom.Length; i++)
            {
                _startRom[i] = rom[i * 2];
                _driverRom[i] = rom[i * 2 + 1];
            }
            Identity = _driverRom.AsSpan(0, AutoconfigIdentity.Bytes).ToArray();
        }

        public override byte[] Identity { get; }

        public override bool CanBeSwitchedOff => true;

        public override void Fit()
        {
            base.Fit();
            Bus.InstallFastMemory(StartRom, StartRomEnd, _startRom, true, "Blizzard start ROM");
            Bus.InstallFastMemory(LowerHalfAgain, LowerHalfAgain + HalfBytes - 1, Lower, false, "Blizzard RAM, lower half again");
            Bus.InstallFastMemory(MappedRomAgain, UpperHalfAgain + HalfBytes - 1, MappedRom, false, "Blizzard RAM for Kickstart again");
            Bus.InstallFastMemory(UpperHalfAgain, UpperHalfAgain + HalfBytes - 1, Upper, false, "Blizzard RAM, upper half again");
        }

        public override void TakeOut()
        {
            Bus.RemoveFastMemory(StartRom);
            Bus.RemoveFastMemory(LowerHalfAgain);
            Bus.RemoveFastMemory(MappedRomAgain);
            Bus.RemoveFastMemory(UpperHalfAgain);
            base.TakeOut();
        }

        // The second 64 KB belong to the ROM of the SCSI kit, which is not there.
        public override byte ReadByte(uint offset) => offset < WindowBytes / 2 ? _driverRom[offset % (uint)_driverRom.Length] : (byte)0xFF;
    }
}
