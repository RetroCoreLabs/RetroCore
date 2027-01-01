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
    // A phase5 Blizzard 1230 for the trapdoor of the Amiga 1200: its memory, which lies half above and half below one
    // address, and Kickstart in that memory. The processor is the machine's. What differs between the cards is in the
    // classes made from this one.
    internal abstract class BlizzardCard : IAutoconfigCard
    {
        protected const int WindowBytes = 0x20000;

        protected const int KickstartBytes = 0x80000;
        private const uint Kickstart = 0xF80000;
        private const uint KickstartEnd = 0xFFFFFF;

        private readonly byte[] _kickstart;
        private readonly uint _middle;
        private readonly uint _halfRoom;

        // The board's Kickstart ROM is needed to give it its place back. Each half of the memory repeats through its room,
        // so that the last 512 KB of the upper room are always the end of the upper half.
        protected BlizzardCard(SystemBus.SystemBus bus, byte[] kickstart, int megabytes, int mostMegabytes, uint middle, uint halfRoom)
        {
            if (megabytes < 1 || megabytes > mostMegabytes || !BitOperations.IsPow2(megabytes))
                throw new ArgumentOutOfRangeException(nameof(megabytes), megabytes, "The size of the memory module is a power of two, 1 to " + mostMegabytes + " MB.");
            Bus = bus;
            _kickstart = kickstart;
            _middle = middle;
            _halfRoom = halfRoom;
            Megabytes = megabytes;
            Lower = new byte[megabytes * 0x80000];
            Upper = new byte[megabytes * 0x80000];
        }

        public abstract byte[] Identity { get; }

        public bool HasRegisters => true;

        // True when the card listens to the register that switches it off.
        public abstract bool CanBeSwitchedOff { get; }

        public int Megabytes { get; }

        public bool IsKickstartInMemory { get; private set; }

        protected SystemBus.SystemBus Bus { get; }

        protected byte[] Lower { get; }

        protected byte[] Upper { get; }

        // On the real card this is the end of the upper half. Kickstart is not told of that part, so here it is a block
        // of its own, which the bus can show at two places.
        protected byte[] MappedRom { get; } = new byte[KickstartBytes];

        private uint MappedRomAt => _middle + _halfRoom - KickstartBytes;

        // Into the slot: all but the driver answers at once, and the bus gets the address lines of a 68030.
        public virtual void Fit()
        {
            Bus.SetAddressBusMask(32);
            // The first range that fits an address is taken, so the mapped ROM comes before the memory it lies in.
            Bus.InstallFastMemory(MappedRomAt, _middle + _halfRoom - 1, MappedRom, false, "Blizzard RAM for Kickstart");
            Bus.InstallFastMemory(_middle - _halfRoom, _middle - 1, Lower, false, "Blizzard RAM, lower half");
            Bus.InstallFastMemory(_middle, _middle + _halfRoom - 1, Upper, false, "Blizzard RAM, upper half");
        }

        public virtual void TakeOut()
        {
            PutKickstartInRom();
            Bus.RemoveFastMemory(MappedRomAt);
            Bus.RemoveFastMemory(_middle - _halfRoom);
            Bus.RemoveFastMemory(_middle);
            Bus.SetAddressBusMask(24);
        }

        // Puts the last 512 KB of the memory in the place of the Kickstart ROM. It stays so when the machine is reset: the
        // driver looks whether it is done already.
        public void PutKickstartInMemory()
        {
            if (IsKickstartInMemory) return;
            ShowAsKickstart(MappedRom, "Kickstart in Blizzard RAM");
            IsKickstartInMemory = true;
        }

        public void PowerOff()
        {
            Array.Clear(Lower);
            Array.Clear(Upper);
            Array.Clear(MappedRom);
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
            Bus.RemoveFastMemory(Kickstart);
            Bus.InstallFastMemory(Kickstart, KickstartEnd, data, true, name);
        }

        public void Place(uint address)
        {
        }

        public void Unplace()
        {
        }

        public ushort Read16(uint offset) => (ushort)(ReadByte(offset) << 8 | ReadByte(offset + 1));

        public abstract byte ReadByte(uint offset);

        public byte PeekByte(uint offset) => ReadByte(offset);

        public void Write16(uint offset, ushort value)
        {
        }

        public void WriteByte(uint offset, byte value)
        {
        }
    }
}
