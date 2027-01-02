//
// SPDX-License-Identifier: MIT
// Copyright (c) 1985-2026 Ronny Hansen
// RetroCore Labs — https://github.com/RetroCoreLabs
// RetroCore -- Emulating yesterday's technology with today's code
//

namespace RetroCore.Machines.AtariST
{
    /// <summary>
    /// Where the free operating system ROM of the Atari ST models is fetched from.
    /// </summary>
    /// <remarks>
    /// The British build, the one the ROM slot names as tested. Size and SHA-256 were measured on
    /// the file in the project's own zip, <c>emutos-256k-1.4.zip</c> on SourceForge, on 2 January
    /// 2027. SourceForge's robots.txt does not let programs fetch it, so the address is a GitHub
    /// repository that carries the same file with its licence and its source.
    /// </remarks>
    internal static class AtariSTFreeRoms
    {
        internal const string Name = "EmuTOS 1.4";

        internal const string License = "GNU GPL version 2";

        internal const string ProjectUrl = "https://emutos.sourceforge.io/";

        internal const string Url = "https://raw.githubusercontent.com/laurentprudhon/the-st/d3fad8da059c5b6885a512e6e59e47d1578febff/roms/emutos-1.4/etos256uk.img";

        internal const string FileName = "emutos.img";

        internal const int Size = 262144;

        internal const string Sha256 = "3bfdc561eb193a8f65aa772169aa2aca241015a2bad9388a2fea3326b1b0aeb0";
    }
}
