//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.Amiga.Expansion
{
    // A card in the Autoconfig chain. Offsets are from the card's own start; the chain works out the
    // address. A memory card has no registers of its own: it answers through the machine's memory.
    internal interface IAutoconfigCard
    {
        // What the card shows at $E80000 until it is placed: see AutoconfigIdentity.
        byte[] Identity { get; }

        // False when the chain has nothing to pass on once the card is placed.
        bool HasRegisters { get; }

        ushort Read16(uint offset);

        byte ReadByte(uint offset);

        // A read with no effect on the card, for a debugger.
        byte PeekByte(uint offset);

        void Write16(uint offset, ushort value);

        void WriteByte(uint offset, byte value);

        // The processor gave the card its address.
        void Place(uint address);

        // The RESET line: the card has no address any more.
        void Unplace();
    }
}
