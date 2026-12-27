//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

namespace RetroCore.Machines.Amiga.Expansion
{
    // Fast memory that Kickstart finds by Autoconfig. Its bytes are the machine's own memory, so the
    // processor reads them as fast as any other.
    internal sealed class FastMemoryCard : IAutoconfigCard
    {
        private readonly SystemBus.SystemBus _bus;
        private readonly string _name;
        private uint _address;

        public FastMemoryCard(SystemBus.SystemBus bus, string name, int bytes, byte product)
        {
            _bus = bus;
            _name = name;
            Memory = new byte[bytes];
            // The register size code is in bits 2 to 0. The flags of Commodore's real memory cards are
            // not known; 0 is "place it anywhere, it can be told to shut up".
            byte type = (byte)(AutoconfigIdentity.ZorroII | AutoconfigIdentity.FreeMemory | AutoconfigIdentity.SizeCode(bytes));
            Identity = AutoconfigIdentity.Build(type, product, AutoconfigIdentity.Commodore, 0);
        }

        public byte[] Memory { get; }

        public byte[] Identity { get; }

        public bool HasRegisters => false;

        public void Place(uint address)
        {
            _address = address;
            _bus.InstallFastMemory(address, address + (uint)Memory.Length - 1, Memory, false, _name);
        }

        public void Unplace()
        {
            if (_address != 0) _bus.RemoveFastMemory(_address);
            _address = 0;
        }

        public void PowerOff() => Array.Clear(Memory);

        public ushort Read16(uint offset) => 0xFFFF;

        public byte ReadByte(uint offset) => 0xFF;

        public byte PeekByte(uint offset) => 0xFF;

        public void Write16(uint offset, ushort value)
        {
        }

        public void WriteByte(uint offset, byte value)
        {
        }
    }
}
