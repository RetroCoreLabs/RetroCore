//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

using System;
using RetroCore.Machines.Base.Expansion;

namespace RetroCore.Devices.CommodoreExpansion
{
    /// <summary>
    /// Makes the device a machine's <c>expansion</c> option names, so the Commodore 64 and the
    /// Commodore 128 share one list of names and one place that knows them.
    /// </summary>
    public static class CommodoreExpansionDevices
    {
        /// <summary>The option's name, as typed after <c>--</c>.</summary>
        public const string OptionName = "expansion";

        /// <summary>The value for an empty port.</summary>
        public const string None = "none";

        /// <summary>Every value <see cref="Create"/> knows, separated by <c>|</c> (the form <c>[MachineOption]</c> wants).</summary>
        public const string OptionValues = "none|reu1700|reu1764|reu1750|georam512|georam1024|georam2048";

        /// <summary>
        /// A plain name per value, as <c>value=label</c> pairs separated by <c>|</c> (the form
        /// <c>[MachineOption(ValueLabels = ...)]</c> wants).
        /// </summary>
        public const string OptionValueLabels =
            "none=Nothing|reu1700=Commodore 1700 REU (128 KB)|reu1764=Commodore 1764 REU (256 KB)"
            + "|reu1750=Commodore 1750 REU (512 KB)|georam512=geoRAM 512 KB|georam1024=geoRAM 1 MB"
            + "|georam2048=geoRAM 2 MB";

        /// <summary>Makes the device a value names.</summary>
        /// <param name="choice">One of <see cref="OptionValues"/>; upper or lower case.</param>
        /// <returns>A new device, or <see langword="null"/> for <see cref="None"/>.</returns>
        /// <exception cref="ArgumentException">Thrown for a value that is not in the list; the message lists the values.</exception>
        public static CommodoreExpansionRam? Create(string choice)
        {
            string name = (choice ?? "").Trim().ToLowerInvariant();
            switch (name)
            {
                case None: return null;
                case "reu1700": return new CommodoreReu(CommodoreReuModel.Reu1700);
                case "reu1764": return new CommodoreReu(CommodoreReuModel.Reu1764);
                case "reu1750": return new CommodoreReu(CommodoreReuModel.Reu1750);
                case "georam512": return new GeoRam(512);
                case "georam1024": return new GeoRam(1024);
                case "georam2048": return new GeoRam(2048);
                default:
                    throw new ArgumentException("Unknown --" + OptionName + " value '" + choice
                        + "' - use one of " + OptionValues.Replace("|", ", ") + ".");
            }
        }
    }
}
