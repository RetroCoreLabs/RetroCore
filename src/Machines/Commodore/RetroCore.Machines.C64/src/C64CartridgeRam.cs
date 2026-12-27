//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs -- https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.Machines.C64.Cartridges;
using RetroCore.SystemBus;

namespace RetroCore.Machines.C64
{
    /// <summary>
    /// Shows a cartridge with RAM of its own the processor's accesses to $8000-$BFFF. The machine puts it
    /// on the bus only while such a RAM is switched in (<see cref="C64CartridgeBoard.WatchesMemory"/>).
    /// </summary>
    /// <remarks>
    /// The PLA selects a cartridge for reads only, so the cartridge finds the writes by the address lines.
    /// The expansion port has no line that says how the 6510 port is set, so the cartridge gets these writes
    /// whatever the processor has banked in: the Pagefox module of the C64 test collection fills its RAM
    /// with the ROMs switched off ($35 in $0001).
    /// </remarks>
    internal sealed class C64CartridgeRam : IMemoryIntercept
    {
        private const uint First = 0x8000;
        private const uint Last = 0xBFFF;

        private readonly SystemBus.SystemBus _bus;
        private readonly C64Cartridge _cartridge;

        /// <summary>Creates the filter.</summary>
        /// <param name="bus">The memory bus.</param>
        /// <param name="cartridge">The slot.</param>
        internal C64CartridgeRam(SystemBus.SystemBus bus, C64Cartridge cartridge)
        {
            _bus = bus;
            _cartridge = cartridge;
        }

        /// <summary>Gets or sets a value indicating whether the PLA selects the cartridge at $8000.</summary>
        internal bool SelectedAt8000 { get; set; }

        /// <summary>Gets or sets a value indicating whether the PLA selects the cartridge at $A000.</summary>
        internal bool SelectedAtA000 { get; set; }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            if (address >= First && address <= Last)
            {
                return _cartridge.TryReadMemory(address, address < 0xA000 ? SelectedAt8000 : SelectedAtA000, _bus.ReadVideoMemory(address), out value);
            }
            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            return address >= First && address <= Last && _cartridge.WriteMemory(address, value);
        }
    }
}
