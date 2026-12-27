//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Chips.MOS.PLA.C64;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Hides the RAM that is switched off in Ultimax mode (GAME low, EXROM high). The machine puts it on
    /// the bus only while a cartridge selects that mode, so every other mode runs without it.
    /// </summary>
    /// <remarks>
    /// Source: "The C64 PLA Dissected", T. Giesel, product terms p20, p22 and p24 to p28. Only
    /// $0000-$0FFF is RAM. $1000-$7FFF, $A000-$BFFF and $C000-$CFFF select nothing: a write is lost and a
    /// read gives what is left on the data bus. $8000-$9FFF and $E000-$FFFF select the cartridge for
    /// writes as well as reads, so a write there never reaches the RAM below, unlike in the other modes.
    /// </remarks>
    internal sealed class C64UltimaxMemory : IMemoryIntercept
    {
        private readonly C64Pla _pla;
        private readonly C64Cartridge _cartridge;
        private readonly C64IoBlock.OpenBusRead _openBus;

        /// <summary>Creates the filter.</summary>
        /// <param name="pla">The PLA, which knows what each address selects.</param>
        /// <param name="cartridge">The slot; the cartridge gets the writes to its own area.</param>
        /// <param name="openBus">Gives the byte left on the data bus where nothing answers.</param>
        internal C64UltimaxMemory(C64Pla pla, C64Cartridge cartridge, C64IoBlock.OpenBusRead openBus)
        {
            _pla = pla;
            _cartridge = cartridge;
            _openBus = openBus;
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            C64BankSource source = Selected(address);
            if (source == C64BankSource.Unmapped)
            {
                value = _openBus();
                return true;
            }
            if (_cartridge.WatchesMemory
                && (source == C64BankSource.CartridgeRomLo || source == C64BankSource.CartridgeRomHi))
            {
                return _cartridge.TryReadMemory(address, selected: true, _openBus(), out value);
            }
            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            C64BankSource source = Selected(address);
            if (source == C64BankSource.CartridgeRomLo || source == C64BankSource.CartridgeRomHi)
            {
                _cartridge.WriteMemory(address, value);
                return true;
            }
            return source == C64BankSource.Unmapped;
        }

        // In Ultimax mode the lines of the CPU port do not matter.
        private C64BankSource Selected(uint address)
        {
            return _pla.Resolve((ushort)address, true, true, true, game: false, exrom: true);
        }
    }
}
