//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.IO;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// Keeps the memory of the device in a machine's expansion port in a file the user names
    /// (the machine's <c>expansion-file</c> option), so a RAM disk made in one run is there in
    /// the next. One place holds the rule, so every machine with the port follows the same one.
    /// </summary>
    /// <remarks>
    /// <para>The rule (Ronny's decision of 2026-12-26): the memory is read from the file when a
    /// device goes into the port and written back when the device is taken out or the machine
    /// closes. With no file named nothing is read or written.</para>
    /// <para>A file that does not exist yet is not an error: the device starts with empty
    /// memory and the file is made at the first write. A file whose length is not the device's
    /// memory size is refused (<see cref="CommodoreExpansionRam.LoadMemory"/>); it is never cut
    /// or filled up.</para>
    /// <para>Only a <see cref="CommodoreExpansionRam"/> (a REU or a geoRAM) has memory to keep;
    /// any other device, and an empty port, is passed over.</para>
    /// </remarks>
    public sealed class CommodoreExpansionMemoryFile
    {
        /// <summary>The option's name, as typed after <c>--</c>.</summary>
        public const string OptionName = "expansion-file";

        /// <summary>The option's help text, the same on every machine that has it.</summary>
        public const string Help =
            "A file that keeps the memory of the RAM Expansion Unit or geoRAM in the expansion port, so a RAM disk is there again at the next start. "
            + "Empty (the default) = the memory is not kept. The memory is read from the file when the device goes into the port, and written back when the "
            + "device is taken out or the machine closes. A file that does not exist yet is made then. A file that is not exactly as long as the device's "
            + "memory (512 KB for a 1750, say) is refused; it is never cut or filled up. In an .ini script: machine.start c128 --args "
            + "\"--expansion=reu1750 --expansion-file=ramdisk.reu\".";

        private string _path = "";

        /// <summary>The file, or an empty string when the memory is not kept.</summary>
        public string Path => _path;

        /// <summary>
        /// Fills the device's memory from the file, before the device goes into the port.
        /// Does nothing with no file named, with a file that does not exist yet, and for a
        /// device without memory to keep.
        /// </summary>
        /// <param name="device">The device about to go into the port, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when the memory was read from the file.</returns>
        /// <exception cref="ArgumentException">Thrown when the file is not as long as the device's memory; the memory is left as it was.</exception>
        public bool Load(ICommodoreExpansionDevice? device)
        {
            if (_path.Length == 0 || device is not CommodoreExpansionRam ram || !File.Exists(_path))
            {
                return false;
            }
            ram.LoadMemory(_path);
            return true;
        }

        /// <summary>
        /// Writes the device's memory to the file, when the device is taken out of the port or
        /// the machine closes. Does nothing with no file named and for a device without memory
        /// to keep.
        /// </summary>
        /// <param name="device">The device in the port, or <see langword="null"/>.</param>
        /// <returns><see langword="true"/> when the memory was written to the file.</returns>
        public bool Save(ICommodoreExpansionDevice? device)
        {
            if (_path.Length == 0 || device is not CommodoreExpansionRam ram)
            {
                return false;
            }
            ram.SaveMemory(_path);
            return true;
        }

        /// <summary>
        /// Names another file (or none), together with the device that is to be in the port
        /// from now on. The device in the port until now is written to the file named before;
        /// the device that follows is read from the new file.
        /// </summary>
        /// <remarks>
        /// When the new file is refused for its length, the file named before stays in force,
        /// so a later write does not go over the refused file.
        /// </remarks>
        /// <param name="path">The new file; empty or <see langword="null"/> for none.</param>
        /// <param name="present">The device in the port until now, or <see langword="null"/>.</param>
        /// <param name="next">The device in the port from now on (the same one when only the file changes), or <see langword="null"/>.</param>
        /// <exception cref="ArgumentException">Thrown when the new file is not as long as the memory of <paramref name="next"/>.</exception>
        public void Change(string? path, ICommodoreExpansionDevice? present, ICommodoreExpansionDevice? next)
        {
            string newPath = (path ?? "").Trim();
            Save(present);
            string oldPath = _path;
            _path = newPath;
            try
            {
                Load(next);
            }
            catch (ArgumentException)
            {
                _path = oldPath;
                throw;
            }
        }
    }
}
