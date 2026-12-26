//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using System.IO;
using RetroCore.Abstractions.Machines;
using RetroCore.Abstractions.Paths;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Dragon.Rom
{
    /// <summary>
    /// Looks the Dragon 32 and Dragon 64 ROMs up through the ROM lookup (<see cref="RomManager"/>).
    /// </summary>
    /// <remarks>
    /// No ROM bytes are kept in the code. Every ROM is a file in the machine's ROMs folder
    /// (<c>&lt;data folder&gt;/Machines/Dragon32/ROMs</c> or <c>.../Dragon64/ROMs</c>), or one picked
    /// in the ROM Manager. With no good file a BASIC ROM region is empty (all zero bytes) and the
    /// slot is reported missing, so the host can tell the user which file to put where.
    ///
    /// The DragonDOS cartridge ROM (slot <c>dragondos</c>) is the same cartridge for both models,
    /// so it is looked for in the machine's own ROMs folder first and then in the other model's:
    /// one file serves both.
    /// </remarks>
    internal static class DragonRomLookup
    {
        /// <summary>Size of a Dragon BASIC ROM chip: 16 KB.</summary>
        public const int BasicRomBytes = 0x4000;

        /// <summary>Name of the ROM slot that holds the DragonDOS cartridge ROM, on both models.</summary>
        public const string DragonDosSlot = "dragondos";

        /// <summary>
        /// Runs the ROM lookup for a Dragon model and gives the report to record with
        /// <see cref="MachineBase.SetRomReport"/>.
        /// </summary>
        /// <remarks>
        /// Two things are done on top of the plain lookup. The <c>dragondos</c> slot is looked up
        /// in the other model's ROMs folder as well (see <see cref="ResolveDragonDos"/>). And a
        /// BASIC ROM picked by an override that is not 16 KB is reported as a size mismatch,
        /// because the lookup takes an override as it is and the machine cannot map it.
        /// </remarks>
        /// <param name="machineType">The machine class: <see cref="Dragon32Machine"/> or <see cref="Dragon64Machine"/>.</param>
        /// <returns>One result per declared slot, in the order the machine declares them.</returns>
        public static RomSlotResult[] Resolve(Type machineType)
        {
            IReadOnlyList<RomSlotResult> resolved = RomManager.Resolve(machineType);
            RomSlotResult[] report = new RomSlotResult[resolved.Count];
            for (int i = 0; i < resolved.Count; i++)
            {
                RomSlotResult slot = resolved[i];
                if (string.Equals(slot.Slot, DragonDosSlot, StringComparison.OrdinalIgnoreCase))
                {
                    slot = ResolveDragonDos(machineType);
                }
                else if (slot.IsSatisfied && slot.Data.Length != BasicRomBytes)
                {
                    // Only an override can get here: a file found by name was already checked
                    // against the slot's size. It cannot be mapped, so it does not count as found.
                    slot = new RomSlotResult(slot.Slot, RomSlotState.SizeMismatch, slot.Required, slot.Description,
                        slot.ResolvedPath, Array.Empty<byte>(), slot.Md5,
                        Path.GetFileName(slot.ResolvedPath) + " is " + slot.Data.Length
                            + " bytes; a Dragon BASIC ROM is " + BasicRomBytes + " bytes");
                }
                report[i] = slot;
            }
            return report;
        }

        /// <summary>
        /// Gives the 16 KB to map for one BASIC ROM slot: the file's bytes, or zeros when the
        /// report holds no good file for the slot. There is deliberately NO built-in ROM to fall
        /// back to.
        /// </summary>
        /// <param name="report">The report from <see cref="Resolve"/>.</param>
        /// <param name="slot">The slot name (<c>system</c>, <c>ic17</c> or <c>ic18</c>).</param>
        /// <returns>The ROM file's 16 KB, or 16 KB of zeros.</returns>
        public static byte[] BasicRomOrEmpty(RomSlotResult[] report, string slot)
        {
            for (int i = 0; i < report.Length; i++)
            {
                if (string.Equals(report[i].Slot, slot, StringComparison.OrdinalIgnoreCase) && report[i].IsSatisfied)
                {
                    return report[i].Data;
                }
            }
            return new byte[BasicRomBytes];
        }

        /// <summary>
        /// Looks the DragonDOS cartridge ROM up for a Dragon model: the model's own
        /// <c>dragondos</c> slot (a ROM Manager override or a file in its ROMs folder), and after
        /// that the ROMs folder of the other Dragon model.
        /// </summary>
        /// <param name="machineType">The machine class: <see cref="Dragon32Machine"/> or <see cref="Dragon64Machine"/>.</param>
        /// <returns>The lookup's result: the bytes when found, else why not and where it looked.</returns>
        /// <exception cref="InvalidOperationException">
        /// The machine class declares no <c>dragondos</c> slot.
        /// </exception>
        public static RomSlotResult ResolveDragonDos(Type machineType)
        {
            MachineRomAttribute? slot = MachineRomAttribute.Find(machineType, DragonDosSlot);
            if (slot == null)
            {
                throw new InvalidOperationException(machineType.Name + " declares no ROM slot named '" + DragonDosSlot + "'.");
            }

            Type other = machineType == typeof(Dragon64Machine) ? typeof(Dragon32Machine) : typeof(Dragon64Machine);
            List<string> otherFolders = MachineRomAttribute.SearchFolders(other, RetroCorePaths.GetMachineHome(other), slot.MediaType);
            return RomManager.ResolveSlot(machineType, slot, null, otherFolders, searchSubfolders: false);
        }
    }
}
