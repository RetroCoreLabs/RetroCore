//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.PCAT
{
    /// <summary>
    /// Where the free BIOS files of the PC/AT models are fetched from: one fixed version of 28
    /// November 2026 in the Bochs project.
    /// </summary>
    /// <remarks>
    /// Sizes and SHA-256 were measured on the files at these addresses on 2 January 2027. The licences
    /// are in the head of <c>rombios.c</c> and in <c>VGABIOS-lgpl-README</c> of the same version.
    /// </remarks>
    internal static class PcAtFreeRoms
    {
        internal const string License = "GNU LGPL version 2 or later";

        internal const string ProjectUrl = "https://github.com/bochs-emu/Bochs";

        internal const string BiosName = "Bochs BIOS";

        internal const string BiosUrl = "https://raw.githubusercontent.com/bochs-emu/Bochs/ce8be9ee6f0ebefdbbf246f6f48b81ceb609f521/bochs/bios/BIOS-bochs-latest";

        internal const string BiosFileName = "BIOS-bochs-latest.rom";

        internal const int BiosSize = 131072;

        internal const string BiosSha256 = "c903b7d86f974f8d67effd5a79a6c6819f1b6c949a5d5c48a2d3e89caa8a950e";

        internal const string VgaName = "LGPL VGABIOS";

        internal const string VgaUrl = "https://raw.githubusercontent.com/bochs-emu/Bochs/ce8be9ee6f0ebefdbbf246f6f48b81ceb609f521/bochs/bios/VGABIOS-lgpl/VGABIOS-lgpl-latest.bin";

        internal const string VgaFileName = "VGABIOS-lgpl-latest.bin";

        internal const int VgaSize = 32768;

        internal const string VgaSha256 = "157ee2e631c429114e48a8051c029ee79f1dc5adae59dd18178a6c6673c7cf37";
    }
}
