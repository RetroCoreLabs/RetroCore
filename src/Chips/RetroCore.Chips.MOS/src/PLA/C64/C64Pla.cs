//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System.Runtime.CompilerServices;

namespace RetroCore.Chips.MOS.PLA.C64
{
    /// <summary>
    /// What the C64 PLA maps into a given CPU address window for the current set of
    /// control lines.
    /// </summary>
    public enum C64BankSource : byte
    {
        /// <summary>System RAM.</summary>
        Ram,

        /// <summary>BASIC ROM ($A000-$BFFF).</summary>
        BasicRom,

        /// <summary>KERNAL ROM ($E000-$FFFF).</summary>
        KernalRom,

        /// <summary>Character generator ROM ($D000-$DFFF).</summary>
        CharRom,

        /// <summary>I/O area — VIC-II, SID, color RAM, CIAs ($D000-$DFFF).</summary>
        Io,

        /// <summary>Cartridge ROM low bank (ROML, $8000-$9FFF).</summary>
        CartridgeRomLo,

        /// <summary>Cartridge ROM high bank (ROMH, $A000-$BFFF or $E000-$FFFF).</summary>
        CartridgeRomHi,

        /// <summary>Nothing mapped (open bus) — only in Ultimax cartridge mode.</summary>
        Unmapped
    }

    /// <summary>
    /// Clean-room model of the Commodore 64 PLA (906114 / 82S100) address decoder.
    /// </summary>
    /// <remarks>
    /// Given the three CPU-port control lines (LORAM / HIRAM / CHAREN from the 6510
    /// I/O port) and the two cartridge lines (GAME / EXROM from the expansion port),
    /// the PLA decides, per CPU address region, whether RAM, one of the ROMs, the
    /// I/O area, or cartridge ROM is visible. The owning C64 machine calls
    /// <see cref="Resolve"/> when any control line changes and switches its memory
    /// overlays accordingly.
    ///
    /// Signal polarity (active-high booleans here):
    ///  - LORAM/HIRAM/CHAREN: the CPU-port bit value (1 = the named line is high).
    ///  - GAME/EXROM: the expansion-port line level (1 = high = de-asserted). With
    ///    no cartridge fitted both are high (game = true, exrom = true).
    ///
    /// The four cartridge personalities:
    ///  - exrom=1, game=1: no cartridge — standard C64 banking.
    ///  - exrom=0, game=1: 8 KB cartridge (ROML at $8000).
    ///  - exrom=0, game=0: 16 KB cartridge (ROML at $8000, ROMH at $A000).
    ///  - exrom=1, game=0: Ultimax — ROML at $8000, ROMH at $E000, most RAM gone.
    ///
    /// Reference: the C64 "Bank Switching" memory-configuration table
    /// (https://www.c64-wiki.com/wiki/Bank_Switching). This is implemented from the
    /// documented truth table, not from any third-party emulator source.
    /// </remarks>
    public sealed class C64Pla
    {
        /// <summary>
        /// Resolve which source the PLA maps at <paramref name="address"/> for the
        /// given control lines.
        /// </summary>
        /// <param name="address">CPU address being accessed.</param>
        /// <param name="loram">LORAM line (CPU-port bit 0).</param>
        /// <param name="hiram">HIRAM line (CPU-port bit 1).</param>
        /// <param name="charen">CHAREN line (CPU-port bit 2).</param>
        /// <param name="game">GAME expansion line (true = high / no cartridge assertion).</param>
        /// <param name="exrom">EXROM expansion line (true = high / no cartridge assertion).</param>
        /// <returns>The memory source the PLA selects for that address.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public C64BankSource Resolve(ushort address, bool loram, bool hiram, bool charen, bool game, bool exrom)
        {
            bool ultimax = !game && exrom;   // game=0, exrom=1

            if (ultimax)
            {
                return ResolveUltimax(address);
            }

            // $8000-$9FFF — cartridge ROML or RAM.
            if (address >= 0x8000 && address <= 0x9FFF)
            {
                // ROML appears when an 8K/16K cartridge is fitted (exrom low) and
                // both LORAM and HIRAM are high.
                if (!exrom && loram && hiram)
                {
                    return C64BankSource.CartridgeRomLo;
                }
                return C64BankSource.Ram;
            }

            // $A000-$BFFF — BASIC ROM, cartridge ROMH (16K cart), or RAM.
            if (address >= 0xA000 && address <= 0xBFFF)
            {
                // 16K cartridge (game=0, exrom=0) maps ROMH here when HIRAM is high.
                if (!game && !exrom && hiram)
                {
                    return C64BankSource.CartridgeRomHi;
                }
                // BASIC ROM requires LORAM and HIRAM both high.
                if (loram && hiram)
                {
                    return C64BankSource.BasicRom;
                }
                return C64BankSource.Ram;
            }

            // $D000-$DFFF — I/O, character ROM, or RAM.
            if (address >= 0xD000 && address <= 0xDFFF)
            {
                // When both LORAM and HIRAM are low the area is plain RAM.
                if (!loram && !hiram)
                {
                    return C64BankSource.Ram;
                }
                // With a 16K cartridge the character ROM needs HIRAM; LORAM alone leaves RAM
                // ("The C64 PLA Dissected", T. Giesel: terms p3 to p5 for #CHARROM).
                if (!charen && !game && !hiram)
                {
                    return C64BankSource.Ram;
                }
                // Otherwise CHAREN selects I/O (high) vs. character ROM (low).
                return charen ? C64BankSource.Io : C64BankSource.CharRom;
            }

            // $E000-$FFFF — KERNAL ROM or RAM.
            if (address >= 0xE000)
            {
                if (hiram)
                {
                    return C64BankSource.KernalRom;
                }
                return C64BankSource.Ram;
            }

            // Everything else ($0000-$7FFF, $C000-$CFFF) is RAM.
            return C64BankSource.Ram;
        }

        /// <summary>
        /// Ultimax (game=0, exrom=1) address decode: only $0000-$0FFF is RAM; the
        /// cartridge supplies ROML at $8000-$9FFF and ROMH at $E000-$FFFF, the I/O
        /// area is still present, and the remaining regions are open bus.
        /// </summary>
        private static C64BankSource ResolveUltimax(ushort address)
        {
            if (address <= 0x0FFF) return C64BankSource.Ram;
            if (address >= 0x8000 && address <= 0x9FFF) return C64BankSource.CartridgeRomLo;
            if (address >= 0xD000 && address <= 0xDFFF) return C64BankSource.Io;
            if (address >= 0xE000) return C64BankSource.CartridgeRomHi;
            return C64BankSource.Unmapped;
        }
    }
}
