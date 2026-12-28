//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using System.Collections.Generic;
using RetroCore.Common;
using RetroCore.Machines.Base;

namespace RetroCore.Machines.Sun4m
{
    /// <summary>
    /// The boot PROM of a Sun-4m desktop built from the real Sun PROM: the blank image a machine
    /// starts with, and the load of the file its own <c>[MachineRom("prom")]</c> slot names.
    /// </summary>
    /// <remarks>
    /// <c>[MachineRom]</c> is not inherited, so each model (LX, SS5, SS4) declares its own PROM
    /// file and the shared resolver (<see cref="RomManager"/>) finds that one and no other.
    /// </remarks>
    public static class Sun4mBootProm
    {
        /// <summary>
        /// The ROM slot every Sun-4m machine declares for its boot PROM.
        /// </summary>
        public const string Slot = "prom";

        /// <summary>
        /// An erased PROM: every byte 0xFF.
        /// </summary>
        /// <param name="size">
        /// The size of the PROM in bytes.
        /// </param>
        /// <returns>
        /// The blank image.
        /// </returns>
        public static byte[] Blank(int size)
        {
            byte[] prom = new byte[size];
            Array.Fill(prom, (byte)0xFF);
            return prom;
        }

        /// <summary>
        /// Loads the PROM file the machine's own <c>prom</c> slot names into the PROM array.
        /// </summary>
        /// <remarks>
        /// An image shorter than the PROM leaves the rest 0xFF; a longer one is clipped.
        /// </remarks>
        /// <param name="machineType">
        /// The concrete machine type, whose <c>[MachineRom("prom")]</c> lists the file names.
        /// </param>
        /// <param name="romsRoot">
        /// The machine's media folder, which holds the ROMs folder.
        /// </param>
        /// <param name="promData">
        /// The PROM array the bus reads, filled in place.
        /// </param>
        /// <param name="displayName">
        /// The machine's name, for the log line.
        /// </param>
        /// <param name="report">
        /// What was found for each ROM slot, for the machine's ROM report: the host shows a missing required
        /// ROM on the screen from it.
        /// </param>
        /// <returns>
        /// True when a PROM was found and installed.
        /// </returns>
        public static bool TryLoad(Type machineType, string romsRoot, byte[] promData, string displayName, out IReadOnlyList<RomSlotResult> report)
        {
            if (string.IsNullOrWhiteSpace(romsRoot))
            {
                report = Array.Empty<RomSlotResult>();
                return false;
            }
            report = RomManager.Resolve(machineType, overrides: null, romsRootOverride: romsRoot);
            for (int i = 0; i < report.Count; i++)
            {
                RomSlotResult slot = report[i];
                if (!string.Equals(slot.Slot, Slot, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!slot.IsSatisfied || slot.Data.Length == 0)
                {
                    return false;
                }
                byte[] image = slot.Data;
                for (int b = 0; b < promData.Length; b++)
                {
                    promData[b] = b < image.Length ? image[b] : (byte)0xFF;
                }
                Logger.Log($"[Sun4m] {displayName}: PROM loaded from {slot.ResolvedPath}", Logger.LogLevel.Information);
                return true;
            }
            return false;
        }
    }
}
