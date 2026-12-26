//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Common;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Machines.Dragon.Cartridge
{
    /// <summary>
    /// File to <see cref="IExpansionCard"/> dispatcher for the Dragon 32/64 cart slot.
    /// </summary>
    /// <remarks>
    /// Sniffs an inserted image (bytes + filename hints) and returns the matching card:
    /// - Passive ROM carts (most game carts, 4/8/16 KB) become <see cref="RomCartridge"/> at $C000.
    /// - DragonDOS disk cartridge (WD2797 + 4 drives) becomes <see cref="DragonDosCartridge"/>.
    /// - Alternate BASIC ROM carts (Enhanced v2.2, custom dev ROMs) become <see cref="RomCartridge"/>.
    ///
    /// The factory lives in the machine package (not Machines.Base) because cart-file
    /// identification is machine-specific.
    /// </remarks>
    public static class DragonCartridgeFactory
    {
        /// <summary>
        /// Standard Dragon cart ROM base address — all carts map here regardless of size.
        /// </summary>
        public const uint CartBaseAddress = 0xC000;

        /// <summary>
        /// Identify the image and return an <see cref="IExpansionCard"/> ready for <see cref="IExpansionCard.Install"/>.
        /// </summary>
        /// <remarks>
        /// Heuristics:
        /// - Filenames containing DRAGONDOS or DDOS, with ROM size at least 8 KB, become <see cref="DragonDosCartridge"/>.
        /// - Anything else becomes a passive <see cref="RomCartridge"/>.
        /// </remarks>
        /// <param name="data">
        /// Raw cartridge image bytes.
        /// </param>
        /// <param name="name">
        /// Original filename (with extension) — diagnostic name and fallback identifier.
        /// </param>
        /// <returns>
        /// An <see cref="IExpansionCard"/> matching the image; never null for non-empty input.
        /// </returns>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="data"/> or <paramref name="name"/> is null.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="data"/> is empty.
        /// </exception>
        public static IExpansionCard Identify(byte[] data, string name)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (name == null) throw new ArgumentNullException(nameof(name));
            if (data.Length == 0) throw new ArgumentException("Cart image must not be empty.", nameof(data));

            if (IsDragonDos(data, name))
            {
                Logger.Log($"[Dragon] Cartridge identify: '{name}' ({data.Length} bytes) — DragonDOS", Logger.LogLevel.Machine);
                return new DragonDosCartridge(romData: data, name: name);
            }

            Logger.Log($"[Dragon] Cartridge identify: '{name}' ({data.Length} bytes) — passive ROM", Logger.LogLevel.Machine);
            return new RomCartridge(
                romData: data,
                startAddress: CartBaseAddress,
                name: name,
                overlayName: "CartROM");
        }

        /// <summary>
        /// Name-based DragonDOS heuristic — filename advertises it and ROM is at least 8 KB (the minimum DragonDOS BIOS size).
        /// </summary>
        private static bool IsDragonDos(byte[] data, string name)
        {
            if (data.Length < 8 * 1024) return false;
            string upper = name.ToUpperInvariant();
            return upper.Contains("DRAGONDOS")
                || upper.Contains("DDOS");
        }
    }
}
