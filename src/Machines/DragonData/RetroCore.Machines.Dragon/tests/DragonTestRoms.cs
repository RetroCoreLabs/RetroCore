//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;

using RetroCore.Machines.Dragon.Rom;
using RetroCore.Testing;

namespace RetroCore.Machines.Dragon.Tests
{
    /// <summary>
    /// ROM help for the Dragon tests, on top of the shared <see cref="TestRoms"/>.
    /// </summary>
    internal static class DragonTestRoms
    {
        /// <summary>
        /// Gives the DragonDOS cartridge ROM the way the machine itself finds it (its own ROMs
        /// folder, then the other Dragon model's), and fails the test with the standard text when
        /// the file is not installed.
        /// </summary>
        /// <param name="machineType">The machine class: <see cref="Dragon32Machine"/> or <see cref="Dragon64Machine"/>.</param>
        /// <returns>The DragonDOS ROM bytes.</returns>
        public static byte[] DragonDos(Type machineType)
        {
            return TestRoms.Bytes(machineType, DragonRomLookup.ResolveDragonDos(machineType));
        }
    }
}
