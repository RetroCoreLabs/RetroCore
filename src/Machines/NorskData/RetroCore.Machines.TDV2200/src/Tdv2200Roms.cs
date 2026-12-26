//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using System.Reflection;

namespace RetroCore.Machines.TDV2200
{
    /// <summary>
    /// The TDV 2200/9 S ROM dumps built into the package, so the machine starts with no files of its
    /// own. Each is also a ROM slot of <see cref="TDV2200Machine"/>.
    /// </summary>
    /// <remarks>
    /// Source: the Tandberg ROM archive (GitHub Supermagnum/Tandberg), folders
    /// "TDV-2200S Base Unit TDV-2200-9S" and "TDV-2200S Keyboard 4580". The MD5s are listed in
    /// src/docs/tdv2200-9s-hardware-facts.md and on the slots.
    /// </remarks>
    public static class Tdv2200Roms
    {
        /// <summary>
        /// U93 965090-24, main firmware part 1 (27128, 16 KB at 0000).
        /// </summary>
        public static byte[] U93 => Load("u93.bin", 0x4000);

        /// <summary>
        /// U32 965094-24, main firmware part 2 (2764, 8 KB at 8000).
        /// </summary>
        public static byte[] U32 => Load("u32.bin", 0x2000);

        /// <summary>
        /// U27 965190, memory mapper PROM (82S129, 256 bytes).
        /// </summary>
        public static byte[] U27 => Load("u27.bin", 0x100);

        /// <summary>
        /// U55 961127, attribute PROM (82S131, 512 bytes); the same dump as the TDV 2215's.
        /// </summary>
        public static byte[] U55 => Load("u55.bin", 0x200);

        /// <summary>
        /// U63 965115, character generator (27128, 16 KB).
        /// </summary>
        public static byte[] U63 => Load("u63.bin", 0x4000);

        /// <summary>
        /// U61 067141, graphics board firmware part 1 (2764, 8 KB at Z80 0000).
        /// </summary>
        public static byte[] U61 => Load("u61.bin", 0x2000);

        /// <summary>
        /// U53 067142, graphics board firmware part 2 (2764, 8 KB at Z80 2000).
        /// </summary>
        public static byte[] U53 => Load("u53.bin", 0x2000);

        /// <summary>
        /// The 4580 keyboard ROM 965313 (2716, 2 KB).
        /// </summary>
        public static byte[] Keyboard965313 => Load("keyboard-965313.bin", 0x800);

        /// <summary>
        /// Reads one embedded dump; each call returns a fresh copy.
        /// </summary>
        /// <param name="file">
        /// The file name in the package's Roms folder.
        /// </param>
        /// <param name="size">
        /// The chip's size; a dump of another size is a broken build.
        /// </param>
        /// <returns>
        /// The bytes.
        /// </returns>
        private static byte[] Load(string file, int size)
        {
            Assembly assembly = typeof(Tdv2200Roms).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream("RetroCore.Machines.TDV2200.Roms." + file);
            if (stream == null)
            {
                throw new InvalidOperationException("The built-in ROM " + file + " is missing from the package.");
            }
            byte[] data = new byte[stream.Length];
            stream.ReadExactly(data, 0, data.Length);
            if (data.Length != size)
            {
                throw new InvalidOperationException("The built-in ROM " + file + " is " + data.Length + " bytes, the chip is " + size + ".");
            }
            return data;
        }
    }
}
