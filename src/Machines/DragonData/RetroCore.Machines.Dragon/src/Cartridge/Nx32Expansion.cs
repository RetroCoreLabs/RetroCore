//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using RetroCore.SystemBus;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// NX32 512 KB RAM-expansion cartridge for the Dragon / CoCo.
    /// </summary>
    /// <remarks>
    /// The NX32 adds 512 KB of RAM as 16 × 32 KB banks and pages the selected
    /// bank into the CPU's upper window $8000-$FEFF. It is what NitrOS-9 Level 2
    /// (and other &gt;64 KB software) uses on a Dragon. Registers:
    ///
    ///  - $FFBE / $FFBF — map-enable + bank select. Bit 0 of the ADDRESS is the
    ///    map-enable ($FFBF = map on, $FFBE = map off); the DATA byte low nibble
    ///    is the 0-15 bank number.
    ///  - $FFDE / $FFDF — the SAM TY (map-type) strobe. The NX32 SNOOPS it (it
    ///    does not own it — the SAM still needs the write): when TY=1 (all-RAM)
    ///    the expansion window is suppressed, so the cartridge only pages while
    ///    TY=0.
    ///
    /// While map is on and TY=0, every CPU access to $8000-$FEFF is served from
    /// <c>extmem[bank*0x8000 + (addr &amp; 0x7fff)]</c>, overriding the BASIC /
    /// cartridge ROM and the base RAM that normally occupy that space — which is
    /// why this is wired as a pre-overlay <see cref="IMemoryIntercept"/>.
    ///
    /// It is inert until software writes $FFBF, so it is safe to leave installed
    /// for plain 64 KB software (e.g. NitrOS-9 Level 1), which never touches it.
    ///
    /// Behaviour matches the XRoar NX32 model (src/nx32.c). The Spinx-512 65SPI
    /// SD interface at $FF6C and the optional becker/DriveWire port are NOT
    /// modelled — this is purely the RAM expansion.
    /// </remarks>
    public sealed class Nx32Expansion : IMemoryIntercept
    {
        /// <summary>Number of 32 KB banks (NX32 = 16 → 512 KB).</summary>
        public const int BankCount = 16;

        /// <summary>Size of one bank / the paged window, in bytes (32 KB).</summary>
        public const int BankSize = 0x8000;

        // First / last CPU address of the paged window (the SAM's $8000-$FEFF
        // "upper" region; $FF00-$FFFF stays I/O and is never paged).
        private const uint WindowStart = 0x8000;
        private const uint WindowEnd = 0xFEFF;

        private readonly byte[] _extmem = new byte[BankSize * BankCount];

        private bool _map;   // window paging enabled (set/cleared via $FFBF/$FFBE)
        private bool _ty;    // shadow of the SAM TY bit (snooped at $FFDE/$FFDF)
        private int _bank;   // selected 32 KB bank, 0..15

        /// <summary>The currently selected bank (0-15). For diagnostics / tests.</summary>
        public int SelectedBank => _bank;

        /// <summary>True while the expansion window is paging (map on AND TY=0). For diagnostics / tests.</summary>
        public bool WindowActive => _map && !_ty;

        /// <summary>The raw 512 KB store. Exposed for diagnostics / tests.</summary>
        public byte[] Memory => _extmem;

        /// <summary>
        /// Reset to power-on state: paging off, TY=0, bank 0. RAM contents are
        /// left intact (battery-less DRAM is undefined at power-on, and clearing
        /// it would diverge from a warm reset; callers that want a cold wipe can
        /// zero <see cref="Memory"/>).
        /// </summary>
        public void Reset()
        {
            _map = false;
            _ty = false;
            _bank = 0;
        }

        /// <inheritdoc/>
        public bool TryReadMemory(uint address, out byte value)
        {
            if (_map && !_ty && address >= WindowStart && address <= WindowEnd)
            {
                value = _extmem[_bank * BankSize + (int)(address & 0x7FFF)];
                return true;
            }
            value = 0;
            return false;
        }

        /// <inheritdoc/>
        public bool TryWriteMemory(uint address, byte value)
        {
            // SAM TY strobe ($FFDE clear / $FFDF set): SNOOP only — the SAM still
            // needs this write, so do not consume it.
            if ((address & ~1u) == 0xFFDE)
            {
                _ty = (address & 1u) != 0;
                return false;
            }

            // Map-enable + bank select ($FFBE clear / $FFBF set; bank = data low
            // nibble). Consumed by the cartridge.
            if ((address & ~1u) == 0xFFBE)
            {
                _map = (address & 1u) != 0;
                _bank = value & (BankCount - 1);
                return true;
            }

            // Paged window write.
            if (_map && !_ty && address >= WindowStart && address <= WindowEnd)
            {
                _extmem[_bank * BankSize + (int)(address & 0x7FFF)] = value;
                return true;
            }

            return false;
        }
    }
}
